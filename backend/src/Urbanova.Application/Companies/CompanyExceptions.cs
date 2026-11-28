namespace Urbanova.Application.Companies;

/// <summary>
/// Company failures. Api maps: NOT_FOUND → 404, INVALID_COMPANY → 400.
/// Messages are safe to return.
/// </summary>
public sealed class CompanyException : Exception
{
    public string ErrorCode { get; }

    public CompanyException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>Preserves the causal chain when mapping a lower-level failure.</summary>
    public CompanyException(string errorCode, string message, Exception inner)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }

    public static CompanyException NotFound(Guid id) =>
        new("NOT_FOUND", $"Company '{id}' was not found.");

    public static CompanyException UserNotFound(Guid id) =>
        new("NOT_FOUND", $"User '{id}' was not found.");

    public static CompanyException Invalid(string detail) =>
        new("INVALID_COMPANY", detail);
}
