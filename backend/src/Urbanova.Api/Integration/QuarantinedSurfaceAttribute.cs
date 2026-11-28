namespace Urbanova.Api.Integration;

/// <summary>
/// Marks a controller or action as belonging to an integration surface that PR-1A quarantines.
/// <see cref="QuarantineMiddleware"/> returns 404 for the whole surface unless the corresponding
/// <see cref="IntegrationSurfaceOptions"/> switch is explicitly enabled. An unknown surface name
/// is treated as disabled (fail closed).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class QuarantinedSurfaceAttribute(string surface) : Attribute
{
    public string Surface { get; } = surface;
}

/// <summary>The quarantined surface names understood by the quarantine boundary.</summary>
public static class IntegrationSurfaces
{
    /// <summary>Raw pass-through proxy to the deployed AI engine (<c>api/ai</c>).</summary>
    public const string RawAiProxy = "RawAiProxy";

    /// <summary>Anonymous Detective proxy (<c>api/detective</c>).</summary>
    public const string Detective = "Detective";

    /// <summary>Legacy workflow bridge: <c>workflow-public</c>, <c>workflow-ui</c> and the generic proxy.</summary>
    public const string LegacyWorkflowBridge = "LegacyWorkflowBridge";
}
