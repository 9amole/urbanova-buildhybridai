using FluentAssertions;
using Urbanova.Application.Auth;
using Urbanova.Application.Companies;

namespace Urbanova.UnitTests;

/// <summary>
/// PR #1 (registration profile alignment): the offered Product catalogs are exact and
/// stable, legacy values stay accepted for backward compatibility only (never offered,
/// never remapped), and the optional LinkedIn URL canonicalization is deterministic.
/// </summary>
public sealed class RegistrationProfileValuesTests
{
    // --- Roles ---

    [Fact]
    public void OfferedRoles_ShouldBeExactlyTheProductList() =>
        UserRoleValues.Offered.Should().Equal(
            "Architect", "Site Engineer", "Project Manager", "Sustainability Specialist",
            "Consultant", "Developer", "Other");

    [Fact]
    public void OfferedRoles_ShouldNotAdvertiseLegacyEngineer() =>
        UserRoleValues.Offered.Should().NotContain("Engineer");

    [Fact]
    public void LegacyRoleEngineer_ShouldStayAcceptedUnchanged() =>
        UserRoleValues.Canonical("Engineer").Should().Be("Engineer");

    [Theory]
    [InlineData("architect", "Architect")]
    [InlineData("site engineer", "Site Engineer")]
    [InlineData("  PROJECT MANAGER  ", "Project Manager")]
    [InlineData("sustainability specialist", "Sustainability Specialist")]
    [InlineData("consultant", "Consultant")]
    [InlineData("developer", "Developer")]
    [InlineData("other", "Other")]
    [InlineData("engineer", "Engineer")]
    public void Roles_ShouldCanonicalizeCaseInsensitivelyAndTrim(string input, string expected) =>
        UserRoleValues.Canonical(input).Should().Be(expected);

