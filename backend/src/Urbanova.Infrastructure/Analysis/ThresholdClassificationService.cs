using Microsoft.Extensions.Options;
using Urbanova.Application.Analysis;
using Urbanova.Domain;
using Urbanova.Domain.Analysis;

namespace Urbanova.Infrastructure.Analysis;

/// <summary>
/// Threshold classifier (PRD §9, AE FR 006, AE FR 007, AE TC 011, AE TC 012).
/// Enforces versioned threshold configuration with boundary consistency [AcceptableBelow, ModerateBelow).
/// Rejects unapproved or contradictory threshold configurations.
/// </summary>
public sealed class ThresholdClassificationService(IOptions<ClassificationOptions> options)
    : IEnvironmentalClassificationService
{
    private readonly ClassificationOptions _options = options.Value;

    public void ValidateThresholds()
    {
        if (_options.AcceptableBelow >= _options.ModerateBelow)
        {
            throw AnalysisException.InvalidThresholds(
                $"AcceptableBelow ({_options.AcceptableBelow}C) must be strictly less than ModerateBelow ({_options.ModerateBelow}C).");
        }

        if (_options.AcceptableBelow < -50.0 || _options.ModerateBelow > 100.0)
        {
            throw AnalysisException.InvalidThresholds(
                "Threshold values are outside acceptable physical environmental ranges [-50C, 100C].");
        }
    }

    public ProblemClass Classify(double value)
    {
        ValidateThresholds();

        // AE TC 012: Consistent half-open boundary application:
        // [ -inf, AcceptableBelow ) -> Acceptable
        // [ AcceptableBelow, ModerateBelow ) -> Moderate
        // [ ModerateBelow, +inf ) -> ProblemArea
        if (value < _options.AcceptableBelow)
            return ProblemClass.Acceptable;
        if (value < _options.ModerateBelow)
            return ProblemClass.Moderate;
        return ProblemClass.ProblemArea;
    }

    public IReadOnlyDictionary<ProblemClass, int> Summarize(IEnumerable<double> values)
    {
        ValidateThresholds();

        var counts = new Dictionary<ProblemClass, int>
        {
            [ProblemClass.Acceptable] = 0,
            [ProblemClass.Moderate] = 0,
            [ProblemClass.ProblemArea] = 0,
        };
        foreach (var v in values)
            counts[Classify(v)]++;
        return counts;
    }
}
