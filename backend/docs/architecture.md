# Architecture (Phase 1 — locked)

Clean Architecture, dependency rule: `Api → Application → Domain ← Infrastructure`.

```text
HTTP Request
  → Controller (DTO validation only)
  → Application service / use case
  → Domain logic + business rules
  → Infrastructure (EF Core / storage / engines)
  → DTO + ProblemDetails response
```

- Controllers never contain business logic and never return EF entities (DTOs only, from Phase 4).
- Errors: `ExceptionHandlingMiddleware` → RFC 7807 `ProblemDetails { code, traceId }`.
  Domain codes (`UNSUPPORTED_FORMAT`, `GEOMETRY_EXTRACTION_FAILED`, `ANALYSIS_FAILED`,
  `NO_EVIDENCE`, `COST_UNAVAILABLE`) are mapped here from Phase 5+.
- Config: everything unresolved lives in `IOptions<T>` (`HeatAnalysis`, `Classification`,
  `FileStorage`, `ArtifactStorage`, `PriceCatalog`, `Reporting`, `Jwt`) — see `assumptions.md`.
- Storage split (B5): binary artifact content lives behind `IObjectStorageProvider` (local
  filesystem today, S3-compatible scaffolding later); .NET owns artifact metadata, references,
  authorization, retention and audit hooks. See `B5_STORAGE_ABSTRACTION.md`.
- Auth (Phase 3): JWT + ASP.NET Identity, `MustOwnProject` resource policy on all nested routes.
- Private AI Engine service boundary (E1): health/readiness probes only. Application
  defines the transport-neutral `IAiEngineServiceProbe` port; Infrastructure provides the
  HttpClient implementation. See `AI_ENGINE_SERVICE_E1_BASELINE.md`.
- Persistence (Phase 2): SQL Server, Guid PKs, `CreatedAt/UpdatedAt/RowVersion/CreatedBy`,
  JSON columns only for genuinely flexible payloads (`ParametersJson`, snapshots, values).
