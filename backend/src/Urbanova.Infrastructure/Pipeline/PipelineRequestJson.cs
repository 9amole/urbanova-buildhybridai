using System.Globalization;
using System.Text;
using System.Text.Json;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.Infrastructure.Pipeline;

/// <summary>
/// Strict JSON parser for the scientific analysis request (BACKEND_API_SPEC.md §1). Request-side
/// counterpart of <see cref="PipelineResponseJson"/>; JSON mechanics only: no transport, no
/// dependency-injection registration, no persistence, no job creation and no Pipeline invocation.
/// <para>
/// The parser works on UTF-8 bytes because the future HTTP endpoint receives bytes and the
/// operational size cap is a byte limit. It rejects, as fatal single-error failures: payloads
/// above <see cref="PipelineRequestLimits.MaxRequestBodyBytes"/>, malformed JSON, comments,
/// trailing commas, non-finite number literals (NaN/Infinity), nesting beyond
/// <see cref="PipelineRequestLimits.MaxJsonDepth"/>, duplicate member names in any object,
/// unknown root members, and a non-object root. Contract violations that are safe to accumulate
/// (missing/invalid root fields, GeoJSON structure, coordinates) are reported by
/// <see cref="PipelineRequestValidator"/> after the document has been materialized.
/// </para>
/// <para>
/// Deliberate two-pass design within the 4 MiB cap: a <see cref="Utf8JsonReader"/> scan performs
/// strict duplicate/unknown-member detection (which <see cref="JsonDocument"/> cannot guarantee
/// safely) and enforces depth and non-finite numbers with the same strictness settings; the
/// document is then parsed exactly once and only the required members are cloned, so no
/// reference to the disposed document escapes. No logging, no raw payload retention.
/// </para>
/// </summary>
public static class PipelineRequestJson
{
    /// <summary>
    /// Stateless validator instance used by the parser. Deliberately not registered in
    /// dependency injection: the future endpoint PR decides registration and lifetime.
    /// </summary>
    private static readonly PipelineRequestValidator SharedValidator = new();

