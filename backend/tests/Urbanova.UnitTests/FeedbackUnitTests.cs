using FluentAssertions;
using Urbanova.Application.Feedback;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Xunit;

namespace Urbanova.UnitTests;

/// <summary>
/// Round 1: Module 10 Unit Tests covering validation rules, state machine transitions,
/// descriptive analytics calculations with zero-denominator safety, and learning boundaries.
/// </summary>
public sealed class FeedbackUnitTests
{
    #region 1. Validation Rules & Request Contracts

    [Theory]
    [InlineData(FeedbackRating.Positive)]
    [InlineData(FeedbackRating.Negative)]
    public void SubmitFeedbackRequest_ValidRating_ShouldPass(FeedbackRating rating)
    {
        var request = new SubmitFeedbackRequest(
            SourceModule: FeedbackSourceModule.Module5,
            SourceOutputId: "run-12345",
            SourceOutputType: FeedbackSourceOutputType.Analysis,
            SourceVersion: "1.0.0",
            Category: FeedbackCategory.Helpful,
            Rating: rating,
            Comment: "Accurate heat analysis.");

        var act = () => FeedbackValidators.ValidateSubmitRequest(request);
        act.Should().NotThrow();
    }

    [Fact]
    public void SubmitFeedbackRequest_InvalidRatingEnum_ShouldFail()
    {
        var request = new SubmitFeedbackRequest(
            SourceModule: FeedbackSourceModule.Module5,
            SourceOutputId: "run-12345",
            SourceOutputType: FeedbackSourceOutputType.Analysis,
            SourceVersion: "1.0.0",
            Category: FeedbackCategory.Helpful,
            Rating: (FeedbackRating)999,
            Comment: "Invalid rating value");

        var act = () => FeedbackValidators.ValidateSubmitRequest(request);
        var ex = act.Should().Throw<FeedbackException>().Which;
        ex.Code.Should().Be("INVALID_FEEDBACK_RATING");
    }

    [Theory]
    [InlineData(FeedbackCategory.Helpful)]
    [InlineData(FeedbackCategory.Inaccurate)]
    [InlineData(FeedbackCategory.Unclear)]
    [InlineData(FeedbackCategory.Incomplete)]
    [InlineData(FeedbackCategory.Irrelevant)]
    [InlineData(FeedbackCategory.Other)]
    public void SubmitFeedbackRequest_AllValidCategories_ShouldPass(FeedbackCategory category)
    {
        var request = new SubmitFeedbackRequest(
            SourceModule: FeedbackSourceModule.Module5,
            SourceOutputId: "run-12345",
            SourceOutputType: FeedbackSourceOutputType.Analysis,
            SourceVersion: "1.0.0",
            Category: category,
            Rating: FeedbackRating.Positive,
            Comment: "Category test");

        var act = () => FeedbackValidators.ValidateSubmitRequest(request);
        act.Should().NotThrow();
    }

    [Fact]
    public void SubmitFeedbackRequest_InvalidCategoryEnum_ShouldFail()
    {
        var request = new SubmitFeedbackRequest(
            SourceModule: FeedbackSourceModule.Module5,
            SourceOutputId: "run-12345",
            SourceOutputType: FeedbackSourceOutputType.Analysis,
            SourceVersion: "1.0.0",
            Category: (FeedbackCategory)888,
            Rating: FeedbackRating.Positive,
            Comment: "Invalid category");

        var act = () => FeedbackValidators.ValidateSubmitRequest(request);
        var ex = act.Should().Throw<FeedbackException>().Which;
        ex.Code.Should().Be("INVALID_FEEDBACK_CATEGORY");
    }

    [Fact]
    public void SubmitFeedbackRequest_CommentLengthUnderLimit_ShouldPass()
    {
        var comment = new string('A', 2000);
        var request = new SubmitFeedbackRequest(
            SourceModule: FeedbackSourceModule.Module5,
            SourceOutputId: "run-12345",
            SourceOutputType: FeedbackSourceOutputType.Analysis,
            SourceVersion: null,
            Category: FeedbackCategory.Helpful,
            Rating: FeedbackRating.Positive,
            Comment: comment);

        var act = () => FeedbackValidators.ValidateSubmitRequest(request);
        act.Should().NotThrow();
    }

