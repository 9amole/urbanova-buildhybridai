using FluentValidation;
using Urbanova.Domain;

namespace Urbanova.Application.Feedback;

public static class FeedbackSourceValidator
{
    public static bool IsValidCombination(FeedbackSourceModule module, FeedbackSourceOutputType outputType) =>
        (module, outputType) switch
        {
            (FeedbackSourceModule.Module5, FeedbackSourceOutputType.Analysis) => true,
            (FeedbackSourceModule.Module5, FeedbackSourceOutputType.Finding) => true,
            (FeedbackSourceModule.Module6, FeedbackSourceOutputType.ScenarioComparison) => true,
            (FeedbackSourceModule.Module7, FeedbackSourceOutputType.Recommendation) => true,
            (FeedbackSourceModule.Module8, FeedbackSourceOutputType.Report) => true,
            (FeedbackSourceModule.Module9, FeedbackSourceOutputType.Explanation) => true,
            _ => false
        };
}

public static class FeedbackValidators
{
    private static readonly SubmitFeedbackRequestValidator SubmitValidator = new();

    public static void ValidateSubmitRequest(SubmitFeedbackRequest request)
    {
        var result = SubmitValidator.Validate(request);
        if (!result.IsValid)
        {
            var firstError = result.Errors[0];
            if (firstError.PropertyName == nameof(SubmitFeedbackRequest.Rating))
                throw FeedbackException.InvalidRating(firstError.ErrorMessage);
            if (firstError.PropertyName == nameof(SubmitFeedbackRequest.Category))
                throw FeedbackException.InvalidCategory(firstError.ErrorMessage);
            if (firstError.PropertyName == nameof(SubmitFeedbackRequest.Comment))
                throw FeedbackException.InvalidComment(firstError.ErrorMessage);
            if (firstError.PropertyName is "SourceCombination" or nameof(SubmitFeedbackRequest.SourceModule) or nameof(SubmitFeedbackRequest.SourceOutputType))
                throw FeedbackException.InvalidSourceCombination(firstError.ErrorMessage);

            throw new FeedbackException("VALIDATION_ERROR", firstError.ErrorMessage, 400);
        }
    }

    public static void ValidateSourceCombination(FeedbackSourceModule module, FeedbackSourceOutputType outputType)
    {
        if (!FeedbackSourceValidator.IsValidCombination(module, outputType))
        {
            throw FeedbackException.InvalidSourceCombination($"Output type '{outputType}' is not compatible with module '{module}'.");
        }
    }
}

public sealed class SubmitFeedbackRequestValidator : AbstractValidator<SubmitFeedbackRequest>
{
    public SubmitFeedbackRequestValidator()
    {
        RuleFor(x => x.SourceModule)
            .IsInEnum().WithMessage("SourceModule must be a valid Module 5 through Module 9 identifier.");

        RuleFor(x => x.SourceOutputId)
            .NotEmpty().WithMessage("SourceOutputId is required.")
            .MaximumLength(100).WithMessage("SourceOutputId cannot exceed 100 characters.");

        RuleFor(x => x.SourceOutputType)
            .IsInEnum().WithMessage("SourceOutputType must be a valid output type.");

        RuleFor(x => x.Category)
            .IsInEnum().WithMessage("Category must be one of the approved feedback categories.");

        RuleFor(x => x.Rating)
            .IsInEnum().WithMessage("Rating must be either Positive or Negative.");

        RuleFor(x => x.Comment)
            .MaximumLength(2000).WithMessage("Comment cannot exceed 2000 characters.")
            .When(x => !string.IsNullOrEmpty(x.Comment));

        RuleFor(x => x)
            .Must(x => FeedbackSourceValidator.IsValidCombination(x.SourceModule, x.SourceOutputType))
            .WithMessage(x => $"Output type '{x.SourceOutputType}' is not compatible with module '{x.SourceModule}'.")
            .WithName("SourceCombination");
    }
}

public sealed class UpdateFeedbackStatusRequestValidator : AbstractValidator<UpdateFeedbackStatusRequest>
{
    public UpdateFeedbackStatusRequestValidator()
    {
        RuleFor(x => x.Status)
            .IsInEnum().WithMessage("Status must be a valid feedback status.");

        RuleFor(x => x.ReviewOutcome)
            .IsInEnum().WithMessage("ReviewOutcome must be a valid outcome when supplied.")
            .When(x => x.ReviewOutcome.HasValue);

        RuleFor(x => x.Priority)
            .IsInEnum().WithMessage("Priority must be a valid priority value when supplied.")
            .When(x => x.Priority.HasValue);

        RuleFor(x => x.ReviewReason)
            .MaximumLength(2000).WithMessage("ReviewReason cannot exceed 2000 characters.")
            .When(x => !string.IsNullOrEmpty(x.ReviewReason));
    }
}

public sealed class FeedbackFilterRequestValidator : AbstractValidator<FeedbackFilterRequest>
{
    public FeedbackFilterRequestValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1).WithMessage("Page must be at least 1.");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100).WithMessage("PageSize must be between 1 and 100.");

        RuleFor(x => x)
            .Must(x => !x.FromDate.HasValue || !x.ToDate.HasValue || x.FromDate.Value <= x.ToDate.Value)
            .WithMessage("FromDate cannot be later than ToDate.")
            .WithName("DateRange");
    }
}

public sealed class ApproveFeedbackEvaluationRequestValidator : AbstractValidator<ApproveFeedbackEvaluationRequest>
{
    public ApproveFeedbackEvaluationRequestValidator()
    {
        RuleFor(x => x.EvaluationNotes)
            .MaximumLength(2000).WithMessage("EvaluationNotes cannot exceed 2000 characters.")
            .When(x => !string.IsNullOrEmpty(x.EvaluationNotes));
    }
}
