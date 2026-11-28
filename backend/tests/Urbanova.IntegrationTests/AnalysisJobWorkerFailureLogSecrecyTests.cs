using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Infrastructure.AnalysisJobs;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Failure-path log secrecy for the analysis worker foundation. The worker is allowed to hand
/// the exception object to <see cref="ILogger"/>, so the logger provider may capture its rendered
/// form; the application itself must keep the message and structured values stable, identifier-
/// free and free of manually rendered exception details.
/// </summary>
public sealed class AnalysisJobWorkerFailureLogSecrecyTests
{
    [Fact]
    public async Task WorkerFailurePath_LogsOnlyAStableContext_WithoutManuallyRenderingTheException()
    {
        var sentinel = Guid.NewGuid().ToString("N");
        var logs = new CapturingLoggerProvider();
        var loggerFactory = new CapturingLoggerFactory(logs);

        var services = new ServiceCollection();
        services.AddScoped<IAnalysisJobLeaseService>(_ => new ThrowingLeaseService(sentinel));
        await using var provider = services.BuildServiceProvider();

        var worker = new AnalysisJobWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new AnalysisWorkerOptions
            {
                Enabled = true,
                PollIntervalSeconds = 1,
                LeaseDurationSeconds = 3,
                BatchSize = 1,
            }),
            loggerFactory.CreateLogger<AnalysisJobWorker>());

        var workerId = (Guid)typeof(AnalysisJobWorker)
            .GetField("_workerId", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(worker)!;

        await worker.StartAsync(CancellationToken.None);

        var failure = await logs.WaitForEntryAsync(
            entry => entry.Level == LogLevel.Error
                && entry.Category.Contains(nameof(AnalysisJobWorker), StringComparison.Ordinal),
            TimeSpan.FromSeconds(10));

        await worker.StopAsync(CancellationToken.None);

        failure.Message.Should().Be(
            "Analysis worker cycle failed; retrying after the poll interval.",
            "the stable application message replaces the exception details");

        // The application must not copy the exception into the message or a structured property.
        failure.Values.Should().NotContain(value =>
            value.Contains(sentinel, StringComparison.OrdinalIgnoreCase));
        failure.Values.Should().NotContain(value =>
            value.Contains("Synthetic failure", StringComparison.OrdinalIgnoreCase));

        // Passing the exception object to ILogger is the allowed pattern; the capture proves the
        // sentinel can only surface through the logger-owned exception rendering channel.
        failure.Exception.Should().NotBeNull();
        failure.Exception!.Should().Contain(sentinel);

        var applicationText = new[] { failure.Message }
            .Concat(failure.Values)
            .ToArray();

        var forbidden = new List<string>
        {
            sentinel,
            TestApp.ConnectionStringFor(TestApp.TestDatabase),
            TestApp.LocalDbServer,
            TestApp.TestDatabase,
            "UPDATE [AnalysisJobs]",
            "UPDLOCK",
            "READPAST",
            "SYSUTCDATETIME",
            "OUTPUT inserted.",
            "@workerId",
            "@batchSize",
            "@leaseSeconds",
            "@jobId",
            "@attemptCount",
            workerId.ToString("D"),
            workerId.ToString("N"),
            workerId.ToString("B"),
        };

        applicationText.Should().NotContain(text =>
            forbidden.Any(secret => text.Contains(secret, StringComparison.OrdinalIgnoreCase)),
            "the stable message and structured values never leak secrets or SQL details");
    }

    private sealed class ThrowingLeaseService(string sentinel) : IAnalysisJobLeaseService
    {
        public Task<IReadOnlyList<ClaimedAnalysisJob>> ClaimAsync(
            Guid workerId,
            int batchSize,
            int leaseDurationSeconds,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException($"Synthetic failure {sentinel}.");

        public Task<bool> RenewAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            int leaseDurationSeconds,
            CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task<bool> ReleaseAsync(
            Guid jobId,
            Guid workerId,
            int attemptCount,
            CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }
}
