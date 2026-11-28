using FluentValidation;

namespace Urbanova.Application.Companies;

/// <summary>
/// API-level company validation (Application layer of the multi-level chain).
/// Profile fields are optional on the generic CRUD — required only in multi-step
/// registration — but when provided they must match the fixed allowed values
/// (<see cref="CompanyAttributeValues"/>) or be valid absolute http(s) URLs.
/// </summary>
public sealed class CreateCompanyRequestValidator : AbstractValidator<CreateCompanyRequest>
{
    public CreateCompanyRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(2000).When(x => x.Description is not null);

        RuleFor(x => x.CompanyType).MaximumLength(CompanyAttributeValues.CompanyTypeMaxLength).When(x => x.CompanyType is not null);
        RuleFor(x => x.CompanyType)
            .Must(v => CompanyAttributeValues.CanonicalCompanyType(v) is not null)
            .WithMessage($"Company type must be one of: {string.Join(", ", CompanyAttributeValues.CompanyTypes)}.")
            .When(x => !string.IsNullOrWhiteSpace(x.CompanyType));

        RuleFor(x => x.CompanySize).MaximumLength(CompanyAttributeValues.CompanySizeMaxLength).When(x => x.CompanySize is not null);
        RuleFor(x => x.CompanySize)
            .Must(v => CompanyAttributeValues.CanonicalCompanySize(v) is not null)
            .WithMessage($"Company size must be one of: {string.Join(", ", CompanyAttributeValues.CompanySizes)}.")
            .When(x => !string.IsNullOrWhiteSpace(x.CompanySize));

        RuleFor(x => x.Industry).MaximumLength(CompanyAttributeValues.IndustryMaxLength).When(x => x.Industry is not null);
        RuleFor(x => x.Industry)
            .Must(v => CompanyAttributeValues.CanonicalIndustry(v) is not null)
            .WithMessage($"Industry must be one of: {string.Join(", ", CompanyAttributeValues.Industries)}.")
            .When(x => !string.IsNullOrWhiteSpace(x.Industry));

        RuleFor(x => x.Country).MaximumLength(CompanyAttributeValues.CountryMaxLength).When(x => x.Country is not null);
        RuleFor(x => x.City).MaximumLength(CompanyAttributeValues.CityMaxLength).When(x => x.City is not null);
        RuleFor(x => x.Address).MaximumLength(CompanyAttributeValues.AddressMaxLength).When(x => x.Address is not null);
        RuleFor(x => x.Website).MaximumLength(CompanyAttributeValues.WebsiteMaxLength).When(x => x.Website is not null);
        RuleFor(x => x.Website)
            .Must(CompanyAttributeValues.IsValidWebsite)
            .WithMessage("Website must be a valid absolute http(s) URL.")
            .When(x => !string.IsNullOrWhiteSpace(x.Website));
    }
}

public sealed class UpdateCompanyRequestValidator : AbstractValidator<UpdateCompanyRequest>
{
    public UpdateCompanyRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(2000).When(x => x.Description is not null);

        RuleFor(x => x.CompanyType).MaximumLength(CompanyAttributeValues.CompanyTypeMaxLength).When(x => x.CompanyType is not null);
        RuleFor(x => x.CompanyType)
            .Must(v => CompanyAttributeValues.CanonicalCompanyType(v) is not null)
            .WithMessage($"Company type must be one of: {string.Join(", ", CompanyAttributeValues.CompanyTypes)}.")
            .When(x => !string.IsNullOrWhiteSpace(x.CompanyType));

        RuleFor(x => x.CompanySize).MaximumLength(CompanyAttributeValues.CompanySizeMaxLength).When(x => x.CompanySize is not null);
        RuleFor(x => x.CompanySize)
            .Must(v => CompanyAttributeValues.CanonicalCompanySize(v) is not null)
            .WithMessage($"Company size must be one of: {string.Join(", ", CompanyAttributeValues.CompanySizes)}.")
            .When(x => !string.IsNullOrWhiteSpace(x.CompanySize));

        RuleFor(x => x.Industry).MaximumLength(CompanyAttributeValues.IndustryMaxLength).When(x => x.Industry is not null);
        RuleFor(x => x.Industry)
            .Must(v => CompanyAttributeValues.CanonicalIndustry(v) is not null)
            .WithMessage($"Industry must be one of: {string.Join(", ", CompanyAttributeValues.Industries)}.")
            .When(x => !string.IsNullOrWhiteSpace(x.Industry));

        RuleFor(x => x.Country).MaximumLength(CompanyAttributeValues.CountryMaxLength).When(x => x.Country is not null);
        RuleFor(x => x.City).MaximumLength(CompanyAttributeValues.CityMaxLength).When(x => x.City is not null);
        RuleFor(x => x.Address).MaximumLength(CompanyAttributeValues.AddressMaxLength).When(x => x.Address is not null);
        RuleFor(x => x.Website).MaximumLength(CompanyAttributeValues.WebsiteMaxLength).When(x => x.Website is not null);
        RuleFor(x => x.Website)
            .Must(CompanyAttributeValues.IsValidWebsite)
            .WithMessage("Website must be a valid absolute http(s) URL.")
            .When(x => !string.IsNullOrWhiteSpace(x.Website));
    }
}
