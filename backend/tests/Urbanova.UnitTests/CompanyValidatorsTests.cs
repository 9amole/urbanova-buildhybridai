using FluentAssertions;
using Urbanova.Application.Companies;

namespace Urbanova.UnitTests;

/// <summary>
/// Company directory validation: the registration profile fields stay optional on the
/// generic CRUD (contract preserved) but must match the allowed values when provided.
/// </summary>
public sealed class CompanyValidatorsTests
{
    [Fact]
    public void Create_WithoutProfile_Passes() =>
        new CreateCompanyRequestValidator().Validate(new CreateCompanyRequest("Firm", null)).IsValid.Should().BeTrue();

    [Fact]
    public void Create_WithValidProfile_Passes()
    {
        var request = new CreateCompanyRequest(
            "Firm", null,
            "Architecture Firm", "51-200", "Real Estate",
            "Qatar", "Doha", "West Bay 1", "https://firm.example.com");
        new CreateCompanyRequestValidator().Validate(request).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("Bakery", "11-50", "Urban Planning")]
    [InlineData("Consulting Office", "500+", "Urban Planning")]
    [InlineData("Consulting Office", "11-50", "Space")]
    public void Create_InvalidProfileValues_Fails(string type, string size, string industry)
    {
        var request = new CreateCompanyRequest("Firm", null, type, size, industry, "Qatar", "Doha");
        new CreateCompanyRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Create_InvalidWebsite_Fails()
    {
        var request = new CreateCompanyRequest("Firm", null, null, null, null, null, null, null, "notaurl");
        new CreateCompanyRequestValidator().Validate(request).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Update_WithValidProfile_Passes()
    {
        var request = new UpdateCompanyRequest(
            "Firm", "desc",
            "Urban Planning Firm", "1-10", "Environmental Services",
            "Kenya", "Nairobi", null, "http://firm.example.org");
        new UpdateCompanyRequestValidator().Validate(request).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Update_InvalidCompanyType_Fails() =>
        new UpdateCompanyRequestValidator()
            .Validate(new UpdateCompanyRequest("Firm", null, "Startup", null, null, null, null, null, null))
            .IsValid.Should().BeFalse();
}
