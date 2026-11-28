using Microsoft.EntityFrameworkCore;
using Urbanova.Application.Companies;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Companies;

/// <summary>
/// Company directory use cases. Companies are global (no owner); deleting one
/// unlinks members via SET NULL (configured in CoreConfigurations), never deletes users.
/// </summary>
public sealed class CompanyService(AppDbContext db) : ICompanyService
{
    public async Task<CompanyResponse> CreateAsync(CreateCompanyRequest request, CancellationToken ct = default)
    {
        var company = new Company
        {
            Name = request.Name.Trim(),
            Description = request.Description?.Trim(),
            CompanyType = Canonicalize(request.CompanyType, CompanyAttributeValues.CanonicalCompanyType),
            CompanySize = Canonicalize(request.CompanySize, CompanyAttributeValues.CanonicalCompanySize),
            Industry = Canonicalize(request.Industry, CompanyAttributeValues.CanonicalIndustry),
            Country = Normalize(request.Country),
            City = Normalize(request.City),
            Address = Normalize(request.Address),
            Website = Normalize(request.Website),
        };
        db.Companies.Add(company);
        await db.SaveChangesAsync(ct);
        return ToResponse(company, 0);
    }

    public async Task<IReadOnlyList<CompanyResponse>> ListAsync(CancellationToken ct = default)
    {
        var rows = await db.Companies
            .OrderBy(c => c.Name)
            .Select(c => new
            {
                c.Id, c.Name, c.Description,
                c.CompanyType, c.CompanySize, c.Industry, c.Country, c.City, c.Address, c.Website,
                c.CreatedAt, c.UpdatedAt, Members = c.Users.Count,
            })
            .ToListAsync(ct);
        return [.. rows.Select(r => new CompanyResponse(
            r.Id, r.Name, r.Description, r.Members,
            r.CompanyType, r.CompanySize, r.Industry, r.Country, r.City, r.Address, r.Website,
            r.CreatedAt, r.UpdatedAt))];
    }

    public async Task<CompanyResponse> GetAsync(Guid id, CancellationToken ct = default)
    {
        var company = await db.Companies
            .Include(c => c.Users)
            .SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw CompanyException.NotFound(id);
        return ToResponse(company, company.Users.Count);
    }

    public async Task<CompanyResponse> UpdateAsync(Guid id, UpdateCompanyRequest request, CancellationToken ct = default)
    {
        var company = await db.Companies
            .Include(c => c.Users)
            .SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw CompanyException.NotFound(id);
        company.Name = request.Name.Trim();
        company.Description = request.Description?.Trim();
        company.CompanyType = Canonicalize(request.CompanyType, CompanyAttributeValues.CanonicalCompanyType);
        company.CompanySize = Canonicalize(request.CompanySize, CompanyAttributeValues.CanonicalCompanySize);
        company.Industry = Canonicalize(request.Industry, CompanyAttributeValues.CanonicalIndustry);
        company.Country = Normalize(request.Country);
        company.City = Normalize(request.City);
        company.Address = Normalize(request.Address);
        company.Website = Normalize(request.Website);
        await db.SaveChangesAsync(ct);
        return ToResponse(company, company.Users.Count);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var company = await db.Companies.SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw CompanyException.NotFound(id);
        db.Companies.Remove(company);
        await db.SaveChangesAsync(ct);
    }

    private static CompanyResponse ToResponse(Company c, int members) => new(
        c.Id, c.Name, c.Description, members,
        c.CompanyType, c.CompanySize, c.Industry, c.Country, c.City, c.Address, c.Website,
        c.CreatedAt, c.UpdatedAt);

    /// <summary>Trims present values and maps whitespace-only optional input to null.</summary>
    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Canonical display form for an allowed value; invalid input is stored trimmed.</summary>
    private static string? Canonicalize(string? value, Func<string?, string?> canonical)
    {
        var normalized = Normalize(value);
        return normalized is null ? null : canonical(normalized) ?? normalized;
    }
}
