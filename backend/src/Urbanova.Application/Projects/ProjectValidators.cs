using System.Text.Json;
using FluentValidation;

namespace Urbanova.Application.Projects;

/// <summary>API-level project validation (Application layer of the multi-level chain).</summary>
public sealed class CreateProjectRequestValidator : AbstractValidator<CreateProjectRequest>
{
    public CreateProjectRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(2000).When(x => x.Description is not null);
        RuleFor(x => x.ProjectType).MaximumLength(100).When(x => x.ProjectType is not null);
        RuleFor(x => x.AnalysisObjective).MaximumLength(500).When(x => x.AnalysisObjective is not null);
        RuleFor(x => x.Site).SetValidator(new SiteInputValidator()!).When(x => x.Site is not null);
    }
}

public sealed class UpdateProjectRequestValidator : AbstractValidator<UpdateProjectRequest>
{
    public UpdateProjectRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(2000).When(x => x.Description is not null);
        RuleFor(x => x.ProjectType).MaximumLength(100).When(x => x.ProjectType is not null);
        RuleFor(x => x.AnalysisObjective).MaximumLength(500).When(x => x.AnalysisObjective is not null);
        RuleFor(x => x.Status)
            .Must(s => Enum.TryParse<Domain.ProjectStatus>(s, ignoreCase: true, out _))
            .When(x => x.Status is not null)
            .WithMessage("Status must be one of: Draft, Active, Archived (any casing).");
        RuleFor(x => x.RowVersion).NotEmpty().WithMessage("RowVersion is required for concurrency control.");
        RuleFor(x => x.Site).SetValidator(new SiteInputValidator()!).When(x => x.Site is not null);
    }
}

public sealed class SiteInputValidator : AbstractValidator<SiteInput>
{
    public SiteInputValidator()
    {
        RuleFor(x => x.Address).MaximumLength(500).When(x => x.Address is not null);
        RuleFor(x => x.City).MaximumLength(100).When(x => x.City is not null);
        RuleFor(x => x.Country).MaximumLength(100).When(x => x.Country is not null);
        RuleFor(x => x.Crs).MaximumLength(50).When(x => x.Crs is not null);
        RuleFor(x => x.AreaM2).GreaterThan(0).When(x => x.AreaM2.HasValue);

        RuleFor(x => x.Latitude)
            .InclusiveBetween(-90, 90)
            .When(x => x.Latitude.HasValue)
            .WithMessage("Latitude must be between -90 and 90 degrees.");

        RuleFor(x => x.Longitude)
            .InclusiveBetween(-180, 180)
            .When(x => x.Longitude.HasValue)
            .WithMessage("Longitude must be between -180 and 180 degrees.");

        RuleFor(x => x.Longitude)
            .NotNull()
            .When(x => x.Latitude.HasValue)
            .WithMessage("Longitude is required when Latitude is provided.");

        RuleFor(x => x.Latitude)
            .NotNull()
            .When(x => x.Longitude.HasValue)
            .WithMessage("Latitude is required when Longitude is provided.");

        RuleFor(x => x.BoundaryGeoJson)
            .Must(BeValidBoundaryGeoJson)
            .When(x => !string.IsNullOrWhiteSpace(x.BoundaryGeoJson))
            .WithMessage("BoundaryGeoJson must be valid GeoJSON geometry or feature (Polygon, MultiPolygon, Feature, or FeatureCollection).");
    }

    private static bool BeValidBoundaryGeoJson(string? geoJson)
    {
        if (string.IsNullOrWhiteSpace(geoJson))
            return true;

        try
        {
            using var doc = JsonDocument.Parse(geoJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            if (!root.TryGetProperty("type", out var typeProp) || typeProp.ValueKind != JsonValueKind.String)
                return false;

            var type = typeProp.GetString();
            return type is "Feature" or "FeatureCollection" or "Polygon" or "MultiPolygon" or "Point" or "LineString";
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
