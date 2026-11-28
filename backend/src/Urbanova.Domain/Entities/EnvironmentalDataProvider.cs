using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Provider-neutral source registry entry (Module 4 BR 02, Phase 1 P0 provider registry).
/// Represents source identity and source type only. No provider is seeded, and no field claims
/// that a provider is approved, configured, connected or operational: those lifecycle
/// semantics remain open (OD-SCI-005). Credentials, endpoints, adapters and scheduling are
/// explicitly out of scope.
/// </summary>
public sealed class EnvironmentalDataProvider : EntityBase
{
    /// <summary>Stable internal registry key (never an external credential or endpoint).</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Source identity as published or otherwise recorded by the owner.</summary>
    public string Name { get; set; } = string.Empty;

    public EnvironmentalProviderType ProviderType { get; set; } = EnvironmentalProviderType.Unknown;

    public string? Description { get; set; }
}
