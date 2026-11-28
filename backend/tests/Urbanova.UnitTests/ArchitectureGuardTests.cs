using System.Reflection;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.UnitTests;

/// <summary>
/// Phase 1 architecture guards: Domain must stay dependency-free (Clean Architecture).
/// Application may use FluentValidation but not EF Core / ASP.NET Core.
/// These guards run on every build to catch layering violations early.
/// </summary>
public sealed class ArchitectureGuardTests
{
    [Fact]
    public void Domain_ShouldNotReferenceInfrastructureConcerns()
    {
        var domain = typeof(Urbanova.Domain.Entities.Project).Assembly;
        var refs = domain.GetReferencedAssemblies().Select(a => a.Name).ToHashSet();

        refs.Should().NotContain("Microsoft.EntityFrameworkCore",
            "Domain must not depend on EF Core (Phase 2+ lives in Infrastructure).");
        refs.Should().NotContain("Microsoft.AspNetCore.Mvc.Core",
            "Domain must not depend on ASP.NET Core.");
        refs.Should().NotContain("Urbanova.Infrastructure",
            "Dependency direction is Infrastructure -> Domain, never the reverse.");
        refs.Should().NotContain("Urbanova.Application",
            "Dependency direction is Application -> Domain, never the reverse.");
    }

    [Fact]
    public void Application_ShouldNotReferenceInfrastructureOrApi()
    {
        var app = typeof(Urbanova.Application.Placeholder).Assembly;
        var refs = app.GetReferencedAssemblies().Select(a => a.Name).ToHashSet();

        refs.Should().NotContain("Microsoft.EntityFrameworkCore");
        refs.Should().NotContain("Urbanova.Infrastructure");
    }

