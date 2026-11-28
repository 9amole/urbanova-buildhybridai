namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Server-selected execution mode for the Python analysis pipeline. This is a Backend-owned
/// setting (<see cref="AiPipelineOptions.Mode"/>), never part of the public analysis request.
/// <para>
/// <see cref="Proxy"/> selects the proxy-only path (OSM/PVGIS, no satellite COG pixels, no
/// Earthdata/Copernicus credentials required). <see cref="Satellite"/> selects the full satellite
/// pixel path. The mode maps to the Python runner's separate <c>include_satellite_pixels</c>
/// argument; it is deliberately not a member of the public or Python request body.
/// </para>
/// </summary>
public enum AiPipelineMode
{
    /// <summary>Proxy-only analysis: no satellite COG pixel extraction.</summary>
    Proxy = 0,

    /// <summary>Full analysis including satellite COG pixel extraction.</summary>
    Satellite = 1,
}
