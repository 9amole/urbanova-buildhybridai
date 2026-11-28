namespace Urbanova.Application.Auth;

/// <summary>
/// Auth use cases (implemented in Infrastructure where Identity + EF live).
/// Throws <see cref="AuthException"/> on expected failures.
/// </summary>
public interface IAuthService
{
    Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default);

    /// <summary>
    /// Multi-step registration: creates the account, the company and the CompanyId link
    /// in one transaction. Never issues tokens (VULN-001): the API answers every processed
    /// attempt with the same neutral 202 whether or not the email already existed, and the
    /// caller signs in afterwards via <see cref="LoginAsync"/>. Nothing persists on failure —
    /// no orphaned company rows and no account without its company.
    /// </summary>
    Task RegisterWithCompanyAsync(RegisterWithCompanyRequest request, CancellationToken ct = default);

    /// <summary>
    /// Password sign-in. Accounts with a pending email verification (created via
    /// register-with-company) are rejected with the SAME responses as invalid credentials —
    /// identical 401 body, identical lockout accounting — so the register→login probe cannot
    /// tell a new account from an existing one (VULN-004). Verified accounts and accounts not
    /// subject to the policy take the unchanged SignInManager path.
    /// </summary>
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default);

    /// <summary>
    /// Google Sign-In ID-token exchange. Cryptographically verifies the Google ID token, applies
    /// Urbanova's effective account status, lockout and fail-closed account-linking policy
    /// (pending/unverified accounts are never silently activated with pre-existing credentials;
    /// unsafe pending memberships fail closed), links Google by <c>sub</c> after verified-email
    /// checks, creates a new passwordless verified personal account when no account exists, and
    /// issues the SAME session-bound Urbanova JWT + refresh session as password login. No Google
    /// claim can grant tenant, organization, role, membership or platform-admin authorization.
    /// When Google Sign-In is not configured, throws <see cref="AuthException"/> with
    /// <c>GOOGLE_AUTH_NOT_CONFIGURED</c> (safe-disabled). The raw Google token is never logged,
    /// persisted, audited or returned.
    /// </summary>
    Task<AuthResponse> GoogleLoginAsync(GoogleLoginRequest request, CancellationToken ct = default);

    /// <summary>
    /// Redeems a single-use email-verification token (hash-compared, expiry-checked,
    /// atomically consumed), clears the pending-verification flag and marks the email
    /// confirmed. Unknown, expired and consumed tokens fail with one identical error, and no
    /// tokens are issued here — the caller signs in afterwards via <see cref="LoginAsync"/>.
    /// <para>
    /// PR2 coexistence: redeeming the link also invalidates any active OTP challenge for the
    /// account, and an account already verified through OTP fails the same generic error, so
    /// link and OTP can never activate an account twice or contradict each other.
    /// </para>
    /// </summary>
    Task VerifyEmailAsync(VerifyEmailRequest request, CancellationToken ct = default);

    /// <summary>
    /// PR2: verifies the account with the emailed 6-digit OTP (HMAC-hash compared, expiry
    /// checked, single-use, max 5 wrong attempts). Every failure — wrong, expired, consumed,
    /// superseded, exhausted, unknown email, already-verified account — throws the same
    /// generic <c>VERIFICATION_INVALID</c> error, and success issues no access or refresh
    /// token (sign-in stays via <see cref="LoginAsync"/>).
    /// </summary>
    Task VerifyEmailOtpAsync(VerifyEmailOtpRequest request, CancellationToken ct = default);

    /// <summary>
    /// PR2: issues a fresh OTP for a pending account after the 60-second cooldown and within
    /// the 5-issuances-per-rolling-hour account budget, invalidating the previous active OTP
    /// in the same transaction. Unknown, already-verified, cooling-down and limit-reached
    /// accounts all produce no write, no email and the same neutral response.
    /// </summary>
    Task ResendVerificationAsync(ResendVerificationRequest request, CancellationToken ct = default);

    /// <summary>
    /// PR3: resolves the normalized Identity email and, only when the 60-second cooldown and the
    /// five-issuances-per-rolling-hour account budget allow it, invalidates every previous open
    /// reset token and inserts exactly one hash-only replacement in the same transaction. The
    /// caller always returns the same neutral response; unknown, pending, locked, deleted,
    /// cooling-down, limit-reached and lost-race accounts create no row and send no email.
    /// </summary>
    Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default);

    /// <summary>
    /// PR3: validates the submitted password against the configured Identity policy before any
    /// token lookup, then atomically consumes the presented single-use token, updates the
    /// password through Identity (new hash and SecurityStamp), invalidates every other open reset
    /// token and revokes every active refresh token. Unknown, expired, consumed, invalidated,
    /// superseded, deleted-account and losing-concurrency tokens all throw the same generic
    /// <c>RESET_INVALID</c> error. No access token, refresh token or session is issued.
    /// </summary>
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default);

    Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct = default);

    Task<CurrentUserResponse?> GetCurrentUserAsync(Guid userId, CancellationToken ct = default);
    Task ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken ct = default);

    /// <summary>
    /// Ends the caller's session. The access token is session-bound, so revoking the refresh
    /// row invalidates both the access token and any future refresh from the same session.
    /// A null session id (legacy token) revokes every active session for the account.
    /// </summary>
    Task LogoutAsync(Guid userId, Guid? sessionId, CancellationToken ct = default);

    Task<IReadOnlyList<UserSessionResponse>> GetActiveSessionsAsync(
        Guid userId, Guid? currentSessionId, CancellationToken ct = default);

    Task TerminateSessionAsync(Guid userId, Guid sessionId, CancellationToken ct = default);

    Task TerminateOtherSessionsAsync(
        Guid userId, Guid? currentSessionId, CancellationToken ct = default);
}
