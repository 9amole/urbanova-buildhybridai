using System.Text;
using System.Text.Json;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// Serialization tests for the served result payload: <c>SerializeToUtf8Bytes</c> uses the same
/// strict contract options, produces BOM-less UTF-8 that deserializes back into an equivalent
/// (and still valid) response, preserves additive members, and never mutates the shared options.
/// </summary>
public sealed class PipelineResponseJsonSerializationTests
{
    [Fact]
    public void SerializeToUtf8Bytes_ProducesBomlessUtf8_ThatRoundTrips()
    {
        var original = PipelineResponseJson.Deserialize(PipelineFixtures.ReadRaw(PipelineFixtures.ValidHigh));

        var bytes = PipelineResponseJson.SerializeToUtf8Bytes(original);

        bytes.Should().NotBeEmpty();
        bytes[0].Should().Be((byte)'{', "strict JSON must start with the root object, never a BOM");

        var text = Encoding.UTF8.GetString(bytes);
        var roundTripped = PipelineResponseJson.Deserialize(text);

        roundTripped.Schema!.Version.Should().Be(original.Schema!.Version);
        roundTripped.SiteProfile!.SiteMetrics!.TotalZones.Should().Be(original.SiteProfile!.SiteMetrics!.TotalZones);

        new PipelineResponseValidator().Validate(roundTripped).IsValid
            .Should().BeTrue("a serialized valid response must deserialize and validate unchanged");
    }

    [Fact]
    public void SerializeToUtf8Bytes_UsesSnakeCaseContractNames()
    {
        var original = PipelineResponseJson.Deserialize(PipelineFixtures.ReadRaw(PipelineFixtures.ValidLow));

        var text = Encoding.UTF8.GetString(PipelineResponseJson.SerializeToUtf8Bytes(original));

        using var document = JsonDocument.Parse(text);
        document.RootElement.TryGetProperty("_schema", out _).Should().BeTrue();
        document.RootElement.TryGetProperty("site_profile", out _).Should().BeTrue();
        text.Should().NotContain("SiteProfile", "names come from the contract attributes, not CLR names");
    }

    [Fact]
    public void SerializeToUtf8Bytes_PreservesAdditiveMembers()
    {
        var original = PipelineResponseJson.Deserialize(
            PipelineFixtures.ReadRaw(PipelineFixtures.UnknownAdditiveFields));

        var text = Encoding.UTF8.GetString(PipelineResponseJson.SerializeToUtf8Bytes(original));

        text.Should().Contain("extra_diagnostics").And.Contain("extra_flag");
    }

    [Fact]
    public void SerializeToUtf8Bytes_NullResponse_Throws()
    {
        var act = () => PipelineResponseJson.SerializeToUtf8Bytes(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void SerializeToUtf8Bytes_DoesNotMutateTheSharedOptions()
    {
        var optionsBefore = PipelineResponseJson.Options;
        var original = PipelineResponseJson.Deserialize(PipelineFixtures.ReadRaw(PipelineFixtures.ValidHigh));

        _ = PipelineResponseJson.SerializeToUtf8Bytes(original);

        PipelineResponseJson.Options.Should().BeSameAs(optionsBefore, "the shared options instance is never replaced");
        PipelineResponseJson.Options.PropertyNamingPolicy.Should().BeNull();
        PipelineResponseJson.Options.PropertyNameCaseInsensitive.Should().BeFalse();
        PipelineResponseJson.Options.NumberHandling.Should().Be(System.Text.Json.Serialization.JsonNumberHandling.Strict);
    }
}
