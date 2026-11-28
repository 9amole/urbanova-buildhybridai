using System.Net;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>In-memory <see cref="HttpMessageHandler"/>; records calls; never touches network. No production mock scenario.</summary>
internal sealed class RecordingHandler : HttpMessageHandler
{
    public int CallCount { get; private set; }
    public HttpRequestMessage? LastRequest { get; private set; }
    public byte[]? LastBody { get; private set; }
    public List<HttpRequestMessage> Requests { get; } = [];

    public Func<HttpRequestMessage, byte[], CancellationToken, Task<HttpResponseMessage>> Respond { get; set; }
        = (_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
        });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;
        LastRequest = request;
        Requests.Add(request);
        if (request.Content is not null)
        {
            LastBody = await request.Content.ReadAsByteArrayAsync(cancellationToken);
        }

        return await Respond(request, LastBody ?? [], cancellationToken);
    }
}
