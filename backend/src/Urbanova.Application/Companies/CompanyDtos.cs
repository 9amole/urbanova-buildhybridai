namespace Urbanova.Application.Companies;

/// <summary>Company DTOs. Controllers map these — EF entities never leave the service layer.</summary>
/// <summary>
/// Company create payload. Profile fields (companyType…website) are optional here —
/// they are required only in the multi-step registration flow (see
/// <see cref="Auth.CompanyRegistrationRequest"/>); when provided they are validated
/// against the fixed allowed values.
/// </summary>
public sealed record CreateCompanyRequest(
    string Name,
    string? Description,
    string? CompanyType = null,
    string? CompanySize = null,
    string? Industry = null,
    string? Country = null,
    string? City = null,
    string? Address = null,
    string? Website = null);

public sealed record UpdateCompanyRequest(
    string Name,
    string? Description,
    string? CompanyType = null,
    string? CompanySize = null,
    string? Industry = null,
    string? Country = null,
    string? City = null,
    string? Address = null,
    string? Website = null);

public sealed record CompanySummary(
    Guid Id,
    string Name);

public sealed record CompanyResponse(
    Guid Id,
    string Name,
    string? Description,
    int MemberCount,
    string? CompanyType,
    string? CompanySize,
    string? Industry,
    string? Country,
    string? City,
    string? Address,
    string? Website,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record DirectoryUserResponse(
    Guid UserId,
    string Email,
    string? DisplayName,
    CompanySummary? Company);