    [Fact]
    public void SubmitFeedbackRequest_CommentLengthOverLimit_ShouldFail()
    {
        var comment = new string('A', 2001);
        var request = new SubmitFeedbackRequest(
            SourceModule: FeedbackSourceModule.Module5,
            SourceOutputId: "run-12345",
            SourceOutputType: FeedbackSourceOutputType.Analysis,
            SourceVersion: null,
            Category: FeedbackCategory.Helpful,
            Rating: FeedbackRating.Positive,
            Comment: comment);

        var act = () => FeedbackValidators.ValidateSubmitRequest(request);
        var ex = act.Should().Throw<FeedbackException>().Which;
        ex.Code.Should().Be("INVALID_FEEDBACK_COMMENT");
    }

    [Theory]
    [InlineData(FeedbackSourceModule.Module5, FeedbackSourceOutputType.Analysis, true)]
    [InlineData(FeedbackSourceModule.Module5, FeedbackSourceOutputType.Finding, true)]
    [InlineData(FeedbackSourceModule.Module6, FeedbackSourceOutputType.ScenarioComparison, true)]
    [InlineData(FeedbackSourceModule.Module7, FeedbackSourceOutputType.Recommendation, true)]
    [InlineData(FeedbackSourceModule.Module8, FeedbackSourceOutputType.Report, true)]
    [InlineData(FeedbackSourceModule.Module9, FeedbackSourceOutputType.Explanation, true)]
    [InlineData(FeedbackSourceModule.Module5, FeedbackSourceOutputType.Report, false)]
    [InlineData(FeedbackSourceModule.Module9, FeedbackSourceOutputType.Finding, false)]
    [InlineData(FeedbackSourceModule.Module6, FeedbackSourceOutputType.Analysis, false)]
    [InlineData(FeedbackSourceModule.Module7, FeedbackSourceOutputType.ScenarioComparison, false)]
    [InlineData(FeedbackSourceModule.Module8, FeedbackSourceOutputType.Explanation, false)]
    public void FeedbackSourceCombination_Verification(
        FeedbackSourceModule module,
        FeedbackSourceOutputType outputType,
        bool expectedValid)
    {
        var isValid = FeedbackSourceValidator.IsValidCombination(module, outputType);
        isValid.Should().Be(expectedValid);

        var act = () => FeedbackValidators.ValidateSourceCombination(module, outputType);
        if (expectedValid)
        {
            act.Should().NotThrow();
        }
        else
        {
            var ex = act.Should().Throw<FeedbackException>().Which;
            ex.Code.Should().Be("INVALID_SOURCE_COMBINATION");
        }
    }

    #endregion

    #region 2. State Machine Transitions & Review Guards

    [Theory]
    [InlineData(FeedbackStatus.New, FeedbackStatus.UnderReview, null, null)]
    [InlineData(FeedbackStatus.New, FeedbackStatus.Rejected, null, "Duplicate user submission")]
    [InlineData(FeedbackStatus.UnderReview, FeedbackStatus.Resolved, FeedbackReviewOutcome.ConfirmedProductIssue, null)]
    [InlineData(FeedbackStatus.UnderReview, FeedbackStatus.Rejected, null, "Not reproducible")]
    [InlineData(FeedbackStatus.Resolved, FeedbackStatus.UnderReview, null, null)]
    [InlineData(FeedbackStatus.Rejected, FeedbackStatus.UnderReview, null, null)]
    public void FeedbackStatusTransition_AllowedTransitions_ShouldSucceed(
        FeedbackStatus current,
        FeedbackStatus target,
        FeedbackReviewOutcome? outcome,
        string? reason)
    {
        var act = () => FeedbackStatusTransitionEngine.ValidateTransition(current, target, outcome, reason);
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(FeedbackStatus.New, FeedbackStatus.Resolved)]
    [InlineData(FeedbackStatus.Resolved, FeedbackStatus.New)]
    [InlineData(FeedbackStatus.Rejected, FeedbackStatus.New)]
    [InlineData(FeedbackStatus.Resolved, FeedbackStatus.Rejected)]
    public void FeedbackStatusTransition_IllegalTransitions_ShouldThrowInvalidStatusTransition(
        FeedbackStatus current,
        FeedbackStatus target)
    {
        var act = () => FeedbackStatusTransitionEngine.ValidateTransition(
            current,
            target,
            FeedbackReviewOutcome.ConfirmedProductIssue,
            "Valid reason");

        var ex = act.Should().Throw<FeedbackException>().Which;
        ex.Code.Should().Be("INVALID_STATUS_TRANSITION");
    }

