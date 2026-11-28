using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Urbanova.Api.Swagger;
using Urbanova.Api.Validation;
using Urbanova.Application.Auth;

namespace Urbanova.Api.Controllers;

/// <summary>
/// Phase 3 authentication. Thin by design: request validation → <see cref="IAuthService"/> → response.
/// register/forgot-password/reset-password/login/verify-email/refresh are anonymous; everything
/// else requires JWT Bearer by fallback policy.
/// </summary>
[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed class AuthController(IAuthService auth) : ControllerBase
{
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-register")]
    [TypeFilter(typeof(AuthValidationEnvelopeFilter))]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(AuthValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> Register(
        [FromBody] RegisterRequest request,
        [FromServices] IValidator<RegisterRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationFailure(validation);

        try
        {
            var result = await auth.RegisterAsync(request, ct);
            return CreatedAtAction(nameof(GetMe), null, result);
        }
        catch (AuthException ex) when (ex.ErrorCode == "EMAIL_TAKEN")
        {
            // VULN-002: neutral response so register cannot be used to enumerate
            // registered emails (no tokens issued, no existence signal).
            return Accepted(new
            {
                message = "If this email address is new to Urbanova, your account has been created. Sign in to continue.",
            });
        }
        catch (AuthException ex)
        {
            return BadRequest(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status400BadRequest));
        }
    }

    [HttpPost("register-with-company")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-register")]
    [TypeFilter(typeof(AuthValidationEnvelopeFilter))]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(AuthValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<IActionResult> RegisterWithCompany(
        [FromBody] RegisterWithCompanyRequest request,
        [FromServices] IValidator<RegisterWithCompanyRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationFailure(validation);

        try
        {
            // Multi-step registration is atomic: account + company + link, or nothing.
            await auth.RegisterWithCompanyAsync(request, ct);
            return Accepted(NeutralRegistration());
        }
        catch (AuthException ex) when (ex.ErrorCode == "EMAIL_TAKEN")
        {
            // VULN-001: byte-identical to the success path — a probe cannot tell whether
            // the email was new or already registered, and no company row is created for
            // the duplicate attempt. No tokens are ever issued by this endpoint.
            return Accepted(NeutralRegistration());
        }
        catch (AuthException ex)
        {
            // Only email-independent failures reach here (request validation and the
            // password-policy pre-check), so this 400 never depends on email existence.
            return BadRequest(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status400BadRequest));
        }
    }

    /// <summary>
    /// PR3: requests a password-reset link. The 202 body is byte-identical for unknown,
    /// pending-verification, verified, locked, cooling-down, hourly-limit-reached and
    /// deleted-account states. Suppressed requests create no row, invalidate nothing and send no
    /// email; only the framework per-IP limiter may answer 429.
    /// </summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-forgot-password")]
    [TypeFilter(typeof(AuthValidationEnvelopeFilter))]
    [ProducesResponseType(typeof(ForgotPasswordResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(AuthValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ForgotPasswordResponse>> ForgotPassword(
        [FromBody] ForgotPasswordRequest request,
        [FromServices] IValidator<ForgotPasswordRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationFailure(validation);

        await auth.ForgotPasswordAsync(request, ct);
        return Accepted(new ForgotPasswordResponse(ForgotPasswordNeutralMessage));
    }

    /// <summary>
    /// PR3: resets the password with a single-use emailed token. Request shape and the real
    /// Identity password policy are rejected before any token lookup (same validation envelope
    /// for valid and invalid tokens). Every token/account/concurrency failure returns the one
    /// generic <c>RESET_INVALID</c> 400 body; success issues no access/refresh token or session.
    /// </summary>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-reset-password")]
    [TypeFilter(typeof(AuthValidationEnvelopeFilter))]
    [ProducesResponseType(typeof(ResetPasswordResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(AuthValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ResetPasswordResponse>> ResetPassword(
        [FromBody] ResetPasswordRequest request,
        [FromServices] IValidator<ResetPasswordRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationFailure(validation);

        try
        {
            await auth.ResetPasswordAsync(request, ct);
            return Ok(new ResetPasswordResponse(ResetPasswordSuccessMessage));
        }
        catch (AuthValidationException ex)
        {
            return ValidationFailure(ex);
        }
        catch (AuthException ex)
        {
            return BadRequest(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status400BadRequest));
        }
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-login")]
    [TypeFilter(typeof(AuthValidationEnvelopeFilter))]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status423Locked)]
    [ProducesResponseType(typeof(AuthValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> Login(
        [FromBody] LoginRequest request,
        [FromServices] IValidator<LoginRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationFailure(validation);

        try
        {
            return Ok(await auth.LoginAsync(request, ct));
        }
        catch (AuthException ex) when (ex.ErrorCode == "ACCOUNT_LOCKED")
        {
            return StatusCode(
                StatusCodes.Status423Locked,
                Problem(ex.ErrorCode, ex.Message, StatusCodes.Status423Locked));
        }
        catch (AuthException ex)
        {
            return Unauthorized(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status401Unauthorized));
        }
    }

    /// <summary>
    /// Google Sign-In ID-token exchange. Anonymous, auth-login rate-limited, validation-enveloped.
    /// Cryptographically verifies the Google ID token (.NET only; no Python), applies effective
    /// account status, lockout and fail-closed account-linking policy, and issues the SAME
    /// session-bound Urbanova JWT + refresh session as password login. No raw Google token in
    /// responses/logs; no tenant/org/role/PlatformAdmin trust from Google; no /api/v1 alias.
    /// Stable: 200 OK / 400 validation / 401 GOOGLE_TOKEN_INVALID|GOOGLE_EMAIL_UNVERIFIED /
    /// 403 GOOGLE_ACCOUNT_MISMATCH|ACCOUNT_UNAVAILABLE|GOOGLE_PENDING_ACCOUNT_REQUIRES_RECOVERY /
    /// 423 ACCOUNT_LOCKED / 503 GOOGLE_AUTH_NOT_CONFIGURED /
    /// <b>500 GOOGLE_LOGIN_FAILED</b> for genuine internal / invariant / persistence / account-
    /// activation failures (F-08; NEVER 401, never exposes internal exception details). Authentication
    /// failures are NOT converted to 500.
    /// </summary>
    [HttpPost("google")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-login")]
    [TypeFilter(typeof(AuthValidationEnvelopeFilter))]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status423Locked)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(AuthValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> GoogleLogin(
        [FromBody] GoogleLoginRequest request,
        [FromServices] IValidator<GoogleLoginRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationFailure(validation);

        try
        {
            return Ok(await auth.GoogleLoginAsync(request, ct));
        }
        catch (AuthException ex) when (ex.ErrorCode == "GOOGLE_AUTH_NOT_CONFIGURED")
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                Problem(ex.ErrorCode, ex.Message, StatusCodes.Status503ServiceUnavailable));
        }
        catch (AuthException ex) when (ex.ErrorCode == "ACCOUNT_LOCKED")
        {
            return StatusCode(
                StatusCodes.Status423Locked,
                Problem(ex.ErrorCode, ex.Message, StatusCodes.Status423Locked));
        }
        catch (AuthException ex) when (ex.ErrorCode is "ACCOUNT_UNAVAILABLE" or "GOOGLE_ACCOUNT_MISMATCH" or "GOOGLE_PENDING_ACCOUNT_REQUIRES_RECOVERY")
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                Problem(ex.ErrorCode, ex.Message, StatusCodes.Status403Forbidden));
        }
        // F-08: genuine internal / invariant / persistence / account-activation failures map to a
        // stable 500 — NOT 401. Message is a fixed safe string; no internal exception details.
        catch (AuthException ex) when (ex.ErrorCode == GoogleLoginFailedErrorCode)
        {
            return StatusCode(
                StatusCodes.Status500InternalServerError,
                Problem(ex.ErrorCode, ex.Message, StatusCodes.Status500InternalServerError));
        }
        // Authentication failures only (invalid credential GOOGLE_TOKEN_INVALID / GOOGLE_EMAIL_UNVERIFIED):
        // never broadened to convert internal failures to 401.
        catch (AuthException ex)
        {
            return Unauthorized(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status401Unauthorized));
        }
    }

    private const string GoogleLoginFailedErrorCode = "GOOGLE_LOGIN_FAILED";

    /// <summary>
    /// VULN-004: redeems the single-use verification token delivered by email and activates
    /// the account (sign-in stays via /login; no tokens are issued here). Unknown, expired
    /// and already-used tokens share one identical 400 body — the response can only ever
    /// describe the token, never the account behind it.
    /// </summary>
    [HttpPost("verify-email")]
    [AllowAnonymous]
    [TypeFilter(typeof(AuthValidationEnvelopeFilter))]
    [ProducesResponseType(typeof(VerifyEmailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(AuthValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<VerifyEmailResponse>> VerifyEmail(
        [FromBody] VerifyEmailRequest request,
        [FromServices] IValidator<VerifyEmailRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationFailure(validation);

        try
        {
            await auth.VerifyEmailAsync(request, ct);
            return Ok(new VerifyEmailResponse("Email verified. You can now sign in."));
        }
        catch (AuthException ex)
        {
            return BadRequest(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status400BadRequest));
        }
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-refresh")]
    [TypeFilter(typeof(AuthValidationEnvelopeFilter))]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(AuthValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<AuthResponse>> Refresh(
        [FromBody] RefreshRequest request,
        [FromServices] IValidator<RefreshRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationFailure(validation);

        try
        {
            return Ok(await auth.RefreshAsync(request, ct));
        }
        catch (AuthException ex)
        {
            return Unauthorized(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status401Unauthorized));
        }
    }

    /// <summary>
    /// PR2: redeems the emailed 6-digit OTP. Success returns the same token-free message as
    /// the legacy link; every failure (wrong, expired, consumed, superseded, exhausted,
    /// unknown email, already-verified account) returns the same generic 400 body. The code is
    /// never echoed or logged, and no access/refresh token is issued here.
    /// </summary>
    [HttpPost("verify-email/otp")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-verify-otp")]
    [TypeFilter(typeof(AuthValidationEnvelopeFilter))]
    [ProducesResponseType(typeof(VerifyEmailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(AuthValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<VerifyEmailResponse>> VerifyEmailOtp(
        [FromBody] VerifyEmailOtpRequest request,
        [FromServices] IValidator<VerifyEmailOtpRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationFailure(validation);

        try
        {
            await auth.VerifyEmailOtpAsync(request, ct);
            return Ok(new VerifyEmailResponse("Email verified. You can now sign in."));
        }
        catch (AuthException ex)
        {
            return BadRequest(Problem(ex.ErrorCode, ex.Message, StatusCodes.Status400BadRequest));
        }
    }

    /// <summary>
    /// PR2: requests a new OTP. The 202 body is byte-identical for unknown, already-verified
    /// and pending accounts (and for account-specific cooldown/hourly-limit decisions). Only
    /// the framework per-IP limiter may answer 429, and it carries no account information.
    /// </summary>
    [HttpPost("resend-verification")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-resend-verification")]
    [TypeFilter(typeof(AuthValidationEnvelopeFilter))]
    [ProducesResponseType(typeof(ResendVerificationResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(AuthValidationProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ResendVerificationResponse>> ResendVerification(
        [FromBody] ResendVerificationRequest request,
        [FromServices] IValidator<ResendVerificationRequest> validator,
        CancellationToken ct)
    {
        var validation = await validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return ValidationFailure(validation);

        await auth.ResendVerificationAsync(request, ct);
        return Accepted(new ResendVerificationResponse(
            "If this account requires verification, a new code has been sent."));
    }

    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(CurrentUserResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<CurrentUserResponse>> GetMe(CancellationToken ct)
    {
        var sub = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        var me = await auth.GetCurrentUserAsync(userId, ct);
        return me is null ? NotFound() : Ok(me);
    }

    /// <summary>
    /// VULN-001: the single success-shaped reply of register-with-company. New and
    /// already-registered emails receive the byte-identical 202 body, and no tokens or
    /// session are issued — callers sign in via POST /api/auth/login afterwards.
    /// </summary>
    private static object NeutralRegistration() => new { message = RegistrationNeutralMessage };

    private const string RegistrationNeutralMessage =
        "If this email address is new to Urbanova, your account has been created. Sign in to continue.";

    private const string ForgotPasswordNeutralMessage =
        "If an account exists for this email, a password reset link has been sent.";

    private const string ResetPasswordSuccessMessage =
        "Your password has been reset. You can now sign in.";

    /// <summary>
    /// Auth validation failures use the documented RFC 7807 envelope: the field-error
    /// dictionary plus the stable VALIDATION_FAILED code and a traceId. The shared factory
    /// also handles automatic <c>[ApiController]</c> model-state failures via
    /// <see cref="AuthValidationEnvelopeFilter"/>, so both paths produce identical responses.
    /// </summary>
    private JsonResult ValidationFailure(FluentValidation.Results.ValidationResult validation) =>
        AuthValidationProblemFactory.Create(
            HttpContext,
            validation.Errors
                .GroupBy(e => e.PropertyName)
                .Select(g => new KeyValuePair<string, string[]>(
                    g.Key,
                    g.Select(e => e.ErrorMessage).ToArray())));

    /// <summary>Second validation level (Identity password policy) uses the identical envelope.</summary>
    private JsonResult ValidationFailure(AuthValidationException exception) =>
        AuthValidationProblemFactory.Create(HttpContext, exception.Errors);

    private ProblemDetails Problem(string code, string detail, int status) => new()
    {
        Type = $"https://urbanova.local/errors/{code.ToLowerInvariant()}",
        Title = code,
        Status = status,
        Detail = detail,
        Instance = Request.Path,
        Extensions = { ["traceId"] = HttpContext.TraceIdentifier, ["code"] = code },
    };
}
