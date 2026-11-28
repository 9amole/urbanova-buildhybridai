namespace Urbanova.Application.Reporting;

/// <summary>Reporting failures. Api maps: NOT_FOUND → 404, FORBIDDEN → 403, INVALID_REPORT → 400.</summary>
public sealed class ReportException : Exception
{
    public string ErrorCode { get; }

    public ReportException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>Preserves the causal chain when mapping a storage failure.</summary>
    public ReportException(string errorCode, string message, Exception inner)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }

    public static ReportException NotFound(Guid id, Exception? inner = null) =>
        inner is null
            ? new("NOT_FOUND", $"Report subject '{id}' was not found.")
            : new("NOT_FOUND", $"Report subject '{id}' was not found.", inner);

    public static ReportException Forbidden() =>
        new("FORBIDDEN", "You do not have access to this report.");

    public static ReportException Invalid(string detail) =>
        new("INVALID_REPORT", detail);
}
