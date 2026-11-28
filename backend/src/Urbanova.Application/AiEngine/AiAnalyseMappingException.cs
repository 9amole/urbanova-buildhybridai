namespace Urbanova.Application.AiEngine;

/// <summary>
/// Deterministic E3 mapping failure. Thrown when a required Contract 2.0 input is absent, an identifier is invalid,
/// a tenant/job mismatch is detected, a numeric value is not finite / out of range, a bound is exceeded, or a
/// claimed output prefix does not match. Fails closed. Never carries credentials or raw payloads.
/// </summary>
internal sealed class AiAnalyseMappingException : Exception
{
    public AiAnalyseMappingException(string message) : base(message)
    {
    }
}
