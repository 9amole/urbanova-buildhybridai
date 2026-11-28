using Microsoft.EntityFrameworkCore;
using Urbanova.Application.Companies;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Companies;

/// <summary>User directory (Phase 13): any authenticated caller may list users with their company.</summary>
public sealed class UserService(AppDbContext db) : IUserService
{
    public async Task<IReadOnlyList<DirectoryUserResponse>> ListAsync(CancellationToken ct = default)
    {
        var rows = await db.DomainUsers
            .Include(u => u.Company)
            .OrderBy(u => u.Email)
            .ToListAsync(ct);
        return [.. rows.Select(ToResponse)];
    }

    public async Task<DirectoryUserResponse> GetAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await db.DomainUsers
            .Include(u => u.Company)
            .SingleOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw CompanyException.UserNotFound(userId);
        return ToResponse(user);
    }

    private static DirectoryUserResponse ToResponse(Domain.Entities.User u) => new(
        u.Id, u.Email, u.DisplayName,
        u.Company is null ? null : new CompanySummary(u.Company.Id, u.Company.Name));
}
