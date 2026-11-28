using System.Net;
using System.Text;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>
/// TEST-ONLY official-mock scenario mechanism (mirrors upstream mock.py X-Mock-Scenario). Lives ONLY in the test
/// assembly; never registered in production DI; never configurable from application settings; never a public API;
/// production client never sends X-Mock-Scenario. Injects the scenario header onto the outgoing test request and
/// emulates canned responses. Scenarios: error_422 | error_503 | error_504 | slow (slow = delay then normal answer).
/// </summary>
internal sealed class OfficialMockScenarioHandler : HttpMessageHandler
{
    public const string ScenarioHeader = "X-Mock-Scenario";
    private readonly HttpMessageHandler _inner;
    private readonly string _scenario;
    private readonly string _successBody;
    private readonly TimeSpan _slowDelay;

    public int CallCount { get; private set; }
    public bool SawScenarioHeaderOnRequest { get; private set; }

    public OfficialMockScenarioHandler(HttpMessageHandler inner, string scenario, string successBody, TimeSpan? slowDelay = null)
    {
        _inner = inner;
        _scenario = scenario;
        _successBody = successBody;
        _slowDelay = slowDelay ?? TimeSpan.FromSeconds(5); // upstream SLOW_S = 5.0
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;
        // test-only injection (production client never adds this header itself)
        request.Headers.Remove(ScenarioHeader);
        request.Headers.TryAddWithoutValidation(ScenarioHeader, _scenario);
        SawScenarioHeaderOnRequest = true;

        switch (_scenario)
        {
            case "error_422":
                return Error(HttpStatusCode.UnprocessableEntity, "invalid_request", "The request is not valid.", retryable: false);
            case "error_503":
                // official mock error_503 -> busy (mock-only at baseline); upstream RETRY_AFTER_S busy=30
                return Error(HttpStatusCode.ServiceUnavailable, "busy", "The engine is running its maximum number of analyses; retry after Retry-After seconds.", retryable: true, retryAfter: "30");
            case "error_504":
                // official mock error_504 -> deadline (mock-only at baseline); upstream RETRY_AFTER_S deadline=60
                return Error(HttpStatusCode.GatewayTimeout, "deadline", "The analysis did not finish within the 14-minute deadline and was stopped.", retryable: true, retryAfter: "60");
            case "slow":
                await Task.Delay(_slowDelay, cancellationToken);
                break; // then normal answer
            default:
                // unknown scenario: upstream would 422; production never sends any scenario
                return Error(HttpStatusCode.UnprocessableEntity, "invalid_request", $"Unknown X-Mock-Scenario '{_scenario}'.", retryable: false);
        }

        // emulate official mock success answer via inner transport (pinned success body)
        var success = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(_successBody)),
        };
        success.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        success.Headers.TryAddWithoutValidation("X-Mock", "true");
        return success;
    }

    private static HttpResponseMessage Error(HttpStatusCode status, string code, string message, bool retryable, string? retryAfter = null)
    {
        var body = "{\"error\":{\"code\":\"" + code + "\",\"message\":\"" + message + "\",\"details\":[],\"request_id\":null,\"retryable\":" + (retryable ? "true" : "false") + "}}";
        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)) };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        if (retryAfter is not null)
        {
            response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
        }

        return response;
    }
}
