using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Urbanova.Domain.Entities;

namespace Urbanova.Infrastructure.Persistence.Configurations;

/// <summary>
/// PasswordResetTokens: hash-only, single-use recovery tokens. The filtered unique index on
/// UserId (ConsumedAt IS NULL AND InvalidatedAt IS NULL) is not time-based: issuance always
/// invalidates the previous open row in the same transaction, so at most one open token can
/// exist even when an older row has expired but was never explicitly closed.
/// </summary>
public sealed class PasswordResetTokenConfiguration : IEntityTypeConfiguration<PasswordResetToken>
{
    public void Configure(EntityTypeBuilder<PasswordResetToken> b)
    {
        b.ToTable("PasswordResetTokens");
        b.HasKey(x => x.Id);

        // SHA-256 hex is always 64 characters; fixed-length nchar matches the existing
        // RefreshTokens / EmailVerificationTokens storage convention.
        b.Property(x => x.TokenHash).IsRequired().HasMaxLength(64).IsFixedLength();

        // Hash lookup (redemption) and per-user scan (cooldown / rolling-hour issuance budget).
        // The composite index also serves UserId-prefix lookups.
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => new { x.UserId, x.CreatedAt });

        // Exactly one open reset token per account.
        b.HasIndex(x => x.UserId)
            .IsUnique()
            .HasFilter("[ConsumedAt] IS NULL AND [InvalidatedAt] IS NULL")
            .HasDatabaseName("UX_PasswordResetTokens_UserId_Active");
    }
}
