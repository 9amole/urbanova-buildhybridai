namespace Urbanova.Application.Scenarios;

/// <summary>
/// Scenario failures. Api maps: NOT_FOUND → 404, FORBIDDEN → 403,
/// SCENARIO_LOCKED / CONCURRENCY_CONFLICT / BASELINE_ALREADY_EXISTS → 409,
/// INVALID_SCENARIO / UNSUPPORTED_SCENARIO_PARAMETER / INVALID_SCENARIO_PARAMETER /
/// TOO_MANY_SCENARIO_PARAMETERS → 400.
/// </summary>
public sealed class ScenarioException : Exception
{
    public string ErrorCode { get; }

    public ScenarioException(string errorCode, string message)
        : base(message)
    {
        ErrorCode = errorCode;
    }

    /// <summary>Preserves the causal chain when re-scoping a lower-level failure.</summary>
    public ScenarioException(string errorCode, string message, Exception inner)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }

    public static ScenarioException NotFound(Guid id, Exception? inner = null) =>
        inner is null
            ? new("NOT_FOUND", $"Scenario '{id}' was not found.")
            : new("NOT_FOUND", $"Scenario '{id}' was not found.", inner);

    public static ScenarioException Forbidden(Exception? inner = null) =>
        inner is null
            ? new("FORBIDDEN", "You do not have access to this scenario.")
            : new("FORBIDDEN", "You do not have access to this scenario.", inner);

    public static ScenarioException Locked() =>
        new("SCENARIO_LOCKED",
            "Baseline scenario is locked and cannot be modified. Create an alternative instead.");

    /// <summary>SC FR 002 / BR 02: one Baseline per project; a second is rejected.</summary>
    public static ScenarioException BaselineAlreadyExists() =>
        new("BASELINE_ALREADY_EXISTS",
            "This project already has a baseline scenario. A second baseline is not permitted.");

    public static ScenarioException ConcurrencyConflict(Exception? inner = null) =>
        inner is null
            ? new("CONCURRENCY_CONFLICT", "Scenario was modified by another request. Reload and retry.")
            : new("CONCURRENCY_CONFLICT", "Scenario was modified by another request. Reload and retry.", inner);

    public static ScenarioException Invalid(string detail) =>
        new("INVALID_SCENARIO", detail);

    public static ScenarioException UnsupportedParameter(string key) =>
        new("UNSUPPORTED_SCENARIO_PARAMETER",
            $"Parameter '{key}' is not approved for MVP scenarios.");

    public static ScenarioException InvalidParameter(string key, double value, double min, double max, string unit) =>
        new("INVALID_SCENARIO_PARAMETER",
            $"Parameter '{key}' value {value} is outside the approved range [{min}, {max}] {unit}.");

    public static ScenarioException TooManyParameters(int count, int max) =>
        new("TOO_MANY_SCENARIO_PARAMETERS",
            $"Scenario has {count} parameters but the MVP allows at most {max}.");
}
