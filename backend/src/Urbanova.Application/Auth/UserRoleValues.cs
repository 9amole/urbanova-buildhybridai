namespace Urbanova.Application.Auth;

/// <summary>
/// Fixed profile-role values collected by step 1 of multi-step registration
/// (PRD multi-step registration). These are job titles, NOT ASP.NET Identity
/// roles — no role rows are created and authorization stays owner-only.
/// <see cref="Offered"/> is the Product list shown to new clients (OpenAPI/docs);
/// <see cref="LegacyAccepted"/> values stay accepted for backward compatibility
/// only — never offered and never remapped (stored values keep their form).
/// Matching is case-insensitive; storage keeps the canonical display form.
/// </summary>
public static class UserRoleValues
{
    public const int MaxLength = 50;

    /// <summary>Offered Product values (OpenAPI/docs/UI) in display order.</summary>
    public static readonly IReadOnlyList<string> Offered =
    [
        "Architect",
        "Site Engineer",
        "Project Manager",
        "Sustainability Specialist",
        "Consultant",
        "Developer",
        "Other",
    ];

    /// <summary>
    /// Previously offered values kept accepted for backward compatibility. They are
    /// deliberately absent from <see cref="Offered"/>: new clients never see them,
    /// and existing rows are not rewritten or remapped.
    /// </summary>
    public static readonly IReadOnlyList<string> LegacyAccepted = ["Engineer"];

    /// <summary>Every accepted value: offered first, then legacy.</summary>
    public static readonly IReadOnlyList<string> All = [.. Offered, .. LegacyAccepted];

    public static bool IsValid(string? value) => Canonical(value) is not null;

    /// <summary>Canonical display form for a case-insensitive match, or null when unknown.</summary>
    public static string? Canonical(string? value) =>
        value is null
            ? null
            : All.FirstOrDefault(v => v.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
}
