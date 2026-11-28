namespace Urbanova.Application.Companies;

/// <summary>
/// Fixed allowed values for the company profile captured by step 2 of multi-step
/// registration. Required only in the registration flow; the generic company CRUD
/// accepts them optionally so existing contracts keep working.
/// <see cref="CompanyTypes"/> and <see cref="Industries"/> are the offered Product
/// lists shown to new clients (OpenAPI/docs); the <c>*LegacyAccepted</c> lists stay
/// accepted for backward compatibility only — never offered and never remapped
/// (stored rows keep their value). Matching is case-insensitive; storage keeps the
/// canonical display form.
/// </summary>
public static class CompanyAttributeValues
{
    public const int CompanyTypeMaxLength = 50;
    public const int CompanySizeMaxLength = 20;
    public const int IndustryMaxLength = 100;
    public const int CountryMaxLength = 100;
    public const int CityMaxLength = 100;
    public const int AddressMaxLength = 500;
    public const int WebsiteMaxLength = 500;

    /// <summary>Offered company-type values (OpenAPI/docs/UI) in display order.</summary>
    public static readonly IReadOnlyList<string> CompanyTypes =
    [
        "Consulting Office",
        "Engineering Firm",
        "Architecture Firm",
        "Real Estate Developer",
        "Urban Planning Firm",
        "Sustainability Consulting",
        "Other",
    ];

    /// <summary>Previously offered company types kept accepted for backward compatibility.</summary>
    public static readonly IReadOnlyList<string> CompanyTypesLegacyAccepted = [];

    public static readonly IReadOnlyList<string> CompanySizes =
    [
        "1-10",
        "11-50",
        "51-200",
        "200+",
    ];

    /// <summary>Offered industry values (OpenAPI/docs/UI) in display order.</summary>
    public static readonly IReadOnlyList<string> Industries =
    [
        "Construction",
        "Real Estate",
        "Urban Planning",
        "Environmental Services",
        "Architecture",
        "Other",
    ];

    /// <summary>Previously offered industries kept accepted for backward compatibility.</summary>
    public static readonly IReadOnlyList<string> IndustriesLegacyAccepted = ["Architecture & Engineering"];

    private static readonly IReadOnlyList<string> AcceptedCompanyTypes = [.. CompanyTypes, .. CompanyTypesLegacyAccepted];
    private static readonly IReadOnlyList<string> AcceptedIndustries = [.. Industries, .. IndustriesLegacyAccepted];

    public static string? CanonicalCompanyType(string? value) => Canonical(AcceptedCompanyTypes, value);

    public static string? CanonicalCompanySize(string? value) => Canonical(CompanySizes, value);

    public static string? CanonicalIndustry(string? value) => Canonical(AcceptedIndustries, value);

    /// <summary>Absolute http(s) URL with a host; null is not a valid website.</summary>
    public static bool IsValidWebsite(string? url) =>
        url is not null
        && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && !string.IsNullOrWhiteSpace(uri.Host);

    private static string? Canonical(IReadOnlyList<string> allowed, string? value) =>
        value is null
            ? null
            : allowed.FirstOrDefault(v => v.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
}