    private static readonly JsonReaderOptions StrictReaderOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        // The scan enforces the contract depth limit itself so exceeding it yields a structured
        // PIPELINE_REQUEST_TOO_COMPLEX error; this higher value is only a defensive backstop.
        MaxDepth = PipelineRequestLimits.MaxJsonDepth + 64,
    };

    private static readonly JsonDocumentOptions StrictDocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = PipelineRequestLimits.MaxJsonDepth,
    };

    /// <summary>
    /// Parses and validates a UTF-8 encoded request. <paramref name="utcNow"/> is the single UTC
    /// instant used to materialize the analysis year/month defaults; the caller supplies it
    /// (there is no ambient clock in this PR). Never throws for invalid client input.
    /// </summary>
    public static PipelineRequestParseResult Parse(ReadOnlyMemory<byte> utf8Json, DateTimeOffset utcNow)
    {
        // The size cap is enforced before any traversal or allocation.
        if (utf8Json.Length > PipelineRequestLimits.MaxRequestBodyBytes)
        {
            return PipelineRequestParseResult.Fatal(TooLargeError());
        }

        var fatalError = ScanForFatalErrors(utf8Json.Span);

        if (fatalError is not null)
        {
            return PipelineRequestParseResult.Fatal(fatalError);
        }

        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(utf8Json, StrictDocumentOptions);
        }
        catch (JsonException)
        {
            // Unreachable after a successful strict scan; mapped defensively instead of leaking
            // JsonException details (message, path, line/byte position) to the caller.
            return PipelineRequestParseResult.Fatal(InvalidJsonError("$"));
        }

        using (document)
        {
            var submittedRequest = Materialize(document.RootElement);
            var validation = SharedValidator.Validate(submittedRequest, utcNow);

            return validation.IsValid
                ? PipelineRequestParseResult.Valid(submittedRequest, validation.EffectiveRequest!)
                : PipelineRequestParseResult.Invalid(submittedRequest, validation.Errors);
        }
    }

    /// <summary>
    /// Test/host convenience overload. The UTF-8 byte count is preflighted before encoding, so an
    /// oversized string is rejected without allocating the complete byte array; within the limit
    /// the string is encoded once and delegated to the byte implementation, so the byte limit and
    /// all parsing rules are identical.
    /// </summary>
    public static PipelineRequestParseResult Parse(string json, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(json);

        // GetByteCount uses only a small internal buffer; the full byte array is allocated only
        // when the payload is within the operational limit.
        if (Encoding.UTF8.GetByteCount(json) > PipelineRequestLimits.MaxRequestBodyBytes)
        {
            return PipelineRequestParseResult.Fatal(TooLargeError());
        }

        return Parse(Encoding.UTF8.GetBytes(json), utcNow);
    }

    /// <summary>
    /// First pass: strict, allocation-light traversal that reports one fatal structural error
    /// (or none). Duplicate member names are detected case-sensitively per JSON object;
    /// unknown root members are rejected because the scientific request is closed.
    /// </summary>
    private static PipelineRequestValidationError? ScanForFatalErrors(ReadOnlySpan<byte> utf8Json)
    {
        var reader = new Utf8JsonReader(utf8Json, StrictReaderOptions);
        var frames = new List<Frame>();
        var rootStarted = false;
        var rootCompleted = false;

        while (true)
        {
            bool hasToken;

            try
            {
                hasToken = reader.Read();
            }
            catch (JsonException)
            {
                // Utf8JsonReader rejects NaN/Infinity/-Infinity as invalid tokens, so the value
                // check below never sees them. After the failure the reader reports the failing
                // token's start offset; when that token is a non-finite literal it is still
                // reported with its deterministic logical path, not a generic root error.
                return NonFiniteLiteralAtReaderPosition(utf8Json, reader, frames)
                    ?? InvalidJsonError("$");
            }

            if (!hasToken)
            {
                break;
            }

            if (rootCompleted)
            {
                // The body must be exactly one JSON object; trailing content is rejected.
                return InvalidJsonError("$");
            }

            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                case JsonTokenType.StartArray:
                {
                    var isObject = reader.TokenType == JsonTokenType.StartObject;

                    if (frames.Count == 0)
                    {
                        if (!isObject)
                        {
                            return RootNotObjectError();
                        }

                        rootStarted = true;
                        frames.Add(new Frame("$", isObject: true));
                        break;
                    }

                    // The root object counts as depth 1.
                    if (frames.Count + 1 > PipelineRequestLimits.MaxJsonDepth)
                    {
                        return new(
                            PipelineRequestValidationCodes.TooComplex,
                            "$",
                            $"The request JSON exceeds the Backend operational nesting limit of {PipelineRequestLimits.MaxJsonDepth}.");
                    }

                    var parent = frames[^1];

                    if (parent.IsObject && parent.PendingProperty is null)
                    {
                        return InvalidJsonError("$");
                    }

                    frames.Add(new Frame(CurrentValuePath(parent), isObject));
                    parent.ConsumeValue();
                    break;
                }

                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                {
                    if (frames.Count == 0)
                    {
                        return InvalidJsonError("$");
                    }

                    var frame = frames[^1];

                    if (frame.IsObject != (reader.TokenType == JsonTokenType.EndObject))
                    {
                        return InvalidJsonError("$");
                    }

                    frames.RemoveAt(frames.Count - 1);

                    if (frames.Count == 0)
                    {
                        rootCompleted = true;
                    }

                    break;
                }

                case JsonTokenType.PropertyName:
                {
                    if (frames.Count == 0 || !frames[^1].IsObject)
                    {
                        return InvalidJsonError("$");
                    }

                    var frame = frames[^1];
                    var name = reader.GetString()!;

                    // Case-sensitive (ordinal) duplicate detection in every JSON object; there is
                    // no last-value-wins behavior.
                    if (!frame.TryAddPropertyName(name))
                    {
                        return new(
                            PipelineRequestValidationCodes.DuplicateField,
                            AppendPropertyName(frame.Path, name),
                            "Duplicate request field.");
                    }

                    if (frames.Count == 1 && !IsAllowedRootField(name))
                    {
                        return new(
                            PipelineRequestValidationCodes.UnknownField,
                            AppendPropertyName("$", name),
                            "Unknown request field.");
                    }

                    frame.PendingProperty = name;
                    break;
                }

                case JsonTokenType.Number:
                case JsonTokenType.String:
                case JsonTokenType.True:
                case JsonTokenType.False:
                case JsonTokenType.Null:
                {
                    if (reader.TokenType == JsonTokenType.Number
                        && !reader.HasValueSequence
                        && IsNonFiniteLiteral(reader.ValueSpan))
                    {
                        // NaN / Infinity / -Infinity are not valid strict JSON (RFC 8259).
                        return InvalidJsonError(frames.Count == 0 ? "$" : CurrentValuePath(frames[^1]));
                    }

                    if (frames.Count == 0)
                    {
                        return RootNotObjectError();
                    }

                    var parent = frames[^1];

                    if (parent.IsObject && parent.PendingProperty is null)
                    {
                        return InvalidJsonError("$");
                    }

                    parent.ConsumeValue();
                    break;
                }

                default:
                    return InvalidJsonError("$");
            }
        }

        if (!rootStarted || !rootCompleted)
        {
            return InvalidJsonError("$");
        }

        return null;
    }

    /// <summary>
    /// Second pass: materializes the submitted request from the (already strictly scanned)
    /// document. Required members are cloned so their lifetime is independent of the temporary
    /// JsonDocument; absent members stay <see cref="JsonValueKind.Undefined"/>.
    /// </summary>
    private static PipelineAnalysisRequest Materialize(JsonElement root) => new()
    {
        SiteGeoJson = CaptureProperty(root, "site_geojson"),
        GridResolutionM = CaptureProperty(root, "grid_resolution_m"),
        AnalysisYear = CaptureProperty(root, "analysis_year"),
        AnalysisMonth = CaptureProperty(root, "analysis_month"),
        ClipToBoundary = CaptureProperty(root, "clip_to_boundary"),
        DataConfidenceOverride = CaptureProperty(root, "data_confidence_override"),
    };

    private static JsonElement CaptureProperty(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) ? value.Clone() : default;

    private static bool IsAllowedRootField(string name) => name switch
    {
        "site_geojson" => true,
        "grid_resolution_m" => true,
        "analysis_year" => true,
        "analysis_month" => true,
        "clip_to_boundary" => true,
        "data_confidence_override" => true,
        _ => false,
    };

    private static bool IsNonFiniteLiteral(ReadOnlySpan<byte> raw)
        => raw.SequenceEqual("NaN"u8)
            || raw.SequenceEqual("Infinity"u8)
            || raw.SequenceEqual("-Infinity"u8);

    /// <summary>
    /// After a <see cref="JsonException"/>, inspects the bytes at the failing token's start
    /// offset. Returns an error carrying the current logical path when that token is a
    /// non-finite number literal; otherwise <c>null</c> (generic malformed JSON).
    /// </summary>
    private static PipelineRequestValidationError? NonFiniteLiteralAtReaderPosition(
        ReadOnlySpan<byte> utf8Json,
        Utf8JsonReader reader,
        List<Frame> frames)
    {
        var offset = reader.BytesConsumed;

        if (offset < 0 || offset >= utf8Json.Length)
        {
            return null;
        }

        var remaining = utf8Json.Slice((int)offset);

        if (!remaining.StartsWith("NaN"u8)
            && !remaining.StartsWith("Infinity"u8)
            && !remaining.StartsWith("-Infinity"u8))
        {
            return null;
        }

        return InvalidJsonError(frames.Count == 0 ? "$" : CurrentValuePath(frames[^1]));
    }

    private static string CurrentValuePath(Frame parent)
    {
        if (!parent.IsObject)
        {
            return $"{parent.Path}[{parent.NextIndex}]";
        }

        var pendingProperty = parent.PendingProperty;

        return pendingProperty is null
            ? parent.Path
            : AppendPropertyName(parent.Path, pendingProperty);
    }

    /// <summary>
    /// Appends a dynamic member name to a logical path. Ordinary identifier-like names keep the
    /// established dot notation (<c>$.analysis_month</c>); any other name uses bracket notation
    /// with escaped content (<c>$['bad.field']</c>), so dots, quotes, backslashes, brackets and
    /// control characters can never make the path ambiguous or inject raw control characters.
    /// </summary>
    private static string AppendPropertyName(string path, string name)
        => IsSafePathPropertyName(name)
            ? path + "." + name
            : path + "['" + EscapePathPropertyName(name) + "']";

    private static bool IsSafePathPropertyName(string name)
    {
        if (name.Length == 0)
        {
            return false;
        }

        foreach (var character in name)
        {
            var isIdentifierCharacter =
                character is >= 'a' and <= 'z'
                    or >= 'A' and <= 'Z'
                    or >= '0' and <= '9'
                    or '_';

            if (!isIdentifierCharacter)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Escapes a bracket-notation property name: single quotes, backslashes, newlines, carriage
    /// returns, tabs, other control characters and Unicode format/surrogate characters become
    /// visible escape sequences, so no raw control character reaches the logical path.
    /// </summary>
    private static string EscapePathPropertyName(string name)
    {
        var builder = new StringBuilder(name.Length + 8);

        foreach (var character in name)
        {
            switch (character)
            {
                case '\'':
                    builder.Append("\\'");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (char.IsControl(character)
                        || char.IsSurrogate(character)
                        || CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.Format)
                    {
                        builder.Append("\\u")
                            .Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }

        return builder.ToString();
    }

    private static PipelineRequestValidationError TooLargeError()
        => new(
            PipelineRequestValidationCodes.TooLarge,
            "$",
            $"The request payload exceeds the Backend operational limit of {PipelineRequestLimits.MaxRequestBodyBytes} bytes.");

    private static PipelineRequestValidationError InvalidJsonError(string path)
        => new(PipelineRequestValidationCodes.JsonInvalid, path, "The request payload is not valid JSON.");

    private static PipelineRequestValidationError RootNotObjectError()
        => new(PipelineRequestValidationCodes.RootInvalid, "$", "The request payload root must be a JSON object.");

    /// <summary>One open JSON object/array during the strict scan.</summary>
    private sealed class Frame
    {
        public Frame(string path, bool isObject)
        {
            Path = path;
            IsObject = isObject;
        }

        public string Path { get; }

        public bool IsObject { get; }

        /// <summary>Case-sensitive member names seen in this object (duplicate detection); allocated lazily.</summary>
        private HashSet<string>? _propertyNames;

        public bool TryAddPropertyName(string name)
        {
            _propertyNames ??= new HashSet<string>(StringComparer.Ordinal);
            return _propertyNames.Add(name);
        }

        /// <summary>Member name whose value is awaited (objects only).</summary>
        public string? PendingProperty { get; set; }

        /// <summary>Index of the next array element (arrays only).</summary>
        public int NextIndex { get; set; }

        public void ConsumeValue()
        {
            if (IsObject)
            {
                PendingProperty = null;
            }
            else
            {
                NextIndex++;
            }
        }
    }
}
