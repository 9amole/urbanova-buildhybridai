namespace Urbanova.Api.Workflow;

// Adapt copies of the deployed UI in transit; no change to the deployed AI application.
internal static class WorkflowWebAssets
{
    public static string Adapt(string asset, string source)
    {
        if (asset == "index.html")
        {
            if (!source.Contains("<script src=\"app.js")) throw new InvalidOperationException();
            return source.Replace("<script src=\"app.js", "<script src=\"embedded.js\"></script><script src=\"app.js");
        }
        if (asset != "app.js") return source;
        const string token = "token: sessionStorage.getItem(\"urbanova_token\")";
        const string api = "async function api(path, opts = {}) {";
        const string session = "function renderSession() {";
        if (!source.Contains(token) || !source.Contains(api) || !source.Contains(session))
            throw new InvalidOperationException();
        const string boundaryInput = "<input id=\"np-boundary\" type=\"file\" accept=\".geojson,.json,application/geo+json\">";
        source = source.Replace(boundaryInput, boundaryInput +
            "<label for=\"np-boundary-text\">Or paste the site boundary GeoJSON</label><textarea id=\"np-boundary-text\" rows=\"5\"></textarea>")
            .Replace("const text = await readFileText(document.getElementById(\"np-boundary\"));",
                "const text = document.getElementById('np-boundary-text')?.value.trim() || await readFileText(document.getElementById(\"np-boundary\"));");
        return source.Replace(token, "token: embeddedWorkflow ? 'dashboard-session' : sessionStorage.getItem(\"urbanova_token\")")
            .Replace(api, api + "\n  if (embeddedWorkflow) return workflowRequest(path, opts);")
            .Replace(session, session + "\n  if (embeddedWorkflow) { document.getElementById('session').textContent = ''; return; }");
    }
}
