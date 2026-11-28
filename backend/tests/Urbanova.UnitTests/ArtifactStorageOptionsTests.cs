using FluentAssertions;
using Microsoft.Extensions.Options;
using Urbanova.Application.Storage;

namespace Urbanova.UnitTests;

/// <summary>
/// B5 options: safe defaults, bounded size, explicit content policy and a fail-closed S3 scaffold.
/// No database, filesystem or host is involved.
/// </summary>
public sealed class ArtifactStorageOptionsTests
{
    private static ArtifactStorageOptions Defaults() => new();

    private static ValidateOptionsResult Validate(ArtifactStorageOptions options) =>
        new ArtifactStorageOptionsValidator().Validate(Options.DefaultName, options);

    private static ArtifactStorageOptions ValidS3() => new()
    {
        Provider = ArtifactStorageProvider.S3,
        S3 = new S3CompatibleStorageOptions
        {
            BucketName = "urbanova-artifacts",
            Region = "eu-central-1",
        },
    };

    [Fact]
    public void Options_UseTheReviewedDefaults()
    {
        var options = Defaults();

        ArtifactStorageOptions.SectionName.Should().Be("ArtifactStorage");
        options.Provider.Should().Be(ArtifactStorageProvider.Local);
        options.LocalRootPath.Should().Be("AppData/artifacts");
        options.MaxObjectBytes.Should().Be(52_428_800);
        options.AllowedContentTypes.Should().NotBeEmpty();
        options.S3.BucketName.Should().BeEmpty();
        options.S3.Region.Should().BeEmpty();
        options.S3.UsePathStyle.Should().BeFalse();
    }

    [Fact]
    public void Validator_AcceptsTheDefaults()
    {
        Validate(Defaults()).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validator_AcceptsTheSizeBoundaries()
    {
        Validate(new ArtifactStorageOptions
        {
            MaxObjectBytes = ArtifactStorageOptionsValidator.MinimumMaxObjectBytes,
        }).Succeeded.Should().BeTrue();

        Validate(new ArtifactStorageOptions
        {
            MaxObjectBytes = ArtifactStorageOptionsValidator.MaximumMaxObjectBytes,
        }).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(5_368_709_121)]
    public void Validator_RejectsSizeOutsideTheRange(long maxObjectBytes)
    {
        var result = Validate(new ArtifactStorageOptions { MaxObjectBytes = maxObjectBytes });

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("MaxObjectBytes", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsAnUndefinedProvider()
    {
        var result = Validate(new ArtifactStorageOptions
        {
            Provider = (ArtifactStorageProvider)999,
        });

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("Provider", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsEmptyLocalRoot()
    {
        var result = Validate(new ArtifactStorageOptions { LocalRootPath = "   " });

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("LocalRootPath", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsInvalidPathCharacters()
    {
        var result = Validate(new ArtifactStorageOptions { LocalRootPath = "AppData/\0artifacts" });

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("LocalRootPath", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsEmptyOrMissingContentTypeList()
    {
        Validate(new ArtifactStorageOptions { AllowedContentTypes = [] }).Failed.Should().BeTrue();
        Validate(new ArtifactStorageOptions { AllowedContentTypes = null! }).Failed.Should().BeTrue();
    }

    [Theory]
    [InlineData("*/*")]
    [InlineData("*/json")]
    [InlineData("not-a-media-type")]
    [InlineData("")]
    public void Validator_RejectsInvalidContentTypePatterns(string pattern)
    {
        var result = Validate(new ArtifactStorageOptions { AllowedContentTypes = [pattern] });

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("AllowedContentTypes", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_AcceptsSubtypeWildcards()
    {
        Validate(new ArtifactStorageOptions { AllowedContentTypes = ["image/*", "application/json"] })
            .Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validator_RejectsS3WithoutBucketOrLocation()
    {
        var missingBucket = Validate(new ArtifactStorageOptions
        {
            Provider = ArtifactStorageProvider.S3,
            S3 = new S3CompatibleStorageOptions { Region = "eu-central-1" },
        });
        var missingLocation = Validate(new ArtifactStorageOptions
        {
            Provider = ArtifactStorageProvider.S3,
            S3 = new S3CompatibleStorageOptions { BucketName = "urbanova-artifacts" },
        });

        missingBucket.Failed.Should().BeTrue();
        missingBucket.Failures.Should().Contain(message =>
            message.Contains("BucketName", StringComparison.Ordinal));
        missingLocation.Failed.Should().BeTrue();
        missingLocation.Failures.Should().Contain(message =>
            message.Contains("Region", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("relative/service")]
    [InlineData("ftp://s3.example.com")]
    [InlineData("https://user:secret@s3.example.com")]
    public void Validator_RejectsUnsafeS3ServiceUrls(string serviceUrl)
    {
        var options = ValidS3();
        options.S3.ServiceUrl = serviceUrl;

        var result = Validate(options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("ServiceUrl", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("/absolute")]
    [InlineData("a//b")]
    [InlineData("a\\b")]
    public void Validator_RejectsUnsafeS3Prefixes(string prefix)
    {
        var options = ValidS3();
        options.S3.Prefix = prefix;

        var result = Validate(options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("Prefix", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsInvalidBucketNames()
    {
        var options = ValidS3();
        options.S3.BucketName = "Urbanova_Artifacts";

        var result = Validate(options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("BucketName", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_RejectsS3SelectionEvenWithValidShape()
    {
        var result = Validate(ValidS3());

        result.Failed.Should().BeTrue(
            "the S3-compatible adapter is scaffolding only in B5");
        result.Failures.Should().Contain(message =>
            message.Contains("scaffolding", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_AcceptsS3ShapeWithACustomServiceUrl()
    {
        var options = ValidS3();
        options.S3.Region = string.Empty;
        options.S3.ServiceUrl = "http://minio:9000";
        options.S3.UsePathStyle = true;
        options.S3.Prefix = "urbanova/artifacts";

        var result = Validate(options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().ContainSingle(message =>
            message.Contains("scaffolding", StringComparison.Ordinal));
    }
}
