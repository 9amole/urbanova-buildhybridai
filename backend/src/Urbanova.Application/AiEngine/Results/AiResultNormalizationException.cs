namespace Urbanova.Application.AiEngine.Results;

/// <summary>
/// Internal E4 normalization failure. Carries only a stable category and a stable, non-sensitive field path
/// (for example <c>files[3].path</c>). It never contains the raw result, a returned file path value, a warning or
/// limitation body, scientific values, binary content or the AI service key. Not a public ProblemDetails shape.
/// </summary>
internal sealed class AiResultNormalizationException : Exception
{
    public AiResultNormalizationException(
        AiResultNormalizationFailureKind kind,
        string fieldPath,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        FieldPath = fieldPath;
    }

    /// <summary>Stable internal category; a future Worker maps it to its own failure policy.</summary>
    public AiResultNormalizationFailureKind Kind { get; }

    /// <summary>Stable field path only (no raw values).</summary>
    public string FieldPath { get; }
}
