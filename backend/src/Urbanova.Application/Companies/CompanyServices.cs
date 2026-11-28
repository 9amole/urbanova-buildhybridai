namespace Urbanova.Application.Companies;

/// <summary>Company directory use cases. Companies are global (no owner); membership is optional.</summary>
public interface ICompanyService
{
    Task<CompanyResponse> CreateAsync(CreateCompanyRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<CompanyResponse>> ListAsync(CancellationToken ct = default);
    Task<CompanyResponse> GetAsync(Guid id, CancellationToken ct = default);
    Task<CompanyResponse> UpdateAsync(Guid id, UpdateCompanyRequest request, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}

/// <summary>User directory use cases. Any authenticated user may list (emails visible).</summary>
public interface IUserService
{
    Task<IReadOnlyList<DirectoryUserResponse>> ListAsync(CancellationToken ct = default);
    Task<DirectoryUserResponse> GetAsync(Guid userId, CancellationToken ct = default);
}
