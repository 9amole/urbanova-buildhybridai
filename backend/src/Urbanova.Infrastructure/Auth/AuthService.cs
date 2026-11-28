using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Urbanova.Application.Auth;
using Urbanova.Application.Companies;
using Urbanova.Application.Email;
using Urbanova.Application.Organizations;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Email;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Auth;

/// <summary>
/// Identity-backed auth use cases. Creates the Domain.User mirror row on register
/// (shared Guid with the Identity user) for ownership/audit display.
/// </summary>
public sealed class AuthService(
    UserManager<UrbanovaIdentityUser> users,
    SignInManager<UrbanovaIdentityUser> signIn,
    AppDbContext db,
    ITokenService tokens,
    IEmailOtpCodeService otpCodes,
    IOptions<JwtOptions> jwtOptions,
    IOptions<EmailVerificationOptions> verificationOptions,
    IOptions<PasswordResetOptions> passwordResetOptions,
    IEmailQueue emailQueue,
    IEnumerable<IPasswordValidator<UrbanovaIdentityUser>> passwordValidators,
    IAuditLogService audit,
    IHttpContextAccessor httpContext,
    IGoogleTokenVerifier googleTokenVerifier) : IAuthService
{
    private readonly JwtOptions _jwt = jwtOptions.Value;
    private readonly EmailVerificationOptions _verification = verificationOptions.Value;
    private readonly PasswordResetOptions _passwordReset = passwordResetOptions.Value;

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        var existing = await users.FindByEmailAsync(request.Email);
        if (existing is not null)
            throw new AuthException("EMAIL_TAKEN", "An account with this email already exists.");

        var user = new UrbanovaIdentityUser
        {
            UserName = request.Email,
            Email = request.Email,
            DisplayName = request.DisplayName,
        };
        // One transaction for Identity create + profile mirror + token issue: a failure
        // anywhere rolls everything back instead of stranding an account with no tokens
        // (whose retry would then misreport EMAIL_TAKEN). Runs inside the execution
        // strategy because EnableRetryOnFailure forbids user-initiated transactions.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var result = await users.CreateAsync(user, request.Password);
            if (!result.Succeeded)
            {
                // DuplicateUserName surfaces as EMAIL_TAKEN; anything else is a validation failure
                // (Identity already enforces password strength — API returns 400 via ProblemDetails).
                if (result.Errors.Any(e => e.Code.Contains("Duplicate", StringComparison.OrdinalIgnoreCase)))
                    throw new AuthException("EMAIL_TAKEN", "An account with this email already exists.");
                throw new AuthException("REGISTRATION_INVALID",
                    string.Join("; ", result.Errors.Select(e => e.Description)));
            }

            var companyId = await ResolveCompanyIdAsync(request.CompanyId, ct);
            db.DomainUsers.Add(new User
            {
                Id = user.Id,
                Email = user.Email!,
                DisplayName = user.DisplayName,
                CreatedBy = user.Id,
                CompanyId = companyId,
            });
            // Legacy directory companies (no OwnerId) keep the pre-Module-1 self-link
            // behavior, but the link must also be visible to organization management.
            // Organizations created by the multi-step wizard have an Owner and are
            // invitation-only (enforced in ResolveCompanyIdAsync).
            if (companyId is not null)
            {
                db.OrganizationMemberships.Add(new OrganizationMembership
                {
                    CompanyId = companyId.Value,
                    UserId = user.Id,
                    Role = OrganizationRole.Member,
                    CreatedBy = user.Id,
                });
            }
            await db.SaveChangesAsync(ct);

            var response = await IssueTokensAsync(user, ct);
            await tx.CommitAsync(ct);
            return response;
        });
    }

    public async Task RegisterWithCompanyAsync(
        RegisterWithCompanyRequest request, CancellationToken ct = default)
    {
        // VULN-001: validate the password profile BEFORE the email lookup so a weak password
        // fails with the same 400 for new and already-registered addresses — a differential
        // 400-vs-202 would otherwise re-open email enumeration through this endpoint.
        await EnsurePasswordMeetsPolicyAsync(request.Password);

        var existing = await users.FindByEmailAsync(request.Email);
        if (existing is not null)
        {
            // VULN-003: burn the same PBKDF2 work the creation path performs before the
            // neutral 202 is returned, so response latency no longer reveals whether the
            // email was already registered (the duplicate branch previously answered in
            // ~3 ms vs ~60 ms for creation on the same host).
            // The computed hash is discarded — never persisted and never logged. Only this
            // early-exit branch pays the extra cost; fresh registrations hash for real anyway.
            users.PasswordHasher.HashPassword(existing, request.Password);
            throw new AuthException("EMAIL_TAKEN", "An account with this email already exists.");
        }

        // The API validator already rejected unknown values; canonicalize defensively so a
        // direct caller can never persist a non-canonical variant of an allowed value.
        var companyType = CompanyAttributeValues.CanonicalCompanyType(request.Company.CompanyType)
            ?? throw new AuthException("REGISTRATION_INVALID", $"'{request.Company.CompanyType}' is not a valid company type.");
        var companySize = CompanyAttributeValues.CanonicalCompanySize(request.Company.CompanySize)
            ?? throw new AuthException("REGISTRATION_INVALID", $"'{request.Company.CompanySize}' is not a valid company size.");
        var industry = CompanyAttributeValues.CanonicalIndustry(request.Company.Industry)
            ?? throw new AuthException("REGISTRATION_INVALID", $"'{request.Company.Industry}' is not a valid industry.");
        var role = UserRoleValues.Canonical(request.Role)
            ?? throw new AuthException("REGISTRATION_INVALID", $"'{request.Role}' is not a valid role.");
        // Optional LinkedIn profile: blank means "none"; present values are canonicalized to
        // the HTTPS personal-profile form. Ownership of the URL is never verified.
        var linkedIn = string.IsNullOrWhiteSpace(request.LinkedIn)
            ? null
            : LinkedInProfileUrl.Normalize(request.LinkedIn)
                ?? throw new AuthException("REGISTRATION_INVALID", "LinkedIn must be a valid HTTPS personal profile URL.");

        // Account + company + link are created in ONE transaction: a failure at any step
        // (identity validation, duplicate race) leaves neither an account without its
        // company nor an orphaned company row. Runs inside the execution strategy because
        // EnableRetryOnFailure forbids user-initiated transactions.
        var strategy = db.Database.CreateExecutionStrategy();
        var verificationEmail = await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            var company = new Company
            {
                Name = request.Company.Name.Trim(),
                CompanyType = companyType,
                CompanySize = companySize,
                Industry = industry,
                Country = request.Company.Country.Trim(),
                City = request.Company.City.Trim(),
                Address = Normalize(request.Company.Address),
                Website = Normalize(request.Company.Website),
            };
            db.Companies.Add(company);

            var user = new UrbanovaIdentityUser
            {
                UserName = request.Email,
                Email = request.Email,
                DisplayName = request.FullName.Trim(),
                PhoneNumber = Normalize(request.PhoneNumber),
                // VULN-004: wizard accounts cannot sign in or obtain tokens until the
                // emailed single-use token is redeemed.
                RequiresEmailVerification = true,
                Status = AccountStatus.PendingVerification,
            };

            IdentityResult result;
            try
            {
                result = await users.CreateAsync(user, request.Password);
            }
            catch (DbUpdateException ex)
            {
                // Lost a duplicate-email race against a concurrent registration: the winner's
                // row now satisfies this query, so report EMAIL_TAKEN instead of a 500.
                db.ChangeTracker.Clear();
                if (await users.FindByEmailAsync(request.Email) is not null)
                    throw new AuthException("EMAIL_TAKEN", "An account with this email already exists.", ex);
                throw;
            }

            if (!result.Succeeded)
            {
                if (result.Errors.Any(e => e.Code.Contains("Duplicate", StringComparison.OrdinalIgnoreCase)))
                    throw new AuthException("EMAIL_TAKEN", "An account with this email already exists.");
                throw new AuthException("REGISTRATION_INVALID",
                    string.Join("; ", result.Errors.Select(e => e.Description)));
            }

            company.CreatedBy = user.Id;
            // The registrant owns the company they just created; the membership row makes
            // organization/team management usable immediately after registration.
            company.OwnerId = user.Id;
            db.DomainUsers.Add(new User
            {
                Id = user.Id,
                Email = user.Email!,
                DisplayName = user.DisplayName,
                Role = role,
                LinkedInUrl = linkedIn,
                CreatedBy = user.Id,
                CompanyId = company.Id,
                Status = AccountStatus.PendingVerification,
            });
            db.OrganizationMemberships.Add(new OrganizationMembership
            {
                CompanyId = company.Id,
                UserId = user.Id,
                Role = OrganizationRole.Owner,
                CreatedBy = user.Id,
            });

            // VULN-004: the single-use verification token is created in the SAME transaction
            // as account + company + link, so a failed registration can never strand a token
            // and a successful one always has exactly one. Only the SHA-256 hash is stored;
            // the raw token leaves through the delivered email — never persisted, never logged.
            var (verificationToken, verificationTokenHash) = tokens.CreateEmailVerificationToken();
            db.EmailVerificationTokens.Add(new EmailVerificationToken
            {
                UserId = user.Id,
                TokenHash = verificationTokenHash,
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(_verification.TokenLifetimeHours),
                CreatedBy = user.Id,
            });

            // PR2: the first OTP challenge is created in the SAME transaction as the account,
            // company and link. Only the HMAC-SHA256 hash is stored; the raw 6-digit code
            // leaves through the same delivered email and is never persisted or logged.
            var otpCode = otpCodes.CreateCode();
            db.EmailOtpChallenges.Add(new EmailOtpChallenge
            {
                UserId = user.Id,
                CodeHash = otpCodes.HashCode(otpCode),
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(_verification.OtpLifetimeMinutes),
                AttemptCount = 0,
                CreatedBy = user.Id,
            });
            await db.SaveChangesAsync(ct);

            // VULN-001: no tokens here — the API answers one neutral 202 for new and
            // already-registered emails alike; callers sign in via /api/auth/login.
            await tx.CommitAsync(ct);

            // Composed inside the strategy so a retry regenerates fresh secrets; enqueued
            // exactly once below, after the final successful commit. One email carries both
            // the 6-digit OTP and the legacy single-use link (compatibility period).
            return VerificationEmail.Compose(user.Email!, verificationToken, otpCode, _verification);
        });

        // Asynchronous hand-off after commit: SMTP/file-drop latency never reaches the
        // response, preserving the VULN-003 timing posture (enqueue is non-blocking).
        emailQueue.Enqueue(verificationEmail);
    }

    /// <summary>
    /// VULN-001: runs the configured Identity password validators without persisting anything,
    /// so weak-password failures are independent of whether the email address already exists.
    /// </summary>
    private async Task EnsurePasswordMeetsPolicyAsync(string password)
    {
        var errors = await ValidatePasswordAsync(password);
        if (errors.Count > 0)
            throw new AuthException("REGISTRATION_INVALID",
                string.Join("; ", errors.Select(e => e.Description)));
    }

    /// <summary>Runs every configured Identity password validator without persisting anything.</summary>
    private async Task<List<IdentityError>> ValidatePasswordAsync(string password)
    {
        var user = new UrbanovaIdentityUser();
        var errors = new List<IdentityError>();
        foreach (var validator in passwordValidators)
        {
            var result = await validator.ValidateAsync(users, user, password);
            if (!result.Succeeded)
                errors.AddRange(result.Errors);
        }
        return errors;
    }

    private static AuthValidationException PasswordValidationException(IEnumerable<IdentityError> errors) =>
        new(new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["NewPassword"] = errors
                .Select(e => e.Description)
                .Distinct(StringComparer.Ordinal)
                .ToArray(),
        });

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null)
        {
            await RecordAuthAuditAsync(
                null, "LOGIN_FAILED", new { email = request.Email, reason = "INVALID_CREDENTIALS" },
                outcome: "Failure", ct: ct);
            throw new AuthException("INVALID_CREDENTIALS", "Invalid email or password.");
        }

        // VULN-004: accounts pending email verification are gated here — deliberately
        // indistinguishable from invalid credentials (same 401 body, same PBKDF2 work, same
        // lockout accounting). A distinguishable answer would restore the register→login
        // enumeration oracle this gate exists to close.
        if (user.RequiresEmailVerification)
        {
            await RecordAuthAuditAsync(
                user.Id, "LOGIN_FAILED", new { reason = "EMAIL_UNVERIFIED" },
                outcome: "Failure", ct: ct);
            return await FailUnverifiedSignInAsync(user, request.Password);
        }

        var effectiveStatus = await GetEffectiveStatusAsync(user.Id, user.Status, ct);
        if (effectiveStatus != AccountStatus.Active)
        {
            // Suspended/deactivated accounts can never establish an authorized session, even
            // with a correct password. The response is intentionally generic.
            await RecordAuthAuditAsync(
                user.Id, "LOGIN_FAILED",
                new { reason = "ACCOUNT_" + effectiveStatus.ToString().ToUpperInvariant() },
                outcome: "Failure", ct: ct);
            throw new AuthException(
                "ACCOUNT_UNAVAILABLE", "This account cannot sign in. Contact support.");
        }

        // lockoutOnFailure: VULN-001 per-account backstop (5 failures → 15 min lockout).
        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            await RecordAuthAuditAsync(
                user.Id, "LOGIN_FAILED", new { reason = "ACCOUNT_LOCKED" },
                outcome: "Failure", ct: ct);
            throw new AuthException("ACCOUNT_LOCKED",
                "Account is temporarily locked after too many failed attempts. Try again later.");
        }
        if (!result.Succeeded)
        {
            await RecordAuthAuditAsync(
                user.Id, "LOGIN_FAILED", new { reason = "INVALID_CREDENTIALS" },
                outcome: "Failure", ct: ct);
            throw new AuthException("INVALID_CREDENTIALS", "Invalid email or password.");
        }

        // Last successful sign-in is informational; both the Identity row and the Domain
        // mirror receive the same instant so support views never disagree.
        var now = DateTimeOffset.UtcNow;
        await db.Users.Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastLoginAt, now), ct);
        await db.DomainUsers.Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LastLoginAt, now), ct);

        await RecordAuthAuditAsync(user.Id, "LOGIN_SUCCEEDED", null, ct: ct);

        return await IssueTokensAsync(user, ct);
    }

    /// <summary>
    /// VULN-004 parity path. Mirrors <c>CheckPasswordSignInAsync(lockoutOnFailure: true)</c>
    /// for accounts pending verification: locked accounts answer 423 before any password
    /// work; otherwise the password is verified (same PBKDF2 cost — the result is discarded)
    /// and the attempt is counted as a failure, reproducing the exact 401→…→423 progression
    /// of wrong-credential attempts. Always throws; never issues tokens.
    /// </summary>
    private async Task<AuthResponse> FailUnverifiedSignInAsync(UrbanovaIdentityUser user, string password)
    {
        if (await users.IsLockedOutAsync(user))
            throw new AuthException("ACCOUNT_LOCKED",
                "Account is temporarily locked after too many failed attempts. Try again later.");

        _ = await users.CheckPasswordAsync(user, password);
        await users.AccessFailedAsync(user);
        if (await users.IsLockedOutAsync(user))
            throw new AuthException("ACCOUNT_LOCKED",
                "Account is temporarily locked after too many failed attempts. Try again later.");

        throw new AuthException("INVALID_CREDENTIALS", "Invalid email or password.");
    }

    /// <summary>
    /// PR3 forgot-password issuance. The pre-transaction lookup is deliberately left as a
    /// normalized Identity lookup; every outcome (including suppression) then returns the same
    /// neutral response from the controller. Only an allowed issuance writes a row or queues mail.
    /// </summary>
    public async Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null)
            return;

        var strategy = db.Database.CreateExecutionStrategy();
        var message = await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // Clear state from a transient execution-strategy retry so a failed insert is never
            // replayed alongside the retry's fresh token row.
            db.ChangeTracker.Clear();

            // The authoritative Identity row is the first lock for every per-account operation.
            // A deleted account, or one deleted between the lookup and this read, is a silent
            // no-op. UPDLOCK/HOLDLOCK serializes all issuances for this account.
            var lockedUser = await db.Users
                .FromSqlInterpolated($"""
                    SELECT * FROM AspNetUsers WITH (UPDLOCK, HOLDLOCK)
                    WHERE Id = {user.Id}
                    """)
                .AsNoTracking()
                .Select(u => new { u.Id, u.Email })
                .SingleOrDefaultAsync(ct);
            if (lockedUser is null || string.IsNullOrWhiteSpace(lockedUser.Email))
                return null;

            var now = DateTimeOffset.UtcNow;

            // Lock the complete token history for this account, not just the active row, so the
            // cooldown and rolling-hour budget cannot race a second issuance. The query is
            // parameterized (FromSqlInterpolated), never string-concatenated.
            var issuanceTimes = await db.PasswordResetTokens
                .FromSqlInterpolated($"""
                    SELECT * FROM PasswordResetTokens WITH (UPDLOCK, HOLDLOCK)
                    WHERE UserId = {lockedUser.Id}
                    """)
                .AsNoTracking()
                .Select(t => t.CreatedAt)
                .ToListAsync(ct);

            if (issuanceTimes.Count > 0)
            {
                var latest = issuanceTimes.Max();
                if (now - latest < TimeSpan.FromSeconds(_passwordReset.CooldownSeconds))
                    return null;
            }

            var issuedInWindow = issuanceTimes.Count(t => t > now.AddHours(-1));
            if (issuedInWindow >= _passwordReset.MaxIssuancesPerHour)
                return null;

            var (rawToken, tokenHash) = tokens.CreatePasswordResetToken();

            // At most one open token: retire every previous open row in the same transaction.
            await db.PasswordResetTokens
                .Where(t => t.UserId == lockedUser.Id && t.ConsumedAt == null && t.InvalidatedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.InvalidatedAt, now)
                    .SetProperty(t => t.UpdatedAt, now), ct);

            db.PasswordResetTokens.Add(new PasswordResetToken
            {
                UserId = lockedUser.Id,
                TokenHash = tokenHash,
                ExpiresAt = now.AddMinutes(_passwordReset.TokenLifetimeMinutes),
                CreatedBy = lockedUser.Id,
            });

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // Backstop for a stale/racing writer: the filtered unique index allows exactly
                // one open token. The loser stays neutral (no email, no account signal).
                db.ChangeTracker.Clear();
                return null;
            }

            await tx.CommitAsync(ct);

            // Composed inside the strategy; enqueued exactly once after a successful commit.
            return PasswordResetEmail.Compose(lockedUser.Email, rawToken, _passwordReset);
        });

        if (message is not null)
        {
            emailQueue.Enqueue(message);
            await RecordAuthAuditAsync(
                user.Id, "PASSWORD_RESET_REQUESTED", new { channel = "email" }, ct: ct);
        }
    }

    /// <summary>
    /// PR3 reset. Password policy is checked first (before the token hash lookup), then the
    /// authoritative user row and the presented token row are locked in the same order as
    /// forgot-password. Identity performs the password hash/SecurityStamp update; token
    /// consumption, sibling invalidation and refresh-token revocation commit atomically.
    /// </summary>
    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        // Must happen before any token lookup so a weak password never reveals whether a token
        // exists and always uses the same VALIDATION_FAILED envelope.
        var policyErrors = await ValidatePasswordAsync(request.NewPassword);
        if (policyErrors.Count > 0)
            throw PasswordValidationException(policyErrors);

        var tokenHash = tokens.HashPasswordResetToken(request.Token);
        var candidate = await db.PasswordResetTokens
            .AsNoTracking()
            .Where(t => t.TokenHash == tokenHash)
            .Select(t => new { t.UserId })
            .SingleOrDefaultAsync(ct);
        if (candidate is null)
            throw InvalidPasswordReset();

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // Clear any leftover state from a transient execution-strategy retry, then take the
            // same first lock as forgot-password: the authoritative AspNetUsers row.
            db.ChangeTracker.Clear();
            var user = await db.Users
                .FromSqlInterpolated($"""
                    SELECT * FROM AspNetUsers WITH (UPDLOCK, HOLDLOCK)
                    WHERE Id = {candidate.UserId}
                    """)
                .SingleOrDefaultAsync(ct);
            if (user is null)
                throw InvalidPasswordReset();

            // User lock acquired first; now lock the presented token row by its hash.
            var storedToken = await db.PasswordResetTokens
                .FromSqlInterpolated($"""
                    SELECT * FROM PasswordResetTokens WITH (UPDLOCK, HOLDLOCK)
                    WHERE TokenHash = {tokenHash}
                    """)
                .AsNoTracking()
                .SingleOrDefaultAsync(ct);

            var now = DateTimeOffset.UtcNow;
            if (storedToken is null
                || storedToken.UserId != user.Id
                || !storedToken.IsActive(now))
            {
                throw InvalidPasswordReset();
            }

            // Identity abstraction: RemovePassword/AddPassword use the configured password
            // hasher and both update the SecurityStamp through UserManager.UpdateUserAsync.
            // They participate in the ambient transaction; any later failure rolls both back.
            // ResetPasswordAsync only removes an existing password when one exists; passwordless
            // accounts (e.g. Google-only) go straight to AddPasswordAsync and safely gain a password.
            if (await users.HasPasswordAsync(user))
            {
                var removed = await users.RemovePasswordAsync(user);
                if (!removed.Succeeded)
                    throw PasswordValidationException(removed.Errors);
            }

            var added = await users.AddPasswordAsync(user, request.NewPassword);
            if (!added.Succeeded)
                throw PasswordValidationException(added.Errors);

            // Single-use consumption is conditional on the state observed under the lock. A
            // losing concurrent request updates zero rows and receives the same generic error.
            var consumed = await db.PasswordResetTokens
                .Where(t => t.Id == storedToken.Id
                            && t.TokenHash == tokenHash
                            && t.ConsumedAt == null
                            && t.InvalidatedAt == null
                            && t.ExpiresAt > now)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.ConsumedAt, now)
                    .SetProperty(t => t.UpdatedAt, now), ct);
            if (consumed != 1)
                throw InvalidPasswordReset();

            // A reset retires every other open reset token in the same commit.
            await db.PasswordResetTokens
                .Where(t => t.UserId == user.Id
                            && t.Id != storedToken.Id
                            && t.ConsumedAt == null
                            && t.InvalidatedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.InvalidatedAt, now)
                    .SetProperty(t => t.UpdatedAt, now), ct);

            // Revoke every active refresh token. Access JWTs are not version-checked in this PR
            // and remain valid until their current expiry (documented residual).
            await db.RefreshTokens
                .Where(r => r.UserId == user.Id && r.RevokedAt == null && r.ExpiresAt > now)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.RevokedAt, now)
                    .SetProperty(r => r.UpdatedAt, now), ct);

            await tx.CommitAsync(ct);
        });

        await RecordAuthAuditAsync(
            candidate.UserId, "PASSWORD_RESET_COMPLETED",
            new { sessionsRevoked = true }, ct: ct);
    }

    private static AuthException InvalidPasswordReset() =>
        new("RESET_INVALID", "The password reset link is invalid or has expired.");

    public async Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct = default)
    {
        var hash = tokens.HashRefreshToken(request.RefreshToken);
        var stored = await db.RefreshTokens.SingleOrDefaultAsync(r => r.TokenHash == hash, ct);
        if (stored is null || !stored.IsActive(DateTimeOffset.UtcNow))
        {
            // Re-presenting a rotated token signals reuse (possible theft): revoke the
            // whole descendant chain so the stolen lineage cannot be used further.
            if (stored?.ReplacedByTokenHash is not null)
                await RevokeFamilyAsync(stored, ct);
            throw new AuthException("INVALID_REFRESH_TOKEN", "Refresh token is invalid or expired.");
        }

        var user = await users.FindByIdAsync(stored.UserId.ToString());
        var effectiveStatus = user is null
            ? AccountStatus.Deactivated
            : await GetEffectiveStatusAsync(user.Id, user.Status, ct);

        if (user is null
            || user.RequiresEmailVerification
            || effectiveStatus != AccountStatus.Active)
        {
            // VULN-004 defense-in-depth: an account pending verification can never refresh a
            // session. Suspended/deactivated accounts likewise lose every session immediately
            // (the access token's sid would also fail validation on the next request).
            stored.RevokedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            throw new AuthException("INVALID_REFRESH_TOKEN", "Refresh token is invalid or expired.");
        }

        // Rotate: revoke the presented token, issue a fresh pair (reuse detection via ReplacedByTokenHash).
        var (newToken, newHash) = tokens.CreateRefreshToken();
        stored.RevokedAt = DateTimeOffset.UtcNow;
        stored.ReplacedByTokenHash = newHash;
        var newSession = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = newHash,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(_jwt.RefreshTokenDays),
            CreatedBy = user.Id,
        };
        db.RefreshTokens.Add(newSession);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another concurrent request has already rotated or revoked this refresh token.
            // Under token rotation semantics, attempting to rotate an already-rotated token is unauthorized.
            try
            {
                db.ChangeTracker.Clear();
                var fresh = await db.RefreshTokens.SingleOrDefaultAsync(r => r.TokenHash == hash, ct);
                if (fresh?.ReplacedByTokenHash is not null)
                {
                    await RevokeFamilyAsync(fresh, ct);
                }
            }
            catch
            {
                // Best-effort family revocation under race
            }

            throw new AuthException("INVALID_REFRESH_TOKEN", "Refresh token is invalid or expired.");
        }

        // The rotated access token is bound to the replacement session row, so revoking the
        // presented session stops access immediately while the new session stays usable.
        var (access, expires) = tokens.CreateAccessToken(
            user.Id, user.Email!, newSession.Id, user.IsPlatformAdmin);
        var company = await LoadCompanySummaryAsync(user.Id, ct);
        return new AuthResponse(access, newToken, expires, user.Id, user.Email!, company);
    }

    /// <summary>Walks ReplacedByTokenHash links (cycle-guarded) revoking every active descendant.</summary>
    private async Task RevokeFamilyAsync(RefreshToken start, CancellationToken ct)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { start.TokenHash };
        var next = start.ReplacedByTokenHash;
        var dirty = false;
        for (var hops = 0; hops < 100 && next is not null && seen.Add(next); hops++)
        {
            var token = await db.RefreshTokens.SingleOrDefaultAsync(r => r.TokenHash == next, ct);
            if (token is null)
                break;
            if (token.RevokedAt is null)
            {
                token.RevokedAt = DateTimeOffset.UtcNow;
                dirty = true;
            }
            next = token.ReplacedByTokenHash;
        }
        if (dirty)
            await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// VULN-004: redeems the single-use verification token delivered by email.
    /// PR2 coexistence: the link and the OTP both activate the same account; whichever
    /// succeeds first invalidates the other in the same transaction, and a second verification
    /// of an already-verified account fails the generic error instead of contradicting it.
    /// </summary>
    public async Task VerifyEmailAsync(VerifyEmailRequest request, CancellationToken ct = default)
    {
        var hash = tokens.HashEmailVerificationToken(request.Token);
        var stored = await db.EmailVerificationTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(t => t.TokenHash == hash, ct);

        // One identical failure for unknown, expired and already-consumed tokens alike —
        // the response describes the token only, never the account behind it.
        if (stored is null)
            throw InvalidVerification();

        var user = await users.FindByIdAsync(stored.UserId.ToString());
        if (user is null)
            throw InvalidVerification();

        // Coexistence: once the account is verified (by link or by OTP), the legacy link can
        // no longer activate anything. Same generic failure as an invalid token.
        if (!user.RequiresEmailVerification && user.EmailConfirmed)
            throw InvalidVerification();

        var now = DateTimeOffset.UtcNow;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // Pending -> verified is the serialization gate for concurrent link/OTP
            // redemption: whichever path loses sees zero rows here and takes the generic
            // failure, so the account flips exactly once.
            var userUpdated = await db.Users
                .Where(u => u.Id == user.Id && u.RequiresEmailVerification && !u.EmailConfirmed)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.RequiresEmailVerification, false)
                    .SetProperty(u => u.EmailConfirmed, true)
                    .SetProperty(u => u.Status, AccountStatus.Active)
                    .SetProperty(u => u.EmailVerifiedAt, now)
                    .SetProperty(u => u.ConcurrencyStamp, Guid.NewGuid().ToString()), ct);
            if (userUpdated != 1)
                throw InvalidVerification();

            // Keep the Domain mirror in lockstep: protected operations read this row too.
            await db.DomainUsers
                .Where(u => u.Id == user.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.Status, AccountStatus.Active)
                    .SetProperty(u => u.EmailVerifiedAt, now)
                    .SetProperty(u => u.UpdatedAt, now), ct);

            // Single-use: consume only if still unused AND unexpired. A concurrent or
            // replayed redemption updates zero rows and takes the same generic failure;
            // the transaction rolls back, so a failed redemption never burns the token.
            var consumed = await db.EmailVerificationTokens
                .Where(t => t.TokenHash == hash && t.ConsumedAt == null && t.ExpiresAt > now)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.ConsumedAt, now), ct);
            if (consumed != 1)
                throw InvalidVerification();

            // Coexistence: any active OTP is invalidated in the same transaction, so it can
            // never verify an account that was already activated through the link. The link
            // row itself is preserved (consumed above) for audit.
            await db.EmailOtpChallenges
                .Where(c => c.UserId == user.Id && c.ConsumedAt == null && c.InvalidatedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.InvalidatedAt, now)
                    .SetProperty(c => c.UpdatedAt, now), ct);

            await tx.CommitAsync(ct);
        });

        await RecordAuthAuditAsync(
            user.Id, "EMAIL_VERIFIED", new { method = "link" }, ct: ct);
    }

    private static AuthException InvalidVerification() =>
        new("VERIFICATION_INVALID", "This verification link is invalid or has expired.");

    /// <summary>
    /// PR2: redeems the emailed 6-digit OTP. Every failure (wrong, expired, consumed,
    /// superseded, exhausted, unknown email, already-verified account) throws the same
    /// generic <c>VERIFICATION_INVALID</c> error; success issues no tokens.
    /// </summary>
    public async Task VerifyEmailOtpAsync(VerifyEmailOtpRequest request, CancellationToken ct = default)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null || !user.RequiresEmailVerification)
            throw InvalidOtpVerification();

        var now = DateTimeOffset.UtcNow;
        // The filtered unique index guarantees at most one open challenge, so this lookup can
        // never be ambiguous; superseded/consumed/invalidated rows are excluded by the flags.
        var challenge = await db.EmailOtpChallenges
            .AsNoTracking()
            .Where(c => c.UserId == user.Id && c.ConsumedAt == null && c.InvalidatedAt == null)
            .OrderByDescending(c => c.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (challenge is null || now >= challenge.ExpiresAt)
            throw InvalidOtpVerification();

        if (!otpCodes.VerifyCode(request.Code, challenge.CodeHash))
        {
            // Wrong code: bump the attempt counter atomically. The conditional WHERE caps the
            // counter at the approved maximum and never revives an invalidated row, and the
            // CASE invalidates the challenge exactly when the fifth wrong attempt lands.
            var maxAttempts = _verification.OtpMaxAttempts;
            await db.EmailOtpChallenges
                .Where(c => c.Id == challenge.Id
                            && c.ConsumedAt == null
                            && c.InvalidatedAt == null
                            && c.ExpiresAt > now
                            && c.AttemptCount < maxAttempts)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.AttemptCount, c => c.AttemptCount + 1)
                    .SetProperty(c => c.InvalidatedAt,
                        c => c.AttemptCount + 1 >= maxAttempts ? now : c.InvalidatedAt)
                    .SetProperty(c => c.UpdatedAt, now), ct);
            throw InvalidOtpVerification();
        }

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // Pending -> verified is the serialization gate shared with link verification:
            // exactly one of the two concurrent paths can flip the account.
            var userUpdated = await db.Users
                .Where(u => u.Id == user.Id && u.RequiresEmailVerification && !u.EmailConfirmed)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.RequiresEmailVerification, false)
                    .SetProperty(u => u.EmailConfirmed, true)
                    .SetProperty(u => u.Status, AccountStatus.Active)
                    .SetProperty(u => u.EmailVerifiedAt, now)
                    .SetProperty(u => u.ConcurrencyStamp, Guid.NewGuid().ToString()), ct);
            if (userUpdated != 1)
                throw InvalidOtpVerification();

            await db.DomainUsers
                .Where(u => u.Id == user.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.Status, AccountStatus.Active)
                    .SetProperty(u => u.EmailVerifiedAt, now)
                    .SetProperty(u => u.UpdatedAt, now), ct);

            // Consume the OTP exactly once; a concurrent correct submission that lost the
            // user-row gate above can never reach this statement.
            var consumed = await db.EmailOtpChallenges
                .Where(c => c.Id == challenge.Id
                            && c.ConsumedAt == null
                            && c.InvalidatedAt == null
                            && c.ExpiresAt > now)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.ConsumedAt, now)
                    .SetProperty(c => c.UpdatedAt, now), ct);
            if (consumed != 1)
                throw InvalidOtpVerification();

            // Coexistence: keep the link row for audit but consume any outstanding link token
            // in the same transaction, so a later (or concurrent) link redemption cannot also
            // succeed. A concurrent link path that already consumed its row makes this update
            // a no-op, but that path's own user-row gate would have lost instead.
            await db.EmailVerificationTokens
                .Where(t => t.UserId == user.Id && t.ConsumedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.ConsumedAt, now)
                    .SetProperty(t => t.UpdatedAt, now), ct);

            await tx.CommitAsync(ct);
        });

        await RecordAuthAuditAsync(
            user.Id, "EMAIL_VERIFIED", new { method = "otp" }, ct: ct);
    }

    private static AuthException InvalidOtpVerification() =>
        new("VERIFICATION_INVALID", "The verification code is invalid or has expired.");

    /// <summary>
    /// PR2: issues a new OTP for a pending account when the 60-second cooldown and the
    /// 5-issuances-per-rolling-hour account budget allow it. Every other account state
    /// (unknown, already verified, cooling down, over budget, lost parallel race) is a
    /// silent no-op so the caller's 202 body stays byte-identical.
    /// </summary>
    public async Task ResendVerificationAsync(ResendVerificationRequest request, CancellationToken ct = default)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null || !user.RequiresEmailVerification)
            return;

        var now = DateTimeOffset.UtcNow;
        var strategy = db.Database.CreateExecutionStrategy();
        var message = await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // The account snapshot read before the transaction can be stale: a concurrent link
            // or OTP verification may have committed in between. Re-read the authoritative row
            // under UPDLOCK/HOLDLOCK — the same first lock both verification paths take — so a
            // verification either commits before this read (and suppresses the issuance) or
            // waits until this resend commits. A no-longer-pending account gets no challenge,
            // no invalidation and no email; the caller still returns the neutral 202.
            var pending = await db.Users
                .FromSqlInterpolated($"""
                    SELECT * FROM AspNetUsers WITH (UPDLOCK, HOLDLOCK)
                    WHERE Id = {user.Id}
                    """)
                .AsNoTracking()
                .Select(u => new { u.RequiresEmailVerification, u.EmailConfirmed, u.Email })
                .SingleOrDefaultAsync(ct);
            if (pending is null || !pending.RequiresEmailVerification || pending.EmailConfirmed)
                return null;

            // Account-specific protections are enforced here, transactionally: 60-second
            // cooldown, 5 issuances in the rolling previous hour, then exactly one active
            // challenge (previous active row invalidated before the new one is inserted).
            // Serialize resends for this account: UPDLOCK/HOLDLOCK turns the cooldown/limit
            // checks, previous-OTP invalidation and insertion into one critical section. A
            // parallel resend waits here, then observes the fresh CreatedAt and is suppressed
            // by the cooldown instead of issuing another challenge/email.
            var latestIssuedAt = await db.EmailOtpChallenges
                .FromSqlInterpolated($"""
                    SELECT * FROM EmailOtpChallenges WITH (UPDLOCK, HOLDLOCK)
                    WHERE UserId = {user.Id}
                    """)
                .AsNoTracking()
                .OrderByDescending(c => c.CreatedAt)
                .Select(c => (DateTimeOffset?)c.CreatedAt)
                .FirstOrDefaultAsync(ct);
            if (latestIssuedAt is not null
                && now - latestIssuedAt.Value < TimeSpan.FromSeconds(_verification.OtpResendCooldownSeconds))
                return null;

            var issuedInWindow = await db.EmailOtpChallenges
                .CountAsync(c => c.UserId == user.Id && c.CreatedAt > now.AddHours(-1), ct);
            if (issuedInWindow >= _verification.OtpMaxIssuancesPerHour)
                return null;

            var code = otpCodes.CreateCode();
            var codeHash = otpCodes.HashCode(code);

            await db.EmailOtpChallenges
                .Where(c => c.UserId == user.Id && c.ConsumedAt == null && c.InvalidatedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.InvalidatedAt, now)
                    .SetProperty(c => c.UpdatedAt, now), ct);

            db.EmailOtpChallenges.Add(new EmailOtpChallenge
            {
                UserId = user.Id,
                CodeHash = codeHash,
                ExpiresAt = now.AddMinutes(_verification.OtpLifetimeMinutes),
                AttemptCount = 0,
                CreatedBy = user.Id,
            });

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // Two parallel resends: the filtered unique index allows exactly one open
                // challenge. The loser stays neutral — no email, no account-state signal.
                db.ChangeTracker.Clear();
                return null;
            }

            await tx.CommitAsync(ct);
            return VerificationEmail.ComposeResend(pending.Email ?? user.Email!, code, _verification);
        });

        if (message is not null)
            emailQueue.Enqueue(message);
    }

    /// <summary>SQL Server duplicate-key numbers for unique indexes and unique constraints.</summary>
    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException sql && (sql.Number == 2601 || sql.Number == 2627);

    public async Task<CurrentUserResponse?> GetCurrentUserAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
            return null;
        var company = await LoadCompanySummaryAsync(userId, ct);
        var profile = await db.DomainUsers
            .Where(u => u.Id == userId)
            .Select(u => new { u.Role, u.LinkedInUrl })
            .SingleOrDefaultAsync(ct);
        return new CurrentUserResponse(
            user.Id, user.Email!, user.DisplayName, company, profile?.Role, user.PhoneNumber, profile?.LinkedInUrl);
    }

    /// <summary>Trims present values and maps whitespace-only optional input to null.</summary>
    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Validates an optional register-time company link (400 when unknown). Companies that
    /// already have an Owner are Module 1 organizations: joining them requires an invitation
    /// so a caller who learns a company id can never self-assign membership.
    /// </summary>
    private async Task<Guid?> ResolveCompanyIdAsync(Guid? companyId, CancellationToken ct)
    {
        if (companyId is null)
            return null;
        var company = await db.Companies
            .Where(c => c.Id == companyId.Value)
            .Select(c => new { c.Id, c.OwnerId })
            .SingleOrDefaultAsync(ct);
        if (company is null)
            throw new AuthException("REGISTRATION_INVALID", $"Company '{companyId}' was not found.");
        if (company.OwnerId is not null)
            throw new AuthException(
                "REGISTRATION_INVALID",
                "This organization requires an invitation. Ask an organization administrator to invite this email address.");
        return company.Id;
    }

    private async Task<Application.Companies.CompanySummary?> LoadCompanySummaryAsync(Guid userId, CancellationToken ct)
    {
        var company = await db.DomainUsers
            .Where(u => u.Id == userId)
            .Select(u => u.Company)
            .SingleOrDefaultAsync(ct);
        return company is null ? null : new Application.Companies.CompanySummary(company.Id, company.Name);
    }

    private async Task<AuthResponse> IssueTokensAsync(UrbanovaIdentityUser user, CancellationToken ct)
    {
        // Persist the session row first: its id is the access token's sid claim, so logout
        // and session revocation can invalidate the JWT before its natural expiry.
        var (refresh, hash) = tokens.CreateRefreshToken();
        var session = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = hash,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(_jwt.RefreshTokenDays),
            CreatedBy = user.Id,
        };
        db.RefreshTokens.Add(session);

        var (access, expires) = tokens.CreateAccessToken(
            user.Id, user.Email!, session.Id, user.IsPlatformAdmin);
        await db.SaveChangesAsync(ct);
        var company = await LoadCompanySummaryAsync(user.Id, ct);
        return new AuthResponse(access, refresh, expires, user.Id, user.Email!, company);
    }
    public async Task ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken ct = default)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
            throw new AuthException("USER_NOT_FOUND", "User not found.");

        // Passwordless accounts (e.g. Google-only) have no password to change; no lockout side effects.
        // Safe recovery for a passwordless account is forgot-password / reset (or remain Google-only).
        if (!await users.HasPasswordAsync(user))
        {
            await RecordAuthAuditAsync(
                user.Id, "PASSWORD_CHANGE_FAILED", new { reason = "PASSWORD_NOT_SET" },
                outcome: "Failure", ct: ct);
            throw new AuthException(
                "PASSWORD_NOT_SET",
                "This account does not have a password yet. Use 'Forgot password?' to set one.");
        }

        if (string.Equals(request.CurrentPassword, request.NewPassword, StringComparison.Ordinal))
        {
            throw new AuthValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["NewPassword"] = ["New password must be different from current password."]
            });
        }

        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code == "PasswordMismatch"))
            {
                throw new AuthException("INVALID_CURRENT_PASSWORD", "The current password is incorrect.");
            }

            throw PasswordValidationException(result.Errors);
        }

        var now = DateTimeOffset.UtcNow;
        await db.RefreshTokens
            .Where(r => r.UserId == user.Id && r.RevokedAt == null && r.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.RevokedAt, now)
                .SetProperty(r => r.UpdatedAt, now), ct);

        await RecordAuthAuditAsync(
            user.Id, "PASSWORD_CHANGED", new { sessionsRevoked = true }, ct: ct);
    }

    /// <summary>
    /// Ends the caller's current session by revoking its refresh-token row. Access tokens are
    /// session-bound, so the same JWT is rejected on its next protected request. When the token
    /// carries no sid (legacy), every active session is revoked defensively.
    /// </summary>
    public async Task LogoutAsync(Guid userId, Guid? sessionId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var revoked = sessionId.HasValue
            ? await db.RefreshTokens
                .Where(r => r.UserId == userId
                            && r.Id == sessionId.Value
                            && r.RevokedAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.RevokedAt, now)
                    .SetProperty(r => r.UpdatedAt, now), ct)
            : await db.RefreshTokens
                .Where(r => r.UserId == userId && r.RevokedAt == null && r.ExpiresAt > now)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.RevokedAt, now)
                    .SetProperty(r => r.UpdatedAt, now), ct);

        await RecordAuthAuditAsync(
            userId, "LOGOUT", new { sessionsRevoked = revoked, scoped = sessionId.HasValue }, ct: ct);
    }

    public async Task<IReadOnlyList<UserSessionResponse>> GetActiveSessionsAsync(
        Guid userId, Guid? currentSessionId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var activeTokens = await db.RefreshTokens
            .AsNoTracking()
            .Where(r => r.UserId == userId && r.RevokedAt == null && r.ExpiresAt > now)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct);

        // The caller's own sid is authoritative. The newest-row fallback only covers legacy
        // tokens issued before session binding, never a valid new token.
        var currentId = currentSessionId ?? activeTokens.FirstOrDefault()?.Id;

        return activeTokens
            .Select(r => new UserSessionResponse(
                r.Id,
                r.CreatedAt,
                r.ExpiresAt,
                r.Id == currentId))
            .ToList();
    }

    public async Task TerminateSessionAsync(Guid userId, Guid sessionId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var revoked = await db.RefreshTokens
            .Where(r => r.UserId == userId && r.Id == sessionId && r.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.RevokedAt, now)
                .SetProperty(r => r.UpdatedAt, now), ct);

        if (revoked > 0)
        {
            await RecordAuthAuditAsync(
                userId, "SESSION_REVOKED", new { sessionId }, ct: ct);
        }
    }

    public async Task TerminateOtherSessionsAsync(
        Guid userId, Guid? currentSessionId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;

        // Only the caller's own session survives "sign out all other sessions". The sid in
        // the presented access token identifies it exactly — never "the newest row", which
        // could revoke the caller when another device signed in later.
        var currentId = currentSessionId ?? await db.RefreshTokens
            .Where(r => r.UserId == userId && r.RevokedAt == null && r.ExpiresAt > now)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => (Guid?)r.Id)
            .FirstOrDefaultAsync(ct);

        if (currentId is null)
            return;

        var revoked = await db.RefreshTokens
            .Where(r => r.UserId == userId
                        && r.RevokedAt == null
                        && r.ExpiresAt > now
                        && r.Id != currentId.Value)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.RevokedAt, now)
                .SetProperty(r => r.UpdatedAt, now), ct);

        await RecordAuthAuditAsync(
            userId, "OTHER_SESSIONS_REVOKED", new { sessionsRevoked = revoked }, ct: ct);
    }

    /// <summary>Effective account status across the Identity row and the Domain mirror.</summary>
    private async Task<AccountStatus> GetEffectiveStatusAsync(
        Guid userId, AccountStatus identityStatus, CancellationToken ct)
    {
        var domainStatus = await db.DomainUsers
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => (AccountStatus?)u.Status)
            .SingleOrDefaultAsync(ct);

        if (identityStatus == AccountStatus.Deactivated || domainStatus == AccountStatus.Deactivated)
            return AccountStatus.Deactivated;
        if (identityStatus == AccountStatus.Suspended || domainStatus == AccountStatus.Suspended)
            return AccountStatus.Suspended;
        if (identityStatus == AccountStatus.PendingVerification
            || domainStatus == AccountStatus.PendingVerification)
            return AccountStatus.PendingVerification;
        return AccountStatus.Active;
    }

    // ============================ Google Sign-In ============================
    //
    // POST /api/auth/google. Cryptographic verification happens in IGoogleTokenVerifier; this
    // method applies Urbanova authorization/account policy. NO Google claim can grant tenant,
    // organization, role, membership, CompanyId or PlatformAdmin; hosted-domain/profile/role
    // claims are never read. The raw Google ID token is never logged, persisted, audited or
    // returned. Google sub is never logged/audited. Effective account status, lockout and
    // ValidateLiveSessionAsync remain fully in force; a Google session is the SAME session-bound
    // Urbanova JWT + refresh session as password login (IssueTokensAsync).

    private const string GoogleProvider = "Google";
    private const string GoogleLoginSucceededAction = "GOOGLE_LOGIN_SUCCEEDED";
    private const string GoogleLoginFailedAction = "GOOGLE_LOGIN_FAILED";
    private const string GoogleAccountMismatchCode = "GOOGLE_ACCOUNT_MISMATCH";
    private const string AccountUnavailableCode = "ACCOUNT_UNAVAILABLE";
    private const string AccountLockedCode = "ACCOUNT_LOCKED";
    private const string GoogleTokenInvalidCode = "GOOGLE_TOKEN_INVALID";
    /// <summary>
    /// F-08: STABLE INTERNAL-ERROR code (HTTP 500) for invariant / persistence / account-activation
    /// failures. NOT an authentication failure (never 401); internal exception details are never
    /// exposed; message is a fixed safe string. The audit action name GOOGLE_LOGIN_FAILED is separate.
    /// </summary>
    private const string GoogleLoginFailedCode = "GOOGLE_LOGIN_FAILED";
    private const string GoogleLoginInternalMessage = "Google sign-in failed due to an internal error.";

    /// <summary>
    /// Pending/unverified account found by email whose pre-existing state cannot be proven safe
    /// (e.g. pre-existing organization membership created during an unverified registration, or a
    /// company link). Fail closed; no automatic activation/linking. Stable error code.
    /// </summary>
    private const string PendingAccountRecoveryCode = "GOOGLE_PENDING_ACCOUNT_REQUIRES_RECOVERY";

    // membershipPolicy audit outcomes
    private const string MembershipPolicyNone = "none";                       // no organization memberships
    private const string MembershipPolicyPreservedActive = "preserved-active-verified";
    private const string MembershipPolicyFailedClosed = "failed-closed-untrusted-pending";
    private const string MembershipPolicyRevokedUntrusted = "no-untrusted-pending";

    /// <summary>Captured pre-link account state (no secrets, no sub, no email, no raw claims).</summary>
    private sealed record GooglePreLinkState(
        bool WasEmailConfirmed,
        bool WasPendingVerification,
        bool WasUnverified,
        bool HadPassword,
        int ActiveRefreshSessions,
        int OrganizationMemberships,
        int ExistingExternalLogins,
        bool HadGoogleLogin);

    public async Task<AuthResponse> GoogleLoginAsync(GoogleLoginRequest request, CancellationToken ct = default)
    {
        // --- 1. Cryptographic verification (raw token is passed only here; never logged/echoed) ---
        GoogleVerifiedIdentity identity;
        try
        {
            identity = await googleTokenVerifier.VerifyAsync((request.IdToken ?? string.Empty).Trim(), ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (AuthException ex)
        {
            await SafeGoogleAuditAsync(null, GoogleLoginFailedAction,
                new { newUser = (bool?)null, existingUser = (bool?)null, linkedByGoogleSubject = (bool?)null,
                    linkedByEmail = (bool?)null, wasUnverified = (bool?)null, passwordRemoved = false,
                    sessionsRevoked = (int?)null, membershipPolicy = MembershipPolicyNone,
                    errorCode = ex.ErrorCode },
                "Failure", ct);
            throw;
        }
        catch (Exception ex)
        {
            // F-08: a non-AuthException from verification is an INVARIANT/internal failure, NOT an
            // invalid credential. No third-party exception content capable of echoing raw token
            // material; stable internal code only; never 401.
            await SafeGoogleAuditAsync(null, GoogleLoginFailedAction,
                new { newUser = (bool?)null, existingUser = (bool?)null, linkedByGoogleSubject = (bool?)null,
                    linkedByEmail = (bool?)null, wasUnverified = (bool?)null, passwordRemoved = false,
                    sessionsRevoked = (int?)null, membershipPolicy = MembershipPolicyNone,
                    errorCode = GoogleLoginFailedCode },
                "Failure", ct);
            throw new AuthException(GoogleLoginFailedCode, GoogleLoginInternalMessage, ex);
        }

        // Defensively reject a null/incomplete verified identity; never trust third-party content.
        if (identity is null || string.IsNullOrWhiteSpace(identity.Subject) || string.IsNullOrWhiteSpace(identity.Email))
        {
            await SafeGoogleAuditAsync(null, GoogleLoginFailedAction,
                new { errorCode = GoogleTokenInvalidCode, membershipPolicy = MembershipPolicyNone, passwordRemoved = false, sessionsRevoked = (int?)null },
                "Failure", ct);
            throw new AuthException(GoogleTokenInvalidCode, "Invalid or expired Google sign-in token.");
        }

        // Re-assert the verified-email requirement defensively (verifier already enforces it).
        if (!identity.EmailVerified)
        {
            await SafeGoogleAuditAsync(null, GoogleLoginFailedAction,
                new { errorCode = "GOOGLE_EMAIL_UNVERIFIED", membershipPolicy = MembershipPolicyNone,
                    passwordRemoved = false, sessionsRevoked = (int?)null },
                "Failure", ct);
            throw new AuthException("GOOGLE_EMAIL_UNVERIFIED",
                "Your Google email address must be verified before signing in.");
        }

        var email = identity.Email.Trim();              // normalized email lookup (Identity NormalizedEmail)
        var subject = identity.Subject.Trim();          // Google sub authoritative; never logged
        var now = DateTimeOffset.UtcNow;

        // --- 2. Account resolution. Google sub first (authoritative after linking); then normalized email. ---
        // F-08: any invariant / persistence / account-activation failure in this section maps to a
        // stable 500 (GOOGLE_LOGIN_FAILED); it is NEVER an authentication failure (never 401) and
        // internal exception detail is never exposed. Concurrent conflicts are handled inside.
        try
        {
            var user = await users.FindByLoginAsync(GoogleProvider, subject);
            var linkedByLogin = user is not null;
            if (user is null)
                user = await users.FindByEmailAsync(email);

            if (user is not null)
                return await SignInExistingGoogleUserAsync(user, subject, email, identity.FullName, linkedByLogin, now, ct);

            return await CreateGoogleUserAsync(subject, email, identity.FullName, now, ct);
        }
        catch (AuthException)
        {
            throw; // stable auth-failure codes (401/403/423/503...) pass through unchanged
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // F-08: persistence/invariant failure -> stable 500; audit best-effort; no internals.
            await SafeGoogleAuditAsync(null, GoogleLoginFailedAction,
                new { errorCode = GoogleLoginFailedCode, membershipPolicy = MembershipPolicyNone, passwordRemoved = false, sessionsRevoked = (int?)null },
                "Failure", ct);
            throw new AuthException(GoogleLoginFailedCode, GoogleLoginInternalMessage, ex);
        }
    }

    private async Task<AuthResponse> SignInExistingGoogleUserAsync(
        UrbanovaIdentityUser user,
        string subject,
        string email,
        string? fullName,
        bool linkedByLogin,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var userId = user.Id;
        var linkedByEmail = !linkedByLogin;

        // --- Lockout + effective account status BEFORE any mutation. ---
        if (await users.IsLockedOutAsync(user))
        {
            await SafeGoogleAuditAsync(userId, GoogleLoginFailedAction,
                new { existingUser = true, linkedByGoogleSubject = linkedByLogin, linkedByEmail,
                    errorCode = AccountLockedCode, membershipPolicy = MembershipPolicyNone, passwordRemoved = false, sessionsRevoked = (int?)null },
                "Failure", ct);
            throw new AuthException(AccountLockedCode,
                "Account is temporarily locked after too many failed attempts. Try again later.");
        }

        var effectiveStatus = await GetEffectiveStatusAsync(userId, user.Status, ct);
        if (effectiveStatus is AccountStatus.Suspended or AccountStatus.Deactivated)
        {
            await SafeGoogleAuditAsync(userId, GoogleLoginFailedAction,
                new { existingUser = true, linkedByGoogleSubject = linkedByLogin, linkedByEmail,
                    errorCode = AccountUnavailableCode, membershipPolicy = MembershipPolicyNone, passwordRemoved = false, sessionsRevoked = (int?)null },
                "Failure", ct);
            throw new AuthException(AccountUnavailableCode, "This account cannot sign in. Contact support.");
        }

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.ChangeTracker.Clear();

            var tracked = await users.FindByIdAsync(userId.ToString());
            if (tracked is null)
                throw new AuthException(AccountUnavailableCode, "This account cannot sign in. Contact support.");

            // Re-check effective status inside the transaction (fail closed on concurrent changes).
            var insideStatus = await GetEffectiveStatusAsync(userId, tracked.Status, ct);
            if (insideStatus is AccountStatus.Suspended or AccountStatus.Deactivated)
                throw new AuthException(AccountUnavailableCode, "This account cannot sign in. Contact support.");

            // --- Capture pre-link account state BEFORE modifying anything. ---
            var hadPassword = await users.HasPasswordAsync(tracked);
            var activeSessions = await db.RefreshTokens
                .CountAsync(r => r.UserId == userId && r.RevokedAt == null && r.ExpiresAt > now, ct);
            var memberships = await db.OrganizationMemberships
                .Where(m => m.UserId == userId)
                .Select(m => m.Id)
                .ToListAsync(ct);
            var logins = await users.GetLoginsAsync(tracked);
            var existingExternalLogins = logins.Count;
            var hadGoogleLogin = linkedByLogin || logins.Any(l => l.LoginProvider == GoogleProvider);
            var domainCompanyId = await db.DomainUsers
                .Where(u => u.Id == userId).Select(u => u.CompanyId).SingleOrDefaultAsync(ct);

            var wasEmailConfirmed = tracked.EmailConfirmed;
            // F-07: ONE canonical pre-link expression for pending-verification + unverified,
            // shared by branching AND audit metadata (no divergent expressions).
            var wasPendingVerification = tracked.RequiresEmailVerification
                || tracked.Status == AccountStatus.PendingVerification
                || insideStatus == AccountStatus.PendingVerification;
            var wasUnverified = !wasEmailConfirmed || wasPendingVerification;

            var pre = new GooglePreLinkState(
                wasEmailConfirmed, wasPendingVerification,
                wasUnverified, hadPassword, activeSessions, memberships.Count, existingExternalLogins, hadGoogleLogin);

            // --- GOOGLE_ACCOUNT_MISMATCH: a different Google subject on an already Google-linked account. ---
            if (!linkedByLogin
                && logins.Any(l => l.LoginProvider == GoogleProvider
                        && !string.Equals(l.ProviderKey, subject, StringComparison.Ordinal)))
            {
                await tx.RollbackAsync(ct); db.ChangeTracker.Clear();
                await SafeGoogleAuditAsync(userId, GoogleLoginFailedAction,
                    new { existingUser = true, linkedByGoogleSubject = false, linkedByEmail = true,
                        wasUnverified = pre.WasUnverified, wasEmailConfirmed = pre.WasEmailConfirmed, wasPendingVerification = pre.WasPendingVerification,
                        hadPassword = pre.HadPassword, activeRefreshSessions = pre.ActiveRefreshSessions,
                        organizationMemberships = pre.OrganizationMemberships, existingExternalLogins = pre.ExistingExternalLogins,
                        errorCode = GoogleAccountMismatchCode, membershipPolicy = MembershipPolicyNone, passwordRemoved = false, sessionsRevoked = 0 },
                    "Failure", ct);
                throw new AuthException(GoogleAccountMismatchCode,
                    "This email is already linked to a different Google account.");
            }

            var passwordRemoved = false;
            var sessionsRevoked = 0;
            var membershipPolicy = MembershipPolicyNone;

            if (!wasUnverified)
            {
                // ---- Existing ACTIVE + VERIFIED account: safe linking. ----
                // preserve existing password, preserve authorized memberships, do not change roles/tenant/PlatformAdmin.
                membershipPolicy = memberships.Count > 0 ? MembershipPolicyPreservedActive : MembershipPolicyNone;
            }
            else
            {
                // ---- Pending / unverified account found by email: FAIL-CLOSED linking policy. ----
                // Current-main evidence: unverified registration can create a pre-existing organization
                // membership (Owner) + owned company + attacker-controlled password for an unverified
                // account. We cannot prove any pre-existing pending membership is safe, so when one
                // exists (or a company link exists) we FAIL CLOSED — no activation, no linking, no
                // password change. Owner recovery decision required (see backend/docs/GOOGLE_SIGN_IN.md).
                if (memberships.Count > 0 || domainCompanyId is not null)
                {
                    membershipPolicy = MembershipPolicyFailedClosed;
                    await tx.RollbackAsync(ct); db.ChangeTracker.Clear();
                    await SafeGoogleAuditAsync(userId, GoogleLoginFailedAction,
                        new { existingUser = true, linkedByGoogleSubject = linkedByLogin, linkedByEmail = linkedByEmail,
                            wasUnverified = pre.WasUnverified, wasEmailConfirmed = pre.WasEmailConfirmed, wasPendingVerification = pre.WasPendingVerification,
                            hadPassword = pre.HadPassword, activeRefreshSessions = pre.ActiveRefreshSessions,
                            organizationMemberships = pre.OrganizationMemberships, existingExternalLogins = pre.ExistingExternalLogins,
                            errorCode = PendingAccountRecoveryCode, membershipPolicy, passwordRemoved = false, sessionsRevoked = 0 },
                        "Failure", ct);
                    throw new AuthException(PendingAccountRecoveryCode,
                        "This account requires recovery before Google sign-in can be linked. Complete email verification or contact support.");
                }

                // No pre-existing organization membership or company link. Apply SAFE TRANSITION:
                // revoke EVERY old refresh session FIRST, remove any pre-existing password, invalidate
                // pending verification + OTP + reset tokens, then activate verified, then link Google,
                // then issue a NEW Google session. Old sessions cannot survive.
                // F-07 metric semantics: sessionsRevoked == number of UNREVOKED AND UNEXPIRED sessions
                // actually revoked during this transition (== activeRefreshSessions); expired rows are
                // revoked for hygiene but not counted.
                sessionsRevoked = await db.RefreshTokens
                    .Where(r => r.UserId == userId && r.RevokedAt == null && r.ExpiresAt > now)
                    .CountAsync(ct);
                await db.RefreshTokens
                    .Where(r => r.UserId == userId && r.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.RevokedAt, now).SetProperty(r => r.UpdatedAt, now), ct);

                if (hadPassword)
                {
                    var removed = await users.RemovePasswordAsync(tracked);
                    if (!removed.Succeeded)
                        throw new AuthException(GoogleLoginFailedCode, GoogleLoginInternalMessage); // F-08: internal, not 401
                    passwordRemoved = true;
                }

                await db.EmailVerificationTokens
                    .Where(t => t.UserId == userId && t.ConsumedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.ConsumedAt, now).SetProperty(t => t.UpdatedAt, now), ct);
                await db.EmailOtpChallenges
                    .Where(c => c.UserId == userId && c.ConsumedAt == null && c.InvalidatedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.InvalidatedAt, now).SetProperty(c => c.UpdatedAt, now), ct);
                await db.PasswordResetTokens
                    .Where(t => t.UserId == userId && t.ConsumedAt == null && t.InvalidatedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(t => t.InvalidatedAt, now).SetProperty(t => t.UpdatedAt, now), ct);

                tracked.EmailConfirmed = true;
                tracked.RequiresEmailVerification = false;
                tracked.Status = AccountStatus.Active;
                tracked.EmailVerifiedAt ??= now;
                var activate = await users.UpdateAsync(tracked);
                if (!activate.Succeeded)
                    throw new AuthException(GoogleLoginFailedCode, GoogleLoginInternalMessage); // F-08: internal, not 401

                await db.DomainUsers.Where(u => u.Id == userId)
                    .ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, AccountStatus.Active)
                        .SetProperty(u => u.EmailVerifiedAt, u => u.EmailVerifiedAt ?? now), ct);

                membershipPolicy = MembershipPolicyRevokedUntrusted;
            }

            // --- Link Google by sub (idempotent). Never trust a Google-provided sub mismatch. ---
            if (!hadGoogleLogin)
            {
                var linkResult = await users.AddLoginAsync(tracked, new UserLoginInfo(GoogleProvider, subject, GoogleProvider));
                if (!linkResult.Succeeded)
                {
                    var after = await users.GetLoginsAsync(tracked);
                    var ownSub = after.Any(l => l.LoginProvider == GoogleProvider && string.Equals(l.ProviderKey, subject, StringComparison.Ordinal));
                    var otherSub = after.Any(l => l.LoginProvider == GoogleProvider && !string.Equals(l.ProviderKey, subject, StringComparison.Ordinal));
                    if (otherSub)
                        throw new AuthException(GoogleAccountMismatchCode, "This email is already linked to a different Google account.");
                    if (!ownSub)
                        throw new AuthException(GoogleLoginFailedCode, GoogleLoginInternalMessage); // F-08: internal, no Identity detail leak
                }
            }

            // --- Last-login on both mirrors. ---
            await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.LastLoginAt, now), ct);
            await db.DomainUsers.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.LastLoginAt, now), ct);

            // --- Issue a NORMAL NEW Urbanova session AFTER any revocation above. ---
            var response = await IssueTokensAsync(tracked, ct);
            await tx.CommitAsync(ct);

            // --- Audit (no secrets, no sub, no raw claims; traceId added by RecordAuthAuditAsync). ---
            await SafeGoogleAuditAsync(userId, GoogleLoginSucceededAction,
                new { newUser = false, existingUser = true, linkedByGoogleSubject = linkedByLogin, linkedByEmail = linkedByEmail,
                    wasUnverified = pre.WasUnverified, wasEmailConfirmed = pre.WasEmailConfirmed, wasPendingVerification = pre.WasPendingVerification,
                    hadPassword = pre.HadPassword, activeRefreshSessions = pre.ActiveRefreshSessions,
                    organizationMemberships = pre.OrganizationMemberships, existingExternalLogins = pre.ExistingExternalLogins,
                    passwordRemoved, sessionsRevoked, membershipPolicy, errorCode = (string?)null },
                "Success", ct);

            return response;
        });
    }

    private async Task<AuthResponse> CreateGoogleUserAsync(
        string subject, string email, string? fullName, DateTimeOffset now, CancellationToken ct)
    {
        var displayName = ResolveGoogleDisplayName(email, fullName);
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            db.ChangeTracker.Clear();

            // Newly created Google user: no password; active verified email; Google linked by sub;
            // NO company; NO organization membership; NO role; NOT PlatformAdmin; ordinary authorization only.
            var newUser = new UrbanovaIdentityUser
            {
                UserName = email,
                Email = email,
                NormalizedEmail = users.NormalizeEmail(email),
                NormalizedUserName = users.NormalizeName(email),
                EmailConfirmed = true,
                RequiresEmailVerification = false,
                EmailVerifiedAt = now,
                DisplayName = displayName,
                Status = AccountStatus.Active,
                IsPlatformAdmin = false,
                LastLoginAt = now,
                PasswordHash = null,
            };

            IdentityResult createResult;
            try
            {
                createResult = await users.CreateAsync(newUser);   // no password
            }
            catch (DbUpdateException)
            {
                // Lost a concurrent create race on the same email; roll back and reuse the existing account.
                db.ChangeTracker.Clear();
                await tx.RollbackAsync(ct);
                var racedUser = await users.FindByLoginAsync(GoogleProvider, subject);
                var racedByLogin = racedUser is not null;
                racedUser ??= await users.FindByEmailAsync(email);
                if (racedUser is not null)
                    return await SignInExistingGoogleUserAsync(racedUser, subject, email, fullName, racedByLogin, now, ct);
                throw new AuthException(GoogleLoginFailedCode, GoogleLoginInternalMessage); // F-08: internal, not 401
            }

            if (!createResult.Succeeded)
            {
                // Concurrent duplicate email/username: reuse existing account rather than duplicate.
                if (createResult.Errors.Any(e => e.Code.Contains("Duplicate", StringComparison.OrdinalIgnoreCase)))
                {
                    await tx.RollbackAsync(ct);
                    db.ChangeTracker.Clear();
                    var racedUser = await users.FindByLoginAsync(GoogleProvider, subject);
                    var racedByLogin = racedUser is not null;
                    racedUser ??= await users.FindByEmailAsync(email);
                    if (racedUser is not null)
                        return await SignInExistingGoogleUserAsync(racedUser, subject, email, fullName, racedByLogin, now, ct);
                }
                throw new AuthException(GoogleLoginFailedCode, GoogleLoginInternalMessage); // F-08: internal, no Identity detail leak
            }

            var addLoginResult = await users.AddLoginAsync(newUser, new UserLoginInfo(GoogleProvider, subject, GoogleProvider));
            if (!addLoginResult.Succeeded)
                throw new AuthException(GoogleLoginFailedCode, GoogleLoginInternalMessage); // F-08: internal, no Identity detail leak

            // Domain mirror: NO company, NO organization membership, NO role, NOT platform-admin.
            db.DomainUsers.Add(new User
            {
                Id = newUser.Id,
                Email = newUser.Email!,
                DisplayName = newUser.DisplayName,
                CreatedBy = newUser.Id,
                CompanyId = null,
                Status = AccountStatus.Active,
                EmailVerifiedAt = now,
                LastLoginAt = now,
            });
            await db.SaveChangesAsync(ct);

            var response = await IssueTokensAsync(newUser, ct);
            await tx.CommitAsync(ct);

            await SafeGoogleAuditAsync(newUser.Id, GoogleLoginSucceededAction,
                new { newUser = true, existingUser = false, linkedByGoogleSubject = true, linkedByEmail = false,
                    wasUnverified = false, wasEmailConfirmed = true, wasPendingVerification = false, hadPassword = false,
                    activeRefreshSessions = 0, organizationMemberships = 0, existingExternalLogins = 0,
                    passwordRemoved = false, sessionsRevoked = 0, membershipPolicy = MembershipPolicyNone, errorCode = (string?)null },
                "Success", ct);

            return response;
        });
    }

    private static string ResolveGoogleDisplayName(string email, string? fullName)
    {
        var candidate = !string.IsNullOrWhiteSpace(fullName)
            ? fullName.Trim()
            : email.Split('@')[0].Trim();
        if (string.IsNullOrEmpty(candidate))
            return "Urbanova User";
        return candidate.Length <= 200 ? candidate : candidate[..200];
    }

    /// <summary>Best-effort audit: never masks the underlying auth result; never records secrets.</summary>
    private async Task SafeGoogleAuditAsync(Guid? actorId, string action, object? metadata, string outcome, CancellationToken ct)
    {
        try
        {
            await RecordAuthAuditAsync(actorId, action, metadata, outcome: outcome, ct: ct);
        }
        catch
        {
            // audit storage failure must not change the authentication outcome
        }
    }

    /// <summary>
    /// Appends an auth security event without ever recording credentials, access tokens,
    /// refresh tokens or reset secrets. Trace id / IP come from the current HTTP request when
    /// one exists (service-level calls simply omit them).
    /// </summary>
    private Task RecordAuthAuditAsync(
        Guid? actorId,
        string action,
        object? metadata,
        string outcome = "Success",
        CancellationToken ct = default)
    {
        var context = httpContext.HttpContext;
        return audit.RecordAsync(
            actorId,
            companyId: null,
            targetResourceId: actorId,
            action,
            targetType: "User",
            metadata,
            traceId: context?.TraceIdentifier,
            ipAddress: context?.Connection.RemoteIpAddress?.ToString(),
            ct: ct,
            outcome: outcome);
    }
}