    [Theory]
    [InlineData("Astronaut")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void UnknownRoles_ShouldNotCanonicalize(string? input) =>
        UserRoleValues.Canonical(input).Should().BeNull();

    // --- Company types ---

    [Fact]
    public void OfferedCompanyTypes_ShouldBeExactlyTheProductList() =>
        CompanyAttributeValues.CompanyTypes.Should().Equal(
            "Consulting Office", "Engineering Firm", "Architecture Firm", "Real Estate Developer",
            "Urban Planning Firm", "Sustainability Consulting", "Other");

    [Theory]
    [InlineData("engineering firm", "Engineering Firm")]
    [InlineData("  CONSULTING OFFICE ", "Consulting Office")]
    [InlineData("other", "Other")]
    public void CompanyTypes_ShouldCanonicalizeCaseInsensitivelyAndTrim(string input, string expected) =>
        CompanyAttributeValues.CanonicalCompanyType(input).Should().Be(expected);

    [Theory]
    [InlineData("Bakery")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void UnknownCompanyTypes_ShouldNotCanonicalize(string? input) =>
        CompanyAttributeValues.CanonicalCompanyType(input).Should().BeNull();

    // --- Company sizes (unchanged) ---

    [Fact]
    public void CompanySizes_ShouldStayExactlyTheExistingList() =>
        CompanyAttributeValues.CompanySizes.Should().Equal("1-10", "11-50", "51-200", "200+");

    [Theory]
    [InlineData("1-10")]
    [InlineData("11-50")]
    [InlineData("51-200")]
    [InlineData("200+")]
    public void CompanySizes_ShouldAllStayAccepted(string size) =>
        CompanyAttributeValues.CanonicalCompanySize(size).Should().Be(size);

    [Theory]
    [InlineData("500+")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void UnknownCompanySizes_ShouldNotCanonicalize(string? input) =>
        CompanyAttributeValues.CanonicalCompanySize(input).Should().BeNull();

    // --- Industries ---

    [Fact]
    public void OfferedIndustries_ShouldBeExactlyTheProductList() =>
        CompanyAttributeValues.Industries.Should().Equal(
            "Construction", "Real Estate", "Urban Planning", "Environmental Services",
            "Architecture", "Other");

    [Fact]
    public void OfferedIndustries_ShouldNotAdvertiseLegacyValue() =>
        CompanyAttributeValues.Industries.Should().NotContain("Architecture & Engineering");

    [Fact]
    public void LegacyIndustry_ShouldStayAcceptedUnchanged() =>
        CompanyAttributeValues.CanonicalIndustry("Architecture & Engineering")
            .Should().Be("Architecture & Engineering");

    [Theory]
    [InlineData("construction", "Construction")]
    [InlineData("  real estate ", "Real Estate")]
    [InlineData("urban planning", "Urban Planning")]
    [InlineData("environmental services", "Environmental Services")]
    [InlineData("architecture", "Architecture")]
    [InlineData("architecture & engineering", "Architecture & Engineering")]
    [InlineData("other", "Other")]
    public void Industries_ShouldCanonicalizeCaseInsensitivelyAndTrim(string input, string expected) =>
        CompanyAttributeValues.CanonicalIndustry(input).Should().Be(expected);

    [Theory]
    [InlineData("Space")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void UnknownIndustries_ShouldNotCanonicalize(string? input) =>
        CompanyAttributeValues.CanonicalIndustry(input).Should().BeNull();

    // --- LinkedIn profile URL ---

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void LinkedIn_BlankValues_ShouldNormalizeToNull(string? input) =>
        LinkedInProfileUrl.Normalize(input).Should().BeNull();

    [Theory]
    [InlineData("https://www.linkedin.com/in/ana-silva")]
    [InlineData("https://linkedin.com/in/ana-silva")]
    [InlineData("https://eg.linkedin.com/in/ana-silva")]
    public void LinkedIn_ValidProfileUrls_ShouldStayCanonical(string input) =>
        LinkedInProfileUrl.Normalize(input).Should().Be(input);

    [Fact]
    public void LinkedIn_UppercaseHostTrailingSlashAndSurroundingSpace_ShouldNormalize() =>
        LinkedInProfileUrl.Normalize("  https://WWW.LINKEDIN.COM/in/Ana-Silva/  ")
            .Should().Be("https://www.linkedin.com/in/Ana-Silva",
                "scheme/host are lowercased and the trailing slash removed while the slug keeps its casing");

    [Theory]
    [InlineData("http://www.linkedin.com/in/ana-silva")]               // https only
    [InlineData("https://example.com/in/ana-silva")]                   // non-LinkedIn host
    [InlineData("https://linkedin.com.evil.example/in/ana-silva")]     // lookalike host suffix
    [InlineData("https://notlinkedin.com/in/ana-silva")]               // partial-name host
    [InlineData("https://www.linkedin.com/company/urbanova")]          // company URL, not personal
    [InlineData("https://www.linkedin.com/in/")]                       // missing profile slug
    [InlineData("https://www.linkedin.com/in/ana-silva#about")]        // fragment
    [InlineData("https://www.linkedin.com/in/ana-silva#")]             // empty fragment delimiter
    [InlineData("https://www.linkedin.com/in/ana-silva?trk=profile")]  // query string
    [InlineData("https://www.linkedin.com/in/ana-silva?")]             // empty query delimiter
    [InlineData("https://user:pass@www.linkedin.com/in/ana-silva")]    // user info
    [InlineData("https://@www.linkedin.com/in/ana-silva")]             // empty user-info marker
    [InlineData("https://www.linkedin.com:8443/in/ana-silva")]         // non-default port
    [InlineData("https://www.linkedin.com/in/ana-silva/details")]      // extra path segment
    [InlineData("https://www.linkedin.com/in/ana-silva//")]            // more than one trailing slash
    [InlineData("https://www.linkedin.com/in/ana%2Fsilva")]            // encoded path separator
    [InlineData("https://www.linkedin.com/in/ana%5Csilva")]            // encoded backslash
    [InlineData("https://www.linkedin.com/in/%2e%2e")]                 // encoded dot segment
    [InlineData("ana-silva")]                                          // plain username
    public void LinkedIn_InvalidValues_ShouldNotNormalize(string input) =>
        LinkedInProfileUrl.Normalize(input).Should().BeNull();

    [Fact]
    public void LinkedIn_OverLengthValue_ShouldNotNormalize()
    {
        var overlong = "https://www.linkedin.com/in/" + new string('a', LinkedInProfileUrl.MaxLength);
        overlong.Length.Should().BeGreaterThan(LinkedInProfileUrl.MaxLength);
        LinkedInProfileUrl.Normalize(overlong).Should().BeNull();
    }
}
