namespace Urbanova.Application.Auth;

/// <summary>
/// Field-level failure discovered after request-shape validation (currently the configured
/// Identity password policy on reset). The API maps it to the same
/// <c>VALIDATION_FAILED</c> envelope used by FluentValidation, without a second policy check
/// or a token lookup.
/// </summary>
public sealed class AuthValidationException : Exception
{
    public AuthValidationException(IReadOnlyDictionary<string, string[]> errors)
        : base("One or more fields are invalid.")
    {
        Errors = errors;
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
}
