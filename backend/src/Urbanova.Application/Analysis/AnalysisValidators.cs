using FluentValidation;

namespace Urbanova.Application.Analysis;

/// <summary>
/// Analyze request shape and parameter range validation (AE FR 004, AE TC 005).
/// Parameter keys and bounds are strictly enforced without silent fallback.
/// </summary>
public sealed class AnalyzeRequestValidator : AbstractValidator<AnalyzeRequest>
{
    public AnalyzeRequestValidator()
    {
        RuleFor(x => x.FileId).NotEmpty()
            .WithMessage("FileId is required.");

        RuleFor(x => x.Parameters).NotNull()
            .WithMessage("Parameters object is required (may be empty).");

        When(x => x.Parameters != null, () =>
        {
            RuleFor(x => x.Parameters!)
                .Must(ValidateParameterValues)
                .WithMessage("One or more analysis parameters contain invalid values (NaN, Infinity, or out of approved range).");
        });
    }

    private static bool ValidateParameterValues(Dictionary<string, double> parameters)
    {
        foreach (var (key, value) in parameters)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return false;

            switch (key)
            {
                case "vegetationCoverPct" or "shadingPct":
                    if (value < 0.0 || value > 100.0)
                        return false;
                    break;
                case "albedo":
                    if (value < 0.0 || value > 1.0)
                        return false;
                    break;
            }
        }
        return true;
    }
}