    [Fact]
    public void PipelineResponseContracts_ShouldLiveInApplicationPipelineIntegrationNamespace()
    {
        var applicationAssembly = typeof(Urbanova.Application.Placeholder).Assembly;

        var contractTypes = new[]
        {
            typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisResponse),
            typeof(Urbanova.Application.PipelineIntegration.PipelineResponseValidator),
            typeof(Urbanova.Application.PipelineIntegration.IPipelineResponseValidator),
            typeof(Urbanova.Application.PipelineIntegration.PipelineValidationResult),
            typeof(Urbanova.Application.PipelineIntegration.PipelineValidationError),
            typeof(Urbanova.Application.PipelineIntegration.IAnalysisPipelineClient),
            typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineRequest),
            typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineConfig),
            typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineInvocation),
            typeof(Urbanova.Application.PipelineIntegration.PipelineInvocationResult),
        };

        contractTypes.Should().OnlyContain(t =>
            t.Assembly == applicationAssembly
            && t.Namespace == "Urbanova.Application.PipelineIntegration");
    }

    [Fact]
    public void ApplicationPipelineIntegration_ShouldNotReferenceTransportOrPersistenceAssemblies()
    {
        var app = typeof(Urbanova.Application.Placeholder).Assembly;
        var refs = app.GetReferencedAssemblies().Select(a => a.Name).ToHashSet();

        refs.Should().NotContain("System.Net.Http",
            "the pipeline invocation port is transport-neutral; concrete transports are pending AI/Data confirmation.");
        refs.Should().NotContain("Microsoft.EntityFrameworkCore");
        refs.Should().NotContain("Urbanova.Infrastructure");
        refs.Should().NotContain(name =>
            name != null && name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Fact]
    public void Domain_ShouldNotCarryPipelineContractsOrTransportConcerns()
    {
        var domain = typeof(Urbanova.Domain.Entities.Project).Assembly;
        var refs = domain.GetReferencedAssemblies().Select(a => a.Name).ToHashSet();

        refs.Should().NotContain("System.Net.Http",
            "concrete transports are Infrastructure concerns; pipeline invocation stays behind a transport-neutral Application port.");
        refs.Should().NotContain(name =>
                name != null && name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal),
            "Domain must not depend on ASP.NET Core hosting or transport.");
        refs.Should().NotContain("Urbanova.Infrastructure",
            "dependency direction is Infrastructure -> Domain, never the reverse.");
        refs.Should().NotContain("Urbanova.Application",
            "pipeline response contracts and JSON mapping live in Application/Infrastructure, never in Domain.");

        // System.Text.Json is referenced by the pre-existing report model only
        // (Urbanova.Domain.Reporting uses JsonElement for flexible report payloads); that legacy
        // usage is out of PR-1 scope. Dependencies are detected from member signatures - never
        // from type names - so any other Domain type picking up JSON mechanics fails this guard.
        DependsOnAssembly(typeof(System.Text.Json.JsonElement), "System.Text.Json").Should().BeTrue(
            "positive control: the dependency scan must actually detect System.Text.Json members");

        var jsonMechanicsOutsideReporting = domain.GetTypes()
            .Where(type => type.Namespace is null
                || !type.Namespace.StartsWith("Urbanova.Domain.Reporting", StringComparison.Ordinal))
            .Where(type => DeclaredMemberTypes(type)
                .Any(memberType => DependsOnAssembly(memberType, "System.Text.Json")))
            .Select(type => type.FullName ?? type.Name)
            .ToArray();

        jsonMechanicsOutsideReporting.Should().BeEmpty(
            "pipeline JSON mechanics belong to Application/Infrastructure; the pre-existing report model is the only tolerated legacy usage.");
    }

    [Fact]
    public void PipelineRequestContracts_ShouldLiveInApplicationPipelineIntegrationNamespace()
    {
        var applicationAssembly = typeof(Urbanova.Application.Placeholder).Assembly;

        var contractTypes = new[]
        {
            typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisRequest),
            typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisEffectiveRequest),
            typeof(Urbanova.Application.PipelineIntegration.PipelineRequestValidator),
            typeof(Urbanova.Application.PipelineIntegration.IPipelineRequestValidator),
            typeof(Urbanova.Application.PipelineIntegration.PipelineRequestValidationResult),
            typeof(Urbanova.Application.PipelineIntegration.PipelineRequestParseResult),
            typeof(Urbanova.Application.PipelineIntegration.PipelineRequestValidationError),
            typeof(Urbanova.Application.PipelineIntegration.PipelineRequestValidationCodes),
            typeof(Urbanova.Application.PipelineIntegration.PipelineRequestLimits),
            typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisExecutionRequest),
            typeof(Urbanova.Application.PipelineIntegration.PipelineRequestMapper),
            typeof(Urbanova.Application.PipelineIntegration.AiPipelineMode),
            typeof(Urbanova.Application.PipelineIntegration.AiPipelineOptions),
            typeof(Urbanova.Application.PipelineIntegration.AiPipelineOptionsValidator),
        };

        contractTypes.Should().OnlyContain(t =>
            t.Assembly == applicationAssembly
            && t.Namespace == "Urbanova.Application.PipelineIntegration");
    }

    [Fact]
    public void PipelineTransportModels_ShouldExposeExactlyThePythonContractMembers()
    {
        static string[] Properties(Type type) => type
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Properties(typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineRequest))
            .Should().Equal(
                ["AnalysisMonth", "AnalysisYear", "BoundaryGeoJson", "Config", "Description", "ProjectName"],
                "the Python body has exactly AnalysisRequestSchema's six members");

        Properties(typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineConfig))
            .Should().Equal(
                ["CellSizeM", "CloudCoverMax", "HotspotMinTri", "HotspotPercentile", "HttpMaxRetries", "HttpTimeoutS"],
                "only the non-secret pipeline config subset is transported");

        Properties(typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisExecutionRequest))
            .Should().Equal(
                ["EffectiveRequest", "Options", "ProjectId", "ProjectName"],
                "the internal execution context carries request, project context and server options only");

        Properties(typeof(Urbanova.Application.PipelineIntegration.AiPipelineOptions))
            .Should().Equal(
                ["CloudCoverMax", "HotspotMinTri", "HotspotPercentile", "HttpMaxRetries", "HttpTimeoutSeconds", "Mode"],
                "no credential, endpoint, path, output or job setting is server-owned here");
    }

    [Fact]
    public void PipelineTransportModels_ShouldNeverCarryCredentialsPathsOrJobOutputFields()
    {
        string[] forbiddenFragments =
        [
            "Credential", "Token", "Password", "Secret", "Username", "ApiKey",
            "Output", "Path", "JobId", "ProjectId", "ClipToBoundary", "DataConfidence",
            "IncludeSatellitePixels",
        ];

        var transported = new[]
        {
            typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineRequest),
            typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineConfig),
        };

        foreach (var type in transported)
        {
            var names = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(property => property.Name)
                .ToArray();

            names.Should().NotContain(name =>
                forbiddenFragments.Any(fragment => name.Contains(fragment, StringComparison.Ordinal)),
                $"{type.Name} is the exact non-secret Python wire contract");
        }

        // The invocation envelope carries the separate runner argument and a backend-side clip
        // hint, but neither may be serialized into the Python AnalysisRequestSchema body.
        typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineInvocation)
            .GetProperty("IncludeSatellitePixels")!
            .GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>()
            .Should().NotBeNull();
        typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineInvocation)
            .GetProperty("ClipToBoundary")!
            .GetCustomAttribute<System.Text.Json.Serialization.JsonIgnoreAttribute>()
            .Should().NotBeNull();
    }

    [Fact]
    public void PipelineRequestJsonMechanics_ShouldLiveInInfrastructurePipelineNamespace()
    {
        var type = typeof(Urbanova.Infrastructure.Pipeline.PipelineRequestJson);

        type.Assembly.Should().BeSameAs(typeof(Urbanova.Infrastructure.Pipeline.PipelineResponseJson).Assembly);
        type.Namespace.Should().Be("Urbanova.Infrastructure.Pipeline");
        type.IsAbstract.Should().BeTrue("the request JSON mechanics are a static helper, never an instance to register");
        type.IsSealed.Should().BeTrue();
    }

    [Fact]
    public void PipelineRequestModels_ShouldExposeExactlyTheClosedContractMembers()
    {
        string[] ExpectedMembers() =>
        [
            "AnalysisMonth",
            "AnalysisYear",
            "ClipToBoundary",
            "DataConfidenceOverride",
            "GridResolutionM",
            "SiteGeoJson",
        ];

        typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisRequest)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .Should().Equal(ExpectedMembers(), "the scientific request is closed: no project, job, hash or schema field exists");

        typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisEffectiveRequest)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .Should().Equal(ExpectedMembers());
    }

    [Fact]
    public void PipelineRequestModels_ShouldNotDeclareAJsonExtensionDataBag()
    {
        foreach (var type in new[]
        {
            typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisRequest),
            typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisEffectiveRequest),
        })
        {
            type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Should().NotContain(property =>
                    property.GetCustomAttribute<System.Text.Json.Serialization.JsonExtensionDataAttribute>() != null,
                    "unknown root members are rejected, never captured");
        }
    }

    [Fact]
    public void Domain_ShouldNotDeclarePipelineRequestContractTypes()
    {
        var domain = typeof(Urbanova.Domain.Entities.Project).Assembly;

        var requestTypes = domain.GetTypes()
            .Where(type => type.Name.Contains("PipelineRequest", StringComparison.Ordinal)
                || type.Name.Contains("PipelineAnalysisRequest", StringComparison.Ordinal))
            .Select(type => type.FullName ?? type.Name)
            .ToArray();

        requestTypes.Should().BeEmpty(
            "the request contract and its validation belong to Application/Infrastructure");
    }

    [Fact]
    public void AnalysisJobContracts_ShouldLiveInApplicationAnalysisJobsNamespace()
    {
        var applicationAssembly = typeof(Urbanova.Application.Placeholder).Assembly;

        var contractTypes = new[]
        {
            typeof(Urbanova.Application.AnalysisJobs.IAnalysisJobQueryService),
            typeof(Urbanova.Application.AnalysisJobs.AnalysisJobException),
            typeof(Urbanova.Application.AnalysisJobs.AnalysisJobErrorCodes),
            typeof(Urbanova.Application.AnalysisJobs.AnalysisJobStatusMapper),
            typeof(Urbanova.Application.AnalysisJobs.AnalysisJobStatusResponse),
            typeof(Urbanova.Application.AnalysisJobs.ValidatedAnalysisResultContent),
            typeof(Urbanova.Application.AnalysisJobs.AnalysisJobRequestHasher),
            typeof(Urbanova.Application.AnalysisJobs.AnalysisJobSubmissionRequest),
            typeof(Urbanova.Application.AnalysisJobs.AnalysisJobSubmissionResult),
            typeof(Urbanova.Application.AnalysisJobs.AnalysisJobSubmissionResponse),
            typeof(Urbanova.Application.AnalysisJobs.IAnalysisJobSubmissionService),
            typeof(Urbanova.Application.AnalysisJobs.IAnalysisJobLeaseService),
            typeof(Urbanova.Application.AnalysisJobs.ClaimedAnalysisJob),
        };

        contractTypes.Should().OnlyContain(t =>
            t.Assembly == applicationAssembly
            && t.Namespace == "Urbanova.Application.AnalysisJobs");
    }

    [Fact]
    public void AnalysisJobQuerySurface_ShouldExposeExactlyTheThreeReadOnlyOperations()
    {
        var methods = typeof(Urbanova.Application.AnalysisJobs.IAnalysisJobQueryService)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .OrderBy(method => method.Name, StringComparer.Ordinal)
            .ToArray();

        string[] expectedSignatures =
        [
            "EnsureProjectOwnedAsync(Guid, Guid, CancellationToken)",
            "GetResultAsync(Guid, Guid, CancellationToken)",
            "GetStatusAsync(Guid, Guid, CancellationToken)",
        ];

        methods.Select(Signature).Should().Equal(
            expectedSignatures,
            "the query surface is exactly project-context, status and result — nothing else");

        methods.Select(method => method.ReturnType).Should().OnlyContain(returnType =>
            returnType == typeof(Task)
            || returnType == typeof(Task<Urbanova.Application.AnalysisJobs.AnalysisJobStatusResponse>)
            || returnType == typeof(Task<Urbanova.Application.AnalysisJobs.ValidatedAnalysisResultContent>));

        string[] writeLikeVerbs =
        [
            "Create", "Add", "Save", "Update", "Delete", "Remove", "Enqueue", "Schedule",
            "Cancel", "Complete", "Fail", "Start", "Retry", "Insert", "Persist", "Publish",
        ];

        methods.Select(method => method.Name).Should().NotContain(name =>
            writeLikeVerbs.Any(verb => name.StartsWith(verb, StringComparison.Ordinal)),
            "no write-like operation may appear on the read-only query path");
    }

    [Fact]
    public void AnalysisJobContracts_ShouldNotReferencePersistenceTransportOrApiAssemblies()
    {
        var applicationAssembly = typeof(Urbanova.Application.Placeholder).Assembly;

        var offenders = applicationAssembly.GetTypes()
            .Where(type => type.Namespace == "Urbanova.Application.AnalysisJobs")
            .Where(type => DeclaredMemberTypes(type).Any(memberType =>
                DependsOnAssembly(memberType, "Microsoft.EntityFrameworkCore")
                || DependsOnAspNetCoreAssembly(memberType)
                || DependsOnAssembly(memberType, "Urbanova.Infrastructure")
                || DependsOnAssembly(memberType, "Urbanova.Api")))
            .Select(type => type.FullName ?? type.Name)
            .ToArray();

        offenders.Should().BeEmpty(
            "EF Core, ASP.NET Core, Infrastructure and Api are outer layers; the query surface stays plain contracts");
    }

    [Fact]
    public void AnalysisJobsInfrastructure_ShouldContainOnlyTheReviewedWorkerFoundationTypes()
    {
        var infrastructureAssembly = typeof(Urbanova.Infrastructure.AnalysisJobs.AnalysisJobQueryService).Assembly;

        var typeNames = infrastructureAssembly.GetTypes()
            .Where(type => type.Namespace == "Urbanova.Infrastructure.AnalysisJobs")
            .Where(type => !type.IsNested)
            .Where(type => !type.IsDefined(
                typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false))
            .Select(type => type.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        string[] expectedTypeNames =
        [
            "AnalysisJobQueryService",
            "AnalysisJobSubmissionService",
            "AnalysisJobWorker",
            "AnalysisResultIntegrityVerifier",
            "AnalysisWorkerDependencyInjection",
            "AnalysisWorkerOptions",
            "AnalysisWorkerOptionsValidator",
            "SqlServerAnalysisJobLeaseService",
        ];

        typeNames.Should().Equal(
            expectedTypeNames,
            "the foundation adds only lease coordination and its guarded hosted worker; no executor, scheduler, pipeline adapter or queue");
    }

    [Fact]
    public void AnalysisJobLeaseSurface_ShouldExposeExactlyClaimRenewAndRelease()
    {
        var methods = typeof(Urbanova.Application.AnalysisJobs.IAnalysisJobLeaseService)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .OrderBy(method => method.Name, StringComparer.Ordinal)
            .ToArray();

        methods.Select(Signature).Should().Equal(
            [
                "ClaimAsync(Guid, Int32, Int32, CancellationToken)",
                "ReleaseAsync(Guid, Guid, Int32, CancellationToken)",
                "RenewAsync(Guid, Guid, Int32, Int32, CancellationToken)",
            ],
            "the lease port exposes coordination only: no executor, result writer or terminal transition");
    }

    [Fact]
    public void AnalysisJobSubmissionSurface_ShouldExposeExactlyTheSingleSubmitOperation()
    {
        var methods = typeof(Urbanova.Application.AnalysisJobs.IAnalysisJobSubmissionService)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance);

        methods.Select(Signature).Should().Equal(
            ["SubmitAsync(AnalysisJobSubmissionRequest, CancellationToken)"],
            "the write port only creates-or-reuses a queued job; execution, leasing, retries and cancellation stay out");

        var responseProperties = typeof(Urbanova.Application.AnalysisJobs.AnalysisJobSubmissionResponse)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.GetCustomAttribute<System.Text.Json.Serialization.JsonPropertyNameAttribute>()?.Name)
            .ToArray();

        responseProperties.Should().HaveCount(4, "the 202 body is a closed four-field contract")
            .And.BeEquivalentTo("job_id", "status", "status_url", "result_url");
    }

    [Fact]
    public void ApiAnalysisHelpers_ShouldLiveInTheApiAnalysisNamespace()
    {
        var apiAssembly = typeof(Urbanova.Api.Controllers.PipelineAnalysisController).Assembly;

        var helperTypes = new[]
        {
            typeof(Urbanova.Api.Analysis.ProjectIdHeader),
            typeof(Urbanova.Api.Analysis.AnalysisRequestBodyReader),
            typeof(Urbanova.Api.Analysis.PipelineRequestProblemMapper),
            typeof(Urbanova.Api.Analysis.AnalysisProblemDetails),
            typeof(Urbanova.Api.Analysis.AnalysisRateLimitPartition),
        };

        helperTypes.Should().OnlyContain(t =>
            t.Assembly == apiAssembly
            && t.Namespace == "Urbanova.Api.Analysis");
    }

    [Fact]
    public void PipelineAnalysisController_ShouldExposeExactlyTheThreeContractRoutes()
    {
        var controller = typeof(Urbanova.Api.Controllers.PipelineAnalysisController);

        controller.IsSealed.Should().BeTrue();
        controller.GetCustomAttribute<Microsoft.AspNetCore.Mvc.RouteAttribute>()!.Template
            .Should().Be("api/v1/analysis");
        controller.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>()
            .Should().NotBeNull("every public analysis endpoint requires authentication");

        var httpActions = controller
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.GetCustomAttribute<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>() != null)
            .ToArray();

        string[] expectedActions =
        [
            "GetResult(Guid, CancellationToken)",
            "GetStatus(Guid, CancellationToken)",
            "Run(CancellationToken)",
        ];

        httpActions.Select(Signature).OrderBy(signature => signature, StringComparer.Ordinal)
            .Should().Equal(
                expectedActions,
                "the controller exposes the three contract operations and nothing else");

        var run = controller.GetMethod("Run")!;
        run.GetCustomAttribute<Microsoft.AspNetCore.Mvc.HttpPostAttribute>()!.Template.Should().Be("run");
        run.GetCustomAttribute<Microsoft.AspNetCore.Mvc.RouteAttribute>().Should().BeNull(
            "only the exact POST api/v1/analysis/run route may exist");

        var requestSizeLimit = run.GetCustomAttribute<Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute>()!;
        var sizeLimits = requestSizeLimit
            .GetType()
            .GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(field => field.FieldType == typeof(long) || field.FieldType == typeof(long?))
            .Select(field => field.GetValue(requestSizeLimit))
            .Where(value => value is not null)
            .Select(value => Convert.ToInt64(value))
            .ToArray();

        long[] expectedSizeLimit = [PipelineRequestLimits.MaxRequestBodyBytes];

        sizeLimits.Should().Equal(
            expectedSizeLimit,
            "the run action keeps the 4 MiB request-size limit as defense in depth");

        run.GetCustomAttribute<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()!
            .PolicyName.Should().Be("analysis-run",
                "the run endpoint is limited by exactly the named analysis-run policy");

        var status = controller.GetMethod("GetStatus")!;
        status.GetCustomAttribute<Microsoft.AspNetCore.Mvc.HttpGetAttribute>()!.Template
            .Should().Be("status/{job_id:guid}");
        status.GetParameters()[0].GetCustomAttribute<Microsoft.AspNetCore.Mvc.FromRouteAttribute>()!
            .Name.Should().Be("job_id", "the contract route placeholder is exactly {job_id}");

        var result = controller.GetMethod("GetResult")!;
        result.GetCustomAttribute<Microsoft.AspNetCore.Mvc.HttpGetAttribute>()!.Template
            .Should().Be("result/{job_id:guid}");
        result.GetParameters()[0].GetCustomAttribute<Microsoft.AspNetCore.Mvc.FromRouteAttribute>()!
            .Name.Should().Be("job_id", "the contract route placeholder is exactly {job_id}");
    }

    [Fact]
    public void LegacyAnalysisController_ShouldKeepItsOwnUnchangedRoutes()
    {
        var legacy = typeof(Urbanova.Api.Controllers.AnalysisController);

        legacy.GetCustomAttribute<Microsoft.AspNetCore.Mvc.RouteAttribute>()!.Template.Should().Be("api");

        var legacyTemplates = legacy
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.GetCustomAttribute<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>() != null)
            .Select(method =>
                $"{method.GetCustomAttribute<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>()!.Template}")
            .ToArray();

        string[] expectedTemplates =
        [
            "projects/{projectId:guid}/analysis",
            "analysis/{runId:guid}",
        ];

        legacyTemplates.Should().BeEquivalentTo(
            expectedTemplates,
            "the legacy HeatV01 controller must not be co-opted by the new public analysis routes");

        typeof(Urbanova.Api.Controllers.PipelineAnalysisController)
            .Should().NotBeSameAs(legacy, "the public analysis endpoints are a separate controller");
    }

    [Fact]
    public void PipelineResponseJson_ShouldSerializeWithTheSharedStrictOptionsOnly()
    {
        var methods = typeof(Urbanova.Infrastructure.Pipeline.PipelineResponseJson)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);

        methods.Select(Signature).Should().Contain(
            "SerializeToUtf8Bytes(PipelineAnalysisResponse)",
            "the result endpoint serves validated payloads through this exact helper");

        methods.Select(Signature).Should().NotContain(signature =>
            signature.Contains("JsonSerializerOptions", StringComparison.Ordinal),
            "the strict options instance is never caller-supplied: every payload uses the single shared policy");
    }

    // --- PR #1: registration profile alignment guards ---

    [Fact]
    public void AuthRegistrationContracts_ShouldExposeOnlyTheReviewedFields()
    {
        typeof(Urbanova.Application.Auth.RegisterWithCompanyRequest)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .Should().BeEquivalentTo(
                "FullName", "Email", "Password", "ConfirmPassword", "PhoneNumber", "Role", "LinkedIn", "Company");

        typeof(Urbanova.Application.Auth.AuthResponse)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .Should().BeEquivalentTo(
                "AccessToken", "RefreshToken", "ExpiresAtUtc", "UserId", "Email", "Company");

        typeof(Urbanova.Application.Auth.CurrentUserResponse)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .Should().BeEquivalentTo(
                "UserId", "Email", "DisplayName", "Company", "Role", "PhoneNumber", "LinkedIn");
    }

    [Fact]
    public void AuthCredentialAndProfileSecrets_ShouldNeverBePersistedOrReturned()
    {
        typeof(Urbanova.Domain.Entities.User).GetProperty("ConfirmPassword").Should().BeNull();
        typeof(Urbanova.Domain.Entities.User).GetProperty("Password").Should().BeNull();
        typeof(Urbanova.Infrastructure.Persistence.UrbanovaIdentityUser)
            .GetProperty("ConfirmPassword").Should().BeNull();
        typeof(Urbanova.Infrastructure.Persistence.UrbanovaIdentityUser)
            .GetProperty("LinkedInUrl").Should().BeNull(
                "the LinkedIn profile is domain profile data, never an Identity credential");
        typeof(Urbanova.Application.Auth.AuthResponse).GetProperty("ConfirmPassword").Should().BeNull();
        typeof(Urbanova.Application.Auth.CurrentUserResponse).GetProperty("ConfirmPassword").Should().BeNull();
    }

    [Fact]
    public void LinkedInUrl_ShouldExistOnlyOnTheDomainUser()
    {
        var declaringTypes = new[]
            {
                typeof(Urbanova.Domain.Entities.User).Assembly,
                typeof(Urbanova.Application.Placeholder).Assembly,
                typeof(Urbanova.Infrastructure.Persistence.AppDbContext).Assembly,
                typeof(Urbanova.Api.Controllers.AuthController).Assembly,
            }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => !type.IsDefined(
                typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false))
            .Where(type => !type.Name.StartsWith('<'))
            .Where(type => type.GetProperty("LinkedInUrl", BindingFlags.Public | BindingFlags.Instance) is not null)
            .Select(type => type.FullName)
            .ToArray();

        declaringTypes.Should().Equal("Urbanova.Domain.Entities.User");
    }

    [Fact]
    public void CurrentUserResponse_ShouldExposeLinkedInOnlyAsThePublicJsonName()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(
            new Urbanova.Application.Auth.CurrentUserResponse(
                Guid.NewGuid(), "ada@example.com", "Ada", null, "Site Engineer", null,
                "https://www.linkedin.com/in/ana-silva"),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));

        json.Should().Contain("\"linkedIn\":\"https://www.linkedin.com/in/ana-silva\"");
        json.Should().NotContain("LinkedInUrl");
        json.Should().NotContain("confirmPassword");
    }

    [Fact]
    public void AuthScopeCreep_ShouldNotHaveIntroducedSsoMfaOrBillingTypes()
    {
        string[] forbiddenFragments =
        [
            "OneTimeCode", "ExternalLogin", "Sso", "SingleSignOn", "Saml", "Oidc",
            "Mfa", "MultiFactor", "TwoFactor",
            "Billing", "Payment",
        ];

        var offenders = new[]
            {
                typeof(Urbanova.Domain.Entities.User).Assembly,
                typeof(Urbanova.Application.Placeholder).Assembly,
                typeof(Urbanova.Infrastructure.Persistence.AppDbContext).Assembly,
                typeof(Urbanova.Api.Controllers.AuthController).Assembly,
            }
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => !type.IsNested)
            .Where(type => !type.IsDefined(
                typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false))
            .Where(type => forbiddenFragments.Any(fragment => ContainsWord(type.Name, fragment)))
            .Select(type => type.FullName ?? type.Name)
            .ToArray();

        // Module 1 intentionally adds logout/session revocation, subscription plans and
        // entitlement separation (plus password recovery). SSO/MFA/external identity and
        // billing/payment remain out of scope.
        offenders.Should().BeEmpty(
            "Module 1 adds sessions, plans and entitlements only — no SSO, MFA, external identity or billing type may appear");
    }

    /// <summary>
    /// Matches a forbidden PascalCase word without false positives from ordinary words such as
    /// "Processor" (contains "sso") or "ProblemFactory" (contains "mfa"). A candidate word must
    /// begin at a capital letter (or a non-alphanumeric boundary) and end at a capital letter or
    /// the end of the name, so SsoProvider/MfaService still fail while unrelated names pass.
    /// </summary>
    private static bool ContainsWord(string name, string word)
    {
        for (var index = name.IndexOf(word, StringComparison.OrdinalIgnoreCase);
             index >= 0;
             index = name.IndexOf(word, index + 1, StringComparison.OrdinalIgnoreCase))
        {
            var startsWord = index == 0
                             || char.IsUpper(name[index])
                             || !char.IsLetterOrDigit(name[index - 1]);
            var after = index + word.Length;
            var endsWord = after == name.Length
                           || char.IsUpper(name[after])
                           || !char.IsLetterOrDigit(name[after]);
            if (startsWord && endsWord)
                return true;
        }
        return false;
    }

    [Fact]
    public void SsoProviderAuthenticationPackages_ShouldNotBeReferenced()
    {
        var offenders = new[]
            {
                typeof(Urbanova.Api.Controllers.AuthController).Assembly,
                typeof(Urbanova.Infrastructure.Persistence.AppDbContext).Assembly,
            }
            .SelectMany(assembly => assembly.GetReferencedAssemblies())
            .Select(assembly => assembly.Name ?? string.Empty)
            .Distinct(StringComparer.Ordinal)
            .Where(name => name.Contains("Google", StringComparison.OrdinalIgnoreCase)
                || name.Contains("OpenIdConnect", StringComparison.OrdinalIgnoreCase)
                || name.Contains("OAuth", StringComparison.OrdinalIgnoreCase)
                || name.Contains("LinkedIn", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        offenders.Should().BeEmpty("PR #1 adds no external identity provider package");
    }

    [Fact]
    public void AuthController_ShouldExposeExactlyTheApprovedRoutes()
    {
        var controller = typeof(Urbanova.Api.Controllers.AuthController);
        controller.GetCustomAttribute<Microsoft.AspNetCore.Mvc.RouteAttribute>()!.Template
            .Should().Be("api/auth");

        var routes = controller
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .SelectMany(method => method
                .GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>()
                .Select(attribute => $"{attribute.HttpMethods.Single()} {attribute.Template}"))
            .OrderBy(route => route, StringComparer.Ordinal)
            .ToArray();

        routes.Should().Equal(
            new[]
            {
                "GET me",
                "POST forgot-password",
                "POST google",
                "POST login",
                "POST refresh",
                "POST register",
                "POST register-with-company",
                "POST resend-verification",
                "POST reset-password",
                "POST verify-email",
                "POST verify-email/otp",
            },
            "every existing Auth route stays present and PR3 adds only forgot/reset-password");
    }

    [Fact]
    public void GoogleAuth_NoV1Alias_NoSecret_NoCredentialFallback()
    {
        var controller = typeof(Urbanova.Api.Controllers.AuthController);
        var google = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Single(m => m.Name == "GoogleLogin");

        // Single canonical route; NO /api/v1/auth/google alias.
        google.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>()
            .SelectMany(a => a.Template is null ? Array.Empty<string>() : new[] { a.Template }).Should().BeEquivalentTo(["google"]);
        controller.GetCustomAttribute<Microsoft.AspNetCore.Mvc.RouteAttribute>()!.Template.Should().Be("api/auth");
        google.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>()
            .SelectMany(a => a.Template is null ? Array.Empty<string>() : new[] { a.Template }).Should().NotContain(t => t!.Contains("v1", StringComparison.OrdinalIgnoreCase));
        google.GetCustomAttribute<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>().Should().NotBeNull();
        google.GetCustomAttributes<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()
            .Should().ContainSingle(a => a.PolicyName == "auth-login");
        google.GetCustomAttributes<Microsoft.AspNetCore.Mvc.TypeFilterAttribute>()
            .Should().ContainSingle(a => a.ImplementationType == typeof(Urbanova.Api.Validation.AuthValidationEnvelopeFilter));

        // Google request carries ONLY IdToken; no tenant/organization/role/admin field.
        typeof(Urbanova.Application.Auth.GoogleLoginRequest).GetProperties()
            .Select(p => p.Name).Should().BeEquivalentTo("IdToken");

        // GoogleAuthOptions exposes NO secret + reads NO Jwt/AiEngine credential keys.
        var optProps = typeof(Urbanova.Infrastructure.Auth.GoogleAuthOptions).GetProperties().Select(p => p.Name).ToArray();
        optProps.Should().NotContain(n => n.Contains("Secret", StringComparison.OrdinalIgnoreCase));
        optProps.Should().NotContain("ClientSecret");

        var verifierSource = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Urbanova.Infrastructure", "Auth", "GoogleIdTokenVerifier.cs"));
        var optionsSource = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Urbanova.Infrastructure", "Auth", "GoogleAuthOptions.cs"));
        var combined = StripComments(verifierSource + "\n" + optionsSource);
        foreach (var forbidden in new[] { "Jwt:Key", "Jwt__Key", "BridgeKey", "ServiceKey", "OtpHashKey", "ClientSecret", "AiEngine:BridgeKey", "AiEngineService:ServiceKey" })
            combined.Should().NotContain(forbidden, "Google verification must not fall back to other credentials");

        // Google Sign-In talks only to .NET; no Python.
        var authServiceSource = File.ReadAllText(Path.Combine(SourceRoot(), "src", "Urbanova.Infrastructure", "Auth", "AuthService.cs"));
        StripComments(authServiceSource).ToLowerInvariant().Should().NotContain("python");
    }

    private static string StripComments(string src) =>
        string.Join("\n", src.Split('\n').Where(l => { var t = l.TrimStart(); return !t.StartsWith("//") && !t.StartsWith("*"); }));

    private static string SourceRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Urbanova.Infrastructure")))
            dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("could not locate backend source root");
    }

    [Fact]
    public void AuthOtpContracts_ShouldExposeOnlyTheApprovedFields()
    {
        static string[] Properties(Type type) => type.GetProperties()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Properties(typeof(Urbanova.Application.Auth.VerifyEmailOtpRequest))
            .Should().Equal("Code", "Email");
        Properties(typeof(Urbanova.Application.Auth.ResendVerificationRequest))
            .Should().Equal("Email");

        // Responses may carry the approved message only — never the raw code, hash or tokens.
        Properties(typeof(Urbanova.Application.Auth.VerifyEmailResponse))
            .Should().Equal("Message");
        Properties(typeof(Urbanova.Application.Auth.ResendVerificationResponse))
            .Should().Equal("Message");
    }

    [Fact]
    public void AuthPasswordResetContracts_ShouldExposeOnlyTheApprovedFields()
    {
        static string[] Properties(Type type) => type.GetProperties()
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Properties(typeof(Urbanova.Application.Auth.ForgotPasswordRequest))
            .Should().Equal("Email");
        Properties(typeof(Urbanova.Application.Auth.ResetPasswordRequest))
            .Should().Equal("ConfirmPassword", "NewPassword", "Token");

        // Responses may carry the approved message only — never a token, hash, email or password.
        Properties(typeof(Urbanova.Application.Auth.ForgotPasswordResponse))
            .Should().Equal("Message");
        Properties(typeof(Urbanova.Application.Auth.ResetPasswordResponse))
            .Should().Equal("Message");

        // The dedicated reset row stores a hash only; no plaintext token or password field.
        var resetEntity = typeof(Urbanova.Domain.Entities.PasswordResetToken);
        resetEntity.GetProperty("Token").Should().BeNull();
        resetEntity.GetProperty("Password").Should().BeNull();
        resetEntity.GetProperty("TokenHash").Should().NotBeNull();
    }

    private static string Signature(MethodInfo method) =>
        $"{method.Name}({string.Join(", ", method.GetParameters().Select(parameter => parameter.ParameterType.Name))})";

    private static IEnumerable<Type> DeclaredMemberTypes(Type type)
    {
        const BindingFlags Declared =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (var property in type.GetProperties(Declared))
        {
            yield return property.PropertyType;
        }

        foreach (var field in type.GetFields(Declared))
        {
            yield return field.FieldType;
        }

        foreach (var @event in type.GetEvents(Declared))
        {
            if (@event.EventHandlerType is { } handlerType)
            {
                yield return handlerType;
            }
        }

        foreach (var method in type.GetMethods(Declared))
        {
            yield return method.ReturnType;
            foreach (var parameter in method.GetParameters())
            {
                yield return parameter.ParameterType;
            }
        }

        foreach (var constructor in type.GetConstructors(Declared))
        {
            foreach (var parameter in constructor.GetParameters())
            {
                yield return parameter.ParameterType;
            }
        }
    }

    private static bool DependsOnAspNetCoreAssembly(Type type)
    {
        if ((type.Assembly.GetName().Name ?? string.Empty)
            .StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal))
        {
            return true;
        }

        if (type.HasElementType && type.GetElementType() is { } elementType
            && DependsOnAspNetCoreAssembly(elementType))
        {
            return true;
        }

        return type.IsGenericType
            && type.GetGenericArguments().Any(DependsOnAspNetCoreAssembly);
    }

    private static bool DependsOnAssembly(Type type, string assemblyName)
    {
        if (string.Equals(type.Assembly.GetName().Name, assemblyName, StringComparison.Ordinal))
        {
            return true;
        }

        if (type.HasElementType && type.GetElementType() is { } elementType
            && DependsOnAssembly(elementType, assemblyName))
        {
            return true;
        }

        return type.IsGenericType
            && type.GetGenericArguments().Any(argument => DependsOnAssembly(argument, assemblyName));
    }
}
