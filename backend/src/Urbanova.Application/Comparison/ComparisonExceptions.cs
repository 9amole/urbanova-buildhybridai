namespace Urbanova.Application.Comparison;

/// <summary>
/// Comparison failures. Api maps: NOT_FOUND → 404, FORBIDDEN → 403, INVALID_COMPARISON → 400.
/// </summary>
public sealed class ComparisonException : Exception
{
    public string ErrorCode { get; }

    public ComparisonException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>Preserves the causal chain when mapping an engine failure.</summary>
    public ComparisonException(string errorCode, string message, Exception inner)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }

    public static ComparisonException NotFound(Guid id) =>
        new("NOT_FOUND", $"Comparison subject '{id}' was not found.");

    public static ComparisonException Forbidden() =>
        new("FORBIDDEN", "You do not have access to this comparison.");

    public static ComparisonException Invalid(string detail, Exception? inner = null) =>
        inner is null
            ? new("INVALID_COMPARISON", detail)
            : new("INVALID_COMPARISON", detail, inner);
}
