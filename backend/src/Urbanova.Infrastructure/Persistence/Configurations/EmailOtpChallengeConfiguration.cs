using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Urbanova.Domain.Entities;

namespace Urbanova.Infrastructure.Persistence.Configurations;

/// <summary>
/// EmailOtpChallenges: one active challenge per user. The filtered unique index on UserId
/// (ConsumedAt IS NULL AND InvalidatedAt IS NULL) is not time-based: issuance always
/// invalidates the previous active row first, so at most one open challenge can exist even
/// when a previous row has expired but was never explicitly closed.
/// </summary>
public sealed class EmailOtpChallengeConfiguration : IEntityTypeConfiguration<EmailOtpChallenge>
{
    public void Configure(EntityTypeBuilder<EmailOtpChallenge> b)
    {
        b.ToTable("EmailOtpChallenges");
        b.HasKey(x => x.Id);

        // HMAC-SHA256 hex digest is always 64 characters; fixed-length nchar matches the
        // EmailVerificationTokens.TokenHash convention.
        b.Property(x => x.CodeHash).IsRequired().HasMaxLength(64).IsFixedLength();
        b.Property(x => x.AttemptCount).HasDefaultValue(0);

        // UserId lookup + recent-issuance (rolling hour / latest issuance) lookup.
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => new { x.UserId, x.CreatedAt });

        // Active-challenge lookup and the one-active-OTP-per-user rule.
        b.HasIndex(x => x.UserId)
            .IsUnique()
            .HasFilter("[ConsumedAt] IS NULL AND [InvalidatedAt] IS NULL")
            .HasDatabaseName("UX_EmailOtpChallenges_UserId_Active");
    }
}