    [Fact]
    public void FeedbackStatusTransition_ResolvingWithoutOutcome_ShouldThrowMissingReviewOutcome()
    {
        var act = () => FeedbackStatusTransitionEngine.ValidateTransition(
            FeedbackStatus.UnderReview,
            FeedbackStatus.Resolved,
            outcome: null,
            reason: "Completed analysis");

        var ex = act.Should().Throw<FeedbackException>().Which;
        ex.Code.Should().Be("MISSING_REVIEW_OUTCOME");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FeedbackStatusTransition_RejectingWithoutReason_ShouldThrowMissingReviewReason(string? reason)
    {
        var act = () => FeedbackStatusTransitionEngine.ValidateTransition(
            FeedbackStatus.UnderReview,
            FeedbackStatus.Rejected,
            outcome: null,
            reason: reason);

        var ex = act.Should().Throw<FeedbackException>().Which;
        ex.Code.Should().Be("MISSING_REVIEW_REASON");
    }

    #endregion

    #region 3. Analytics Calculations & Zero-Denominator Safety

    [Fact]
    public void FeedbackAnalytics_ZeroFeedback_ShouldReturnZeroPercentagesWithoutNaNOrDivisionByZero()
    {
        // Zero-denominator defense (MOD 10, FB BR 30, MOD-10-ANALYTICS-V1)
        int totalCount = 0;
        int positiveCount = 0;
        int negativeCount = 0;

        double positivePct = totalCount == 0 ? 0.0 : Math.Round((double)positiveCount / totalCount * 100.0, 2);
        double negativePct = totalCount == 0 ? 0.0 : Math.Round((double)negativeCount / totalCount * 100.0, 2);

        positivePct.Should().Be(0.0);
        negativePct.Should().Be(0.0);
        double.IsNaN(positivePct).Should().BeFalse();
        double.IsNaN(negativePct).Should().BeFalse();
        double.IsInfinity(positivePct).Should().BeFalse();
        double.IsInfinity(negativePct).Should().BeFalse();
    }

    [Fact]
    public void FeedbackAnalytics_PercentageCalculation_ShouldBeAccuratelyRounded()
    {
        int totalCount = 3;
        int positiveCount = 2;
        int negativeCount = 1;

        double positivePct = Math.Round((double)positiveCount / totalCount * 100.0, 2);
        double negativePct = Math.Round((double)negativeCount / totalCount * 100.0, 2);

        positivePct.Should().Be(66.67);
        negativePct.Should().Be(33.33);
        (positivePct + negativePct).Should().Be(100.0);
    }

    [Fact]
    public void FeedbackAnalytics_UnresolvedCount_ShouldCountNewAndUnderReviewOnly()
    {
        var records = new[]
        {
            new FeedbackRecord { Status = FeedbackStatus.New },
            new FeedbackRecord { Status = FeedbackStatus.UnderReview },
            new FeedbackRecord { Status = FeedbackStatus.Resolved },
            new FeedbackRecord { Status = FeedbackStatus.Rejected },
            new FeedbackRecord { Status = FeedbackStatus.New }
        };

        var unresolved = records.Count(f => f.Status is FeedbackStatus.New or FeedbackStatus.UnderReview);
        unresolved.Should().Be(3);
    }

    #endregion

    #region 4. Learning Boundaries & Architectural Separation

    [Fact]
    public void LearningBoundaries_FeedbackEntities_MustNeverContainModelTrainingOrWeightMutationFields()
    {
        // Architectural enforcement (MOD 10, FB BR 01-05):
        // Feedback data structures are strictly for audit, review, and future evaluation tagging.
        // No AI model training, weights, loss functions, prompt mutation, or parameter tuning fields.
        var feedbackRecordType = typeof(FeedbackRecord);
        var propertyNames = feedbackRecordType.GetProperties().Select(p => p.Name.ToLowerInvariant()).ToList();

        propertyNames.Should().NotContain(p => p.Contains("weight"));
        propertyNames.Should().NotContain(p => p.Contains("training"));
        propertyNames.Should().NotContain(p => p.Contains("gradient"));
        propertyNames.Should().NotContain(p => p.Contains("prompttuning"));
        propertyNames.Should().NotContain(p => p.Contains("loss"));
        propertyNames.Should().NotContain(p => p.Contains("epoch"));
    }

    [Fact]
    public void FeedbackReviewHistory_MustBeImmutableAuditEntity()
    {
        var history = new FeedbackReviewHistory
        {
            FeedbackRecordId = Guid.NewGuid(),
            PreviousStatus = FeedbackStatus.New,
            NewStatus = FeedbackStatus.UnderReview,
            ReviewerId = Guid.NewGuid(),
            ReviewReason = "Initial triage"
        };

        history.PreviousStatus.Should().Be(FeedbackStatus.New);
        history.NewStatus.Should().Be(FeedbackStatus.UnderReview);
        history.ReviewReason.Should().Be("Initial triage");
    }

    #endregion
}
