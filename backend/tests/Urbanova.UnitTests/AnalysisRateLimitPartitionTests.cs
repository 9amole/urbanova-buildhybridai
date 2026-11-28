using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Urbanova.Api.Analysis;

namespace Urbanova.UnitTests;

/// <summary>
/// Partitioning tests for the <c>analysis-run</c> fixed-window policy: the authenticated subject
/// is the partition (JWT <c>sub</c>, then the mapped name identifier), and only anonymous traffic
/// falls back to the remote IP. The policy parameters themselves are part of the contract.
/// </summary>
public sealed class AnalysisRateLimitPartitionTests
{
    private static DefaultHttpContext ContextWithUser(params Claim[] claims)
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "test")),
        };

        return context;
    }

    [Fact]
    public void Policy_ShouldBeTheDocumentedFixedWindow()
    {
        AnalysisRateLimitPartition.PolicyName.Should().Be("analysis-run");
        AnalysisRateLimitPartition.PermitLimit.Should().Be(10);
        AnalysisRateLimitPartition.Window.Should().Be(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void SubClaim_IsThePartitionKey()
    {
        var context = ContextWithUser(new Claim(JwtRegisteredClaimNames.Sub, "user-123"));
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.5");

        AnalysisRateLimitPartition.KeyFor(context).Should().Be("user-123");
    }

    [Fact]
    public void MappedNameIdentifier_IsUsedWhenSubIsAbsent()
    {
        var context = ContextWithUser(new Claim(ClaimTypes.NameIdentifier, "user-456"));
        context.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.5");

        AnalysisRateLimitPartition.KeyFor(context).Should().Be("user-456");
    }

    [Fact]
    public void SubClaim_WinsOverMappedNameIdentifier()
    {
        var context = ContextWithUser(
            new Claim(ClaimTypes.NameIdentifier, "mapped-value"),
            new Claim(JwtRegisteredClaimNames.Sub, "raw-sub"));

        AnalysisRateLimitPartition.KeyFor(context).Should().Be("raw-sub");
    }

    [Fact]
    public void AnonymousRequest_FallsBackToRemoteIp()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.7");

        AnalysisRateLimitPartition.KeyFor(context).Should().Be("198.51.100.7");
    }

    [Fact]
    public void AnonymousRequestWithoutRemoteIp_UsesTheUnknownSentinel()
    {
        var context = new DefaultHttpContext();

        AnalysisRateLimitPartition.KeyFor(context).Should().Be("unknown");
    }

    [Fact]
    public void WhitespaceSubjectClaim_FallsBackInsteadOfPartitioningOnBlank()
    {
        var context = ContextWithUser(
            new Claim(JwtRegisteredClaimNames.Sub, "   "),
            new Claim(ClaimTypes.NameIdentifier, "mapped-value"));
        context.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.8");

        // A blank sub cannot partition: the lookup falls through to the remote IP rather than
        // grouping unrelated callers under an empty key.
        AnalysisRateLimitPartition.KeyFor(context).Should().Be("198.51.100.8");
    }

    [Fact]
    public void KeyFor_NullContext_Throws()
    {
        var act = () => AnalysisRateLimitPartition.KeyFor(null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
