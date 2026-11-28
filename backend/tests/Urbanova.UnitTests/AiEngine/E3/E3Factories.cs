using Urbanova.Application.AiEngine.Contract2;

namespace Urbanova.UnitTests.AiEngine.E3;

internal static class E3Factories
{
    public static AiAnalyseEnvelope MinimalEnvelope(string requestId, string tenant = E3TestSupport.Tenant, string jobId = E3TestSupport.SampleSiteJob)
    {
        return new AiAnalyseEnvelope
        {
            JobId = jobId.ToLowerInvariant(),
            TenantId = tenant,
            OutputPrefix = $"tenants/{tenant}/jobs/{jobId.ToLowerInvariant()}",
            Request = new AiContractAnalysisRequest
            {
                ContractVersion = AiContract2.ContractVersion,
                RequestId = requestId,
                Site = new AiContractSite { Latitude = 30.1, Longitude = 31.8 },
                Objectives = [AiContractObjective.MainConcerns],
                Designs = [],
                Rules = new AiContractRules(),
                Rates = [],
            },
        };
    }

    public static string MinimalResponseJson(string requestId, string jobId = E3TestSupport.SampleSiteJob)
    {
        // minimal valid AnalyseResponse; trailing content controlled by caller for size tests
        return $$"""
        {
          "job_id": "{{jobId.ToLowerInvariant()}}",
          "contract_version": "2.0",
          "result": {
            "contract_version": "2.0",
            "engine_version": "1.1.0",
            "analysis_version": "p1-methods-test",
            "request_id": "{{requestId}}",
            "input_fingerprint": "0123456789abcdef",
            "generated_at": "2026-11-24T12:04:03+00:00",
            "usage_context": "non_commercial_evaluation",
            "status": "succeeded",
            "designs": [],
            "datasets": [],
            "provider_requests": [],
            "comparison": null,
            "warnings": [],
            "limitations": []
          },
          "files": [],
          "timings": { "total_s": 1.0, "modules": {} }
        }
        """;
    }
}
