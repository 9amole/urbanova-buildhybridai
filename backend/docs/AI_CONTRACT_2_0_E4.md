# E4: AI result integrity and normalization

Status: **implemented, tested, no commit/push** (owner decides when to merge). E4 is a pure, internal, in-memory
normalization step over the already parsed E3 Contract 2.0 analyse response. **It does not call the AI service, does
not persist anything, does not write or read artifacts, does not execute an AnalysisJob, does not implement a Worker,
retry policy, storage handshake or B5 mapping, and adds no public route, controller or OpenAPI member.**

- **.NET baseline:** branch `feat/e4-ai-result-integrity`, HEAD
  `8ef48b8e1b63b939b9dcadd9e38f39f0a585aef3` (== `origin/main`, clean before this increment; merge `8ef48b8`
  contains E3 `eb86273`, Google Sign-In `58fa25a` and the mixed-currency report fix `ff5647b`; E1/E2 evidence
  present).
- **Pinned AI baseline:** `https://github.com/Urbanoova/urbanova-1.1` @
  **8d428521c5ef418e8e7f5d7bf8880efc2b057dd3** (clean; unchanged by E4).
- **Pinned E2/E3 fixtures:** `backend/tests/Urbanova.UnitTests/Fixtures/AiEngine/8d42852/Contract/` (unchanged;
  fixture integrity tests remain green).

> **Final S20 compatibility addendum (2026-11-28):** at the final `df668dd` baseline live analyse
> populates `timings.modules` from the engine. The pinned analyse response fixtures are mock snapshots
> and still carry an empty `modules` map; that is a fixture property, not an E4 limitation. E4 already
> accepts finite non-negative module timings, preserves their transport order and applies no
> `sum(modules) <= total_s` rule because modules may run in parallel. `succeeded`,
> `partially_succeeded` and `failed` semantics, `failed` inside HTTP 200 as a terminal semantic
> result, engine-issued `input_fingerprint`, metadata-only file candidates and the preserved
> scientific sections are unchanged. **E4 production code requires no modification.** See
> `AI_S20_E1_E4_COMPATIBILITY.md`.

## 1. Input boundary (verdict)

The **only** input to E4 is the parsed `AiContractAnalyseResponse` produced by E3's strict path
(`AiContract2Json.ParseAnalyseResponse` in tests/transport, or the E3 typed client in a future Worker). E4 never
accepts raw JSON bytes, never opens a `JsonDocument`, never deserializes a fixture, never uses `HttpClient`, and does
not bypass the E3 strict parse, duplicate-member rejection, scalar strictness, size caps or correlation checks.

`AiResultNormalizer.Normalize(AiContractAnalyseResponse, AiResultNormalizationContext)` additionally receives an
explicit .NET-owned context. Context values are never populated from the response; they are the orchestration
identity that was submitted with the analyse call:

| Context member | Meaning |
| --- | --- |
| `ExpectedTenantId` | tenant used for the private AI workspace (`^[A-Za-z0-9_-]{1,64}$`) |
| `ExpectedJobId` | the AnalysisJob id that was submitted (non-empty GUID) |
| `ExpectedRequestId` | the submitted `X-Request-Id` correlation id (`^[A-Za-z0-9._:-]{1,64}$`) |
| `ExpectedContractVersion` | the single supported version, default `"2.0"` |
| `ExpectedInputFingerprint` | optional independently supplied fingerprint; not currently produced by .NET |
| `ExpectedOutputPrefix` | optional prefix claim, checked but never authoritative |

## 2. Evidence and precedence (applied)

Executable Python evidence at AI SHA 8d42852 was read before choosing any rule:

- **Fingerprint** — `urbanova/engine/api.py::_fingerprint`: remove `request_id`, then
  `hashlib.sha256(json.dumps(norm, sort_keys=True, default=str).encode()).hexdigest()[:16]`. The fingerprint is
  therefore 16 lowercase hex characters computed over the **Python-canonicalized** request.
- **Status** — `urbanova/engine/api.py` (result construction): `succeeded` iff every design succeeded, `failed` iff
  every design failed, otherwise `partially_succeeded`. A result always carries at least one design entry
  (`designs or [None]`); a site-only analysis produces one entry whose `design_id`, `design_name` and `kind` are all
  `null` (`urbanova/engine/api.py::_designs` and the result construction).
- **Timestamp** — `urbanova/recording.py::now`:
  `datetime.now(timezone.utc).isoformat(timespec="seconds")`, e.g. `2026-11-24T12:04:03+00:00`.
- **Timings** — at the historical `8d42852` mock path, `urbanova/service/handlers.py::analyse_into` emitted
  `modules` as an empty map. At the final `df668dd` baseline, live `analyse_job` passes the engine's
  module timings into the response. Module values are Engine-reported and may run in parallel.
- **Files** — returned metadata is relative to the output prefix; the pinned fixtures use posix relative paths,
  `application/geo+json`, `image/png` and `image/tiff`.
- **Provider requests** — the upstream record fields are `provider`, `url`, `status_code`, `duration_ms`, `outcome`,
  `attempt`, `cache_hit`, `message`, `at` (optional `tokens_in`, `tokens_out`, `purpose`).

Where the pinned schema has a limit it is reused; where it has none, a documented .NET safety bound is used. E4 never
invents a scientific rule and never changes a value.

## 3. Types added (all `internal`, namespace `Urbanova.Application.AiEngine.Results`)

- **`AiNormalizedAnalysisResult`** — transport-independent, effectively immutable value model. Carries identity,
  versions, fingerprint, parsed timestamp + raw text, usage context, normalized status, `IsSuccessful`,
  `HasUsableResult`, per-design statuses, cloned scientific sections, warnings/limitations, artifact candidates and
  timings. No `HttpClient`, ASP.NET, EF Core, Infrastructure, Worker, storage-provider, database, disposable stream
  or binary content.
- **`AiNormalizedResultStatus`** — `Succeeded`, `PartiallySucceeded`, `Failed` (exactly the three upstream literals;
  no AnalysisJob state, no transition semantics).
- **`AiNormalizedUsageContext`** — `NonCommercialEvaluation`, `Commercial`.
- **`AiArtifactCandidate`** — metadata only: `RelativePath`, `MediaType`, `ByteLength`, `Sha256`, `Order`. It is not
  a stored artifact, object key, artifact id, project id, signed URL or upload request.
- **`AiNormalizedTimings` / `AiModuleTiming`** — Engine-reported `TotalSeconds` and ordered module seconds, with no
  SLA, deadline or job-duration meaning.
- **`AiResultNormalizationContext`** — explicit .NET-owned expectations (section 1).
- **`AiResultNormalizationException`** — stable `Kind` + safe `FieldPath` (for example `files[3].path`), never the raw
  result, a returned path value, warning/limitation text, scientific values, binary content or the service key. It is
  not a public ProblemDetails shape.
- **`AiResultNormalizationFailureKind`** — `CorrelationMismatch`, `UnsupportedContractVersion`, `InvalidIdentity`,
  `InvalidFingerprint`, `InvalidGeneratedTimestamp`, `InvalidStatus`, `InvalidScientificSection`,
  `InvalidFileManifest`, `InvalidTiming`, `SafetyLimitExceeded`. A future Worker maps these deliberately.
- **`AiResultNormalizationLimits`** — documented safety bounds (section 6).

## 4. Normalization rules

### 4.1 Identity, correlation and versions

- `job_id` must parse as a non-empty GUID and equal `ExpectedJobId`; the normalized value is canonical lowercase
  `D` format. A malformed or mismatched id fails with `CorrelationMismatch` at `job_id`.
- `result.request_id` must be present, well formed and **ordinal-equal** to `ExpectedRequestId`; the normalized value
  is the submitted id, never a response-sourced replacement.
- Envelope and result `contract_version` must both be exactly `"2.0"`; any other value fails with
  `UnsupportedContractVersion`. `ExpectedContractVersion` is validated the same way.
- `engine_version` and `analysis_version` must be non-empty, control-character-free and within the safety bound.
- `usage_context` must be one of the two upstream literals.
- `ExpectedOutputPrefix`, when supplied, must equal
  `tenants/{tenant}/jobs/{jobId:D-lowercase}` (`AiContract2.OutputPrefixFormat`). It is a check, not an authority.

### 4.2 Fingerprint

The upstream fingerprint must match `^[0-9a-f]{16}$`. When `ExpectedInputFingerprint` is supplied it must also match
the same format and be ordinal-equal to the response value. E4 **cannot recompute** the fingerprint in .NET because
the canonicalization is Python-owned (`json.dumps(sort_keys=True, default=str)`, Python float/string encoding,
`ensure_ascii`, raw-set semantics). This is recorded as a verified gap (section 8), not silently approximated.

### 4.3 Generated timestamp

`generated_at` must match an offset-aware ISO-8601 instant
(`YYYY-MM-DDTHH:MM:SS[.fraction](Z|±HH:MM)`) and parse with the invariant culture. The raw text is preserved
verbatim; the parsed `DateTimeOffset` is exposed. **No future-time check is applied** because the pinned executable
evidence does not compare `generated_at` to a clock, and E4 must not read a clock. A `TimeProvider` was therefore not
introduced.

### 4.4 Status

The three upstream literals are preserved; partial results are never upgraded. `IsSuccessful` is true only for
`succeeded`. `HasUsableResult` is true for `succeeded` and `partially_succeeded`, false for `failed`. A `failed`
result inside HTTP 200 is a valid normalized result (not an exception), but it is never treated as a successful
analysis.

Status is checked against the per-design statuses using the executable rule:

| Result status | Required design statuses |
| --- | --- |
| `succeeded` | every design `succeeded` |
| `failed` | every design `failed` |
| `partially_succeeded` | not all succeeded and not all failed |

`designs` must contain at least one entry; zero entries is rejected (the Engine always emits at least one, including
a site-only entry).

### 4.5 Designs, datasets, provider requests and comparison

These sections are retained **verbatim as cloned `JsonElement` values**. Re-typing the large scientific model in E4
would risk altering values and would duplicate Python-owned semantics, so typed normalization is deliberately
deferred. Structural invariants are still enforced:

- **Designs** — each entry is an object; `design_id`, `design_name`, `kind` are required nullable strings; `status`
  is one of the three literals; `kind` is `baseline`, `alternative` or null; a null `kind` requires null
  `design_id`/`design_name` (site-only); non-null identity requires non-empty id and name; ids are unique; at most
  one baseline; `modules` is an object; `metrics`, `findings`, `recommendations`, `layers`, `objectives`,
  `hotspots`, `site_context` are arrays of objects; `warnings` is an array of strings; `analysis_mode` is `site` or
  `design` when present; `package` is an object or null.
- **Datasets** — each entry is an object; required provenance members are present with the right kinds; dataset ids
  are unique; additive members are preserved.
- **Provider requests** — each entry is an object; provider name is a bounded non-empty string; `url`, `message`,
  `outcome`, `at`, `purpose` are bounded strings when present; integer fields are integers and non-negative where
  the upstream meaning requires it; additive members are preserved.
- **Comparison** — `null`/absent becomes `null`; otherwise it must be an object; `baseline_id` is a bounded
  non-empty string; `alternative_ids` is a bounded array of bounded strings; `rows` is a bounded array of objects.
  The section (including `choice`, ranking, costs and every additive member) is preserved verbatim. E4 does not
  invent a winner and does not recalculate anything.

Additive members **inside** these preserved objects survive unchanged.

### 4.6 Warnings and limitations

Both are required text arrays. Order and duplicates are preserved exactly; text is never trimmed, rewritten or
reordered. A null entry, a NUL character or an entry beyond the safety bound is rejected. The pinned fixtures have
empty top-level `warnings` and five `limitations`; both pass.

### 4.7 File manifest (metadata only)

Each returned file is validated syntactically and exposed as an `AiArtifactCandidate`:

- path must be a non-empty posix relative path: no control characters, no URI/drive scheme, no leading `/` or `\`,
  no backslashes, no percent-encoding, no empty/dot segments, bounded total length and segment length;
- duplicate paths are rejected under an ordinal, case-sensitive policy;
- a path that is both a file and a directory of another returned path is rejected;
- `media_type` must be a bare `type/subtype` token pair;
- `bytes` must be non-negative;
- `sha256` must be exactly 64 lowercase hexadecimal characters.

No file is opened, joined to a local root, downloaded, hashed or converted into a storage key. The manifest is
**not** proof that bytes exist.

### 4.8 Timings

`total_s` and every module value must be finite and non-negative. Module names must be bounded safe labels. Module
values are preserved in transport order. **No `sum(modules) <= total_s` rule is applied** because modules can run in
parallel upstream; no SLA, deadline or job-duration value is derived. The E3 `WorkRequestTimeoutSeconds` client bound
is unrelated.

## 5. Failure behavior

Every failure raises `AiResultNormalizationException` with a stable category and a safe field path. The exception
message names the rule only; it never includes the raw result, a returned file path, warning/limitation text,
scientific values, binary content or the service key. Failures are not mapped to public ProblemDetails in E4; a
future Worker owns that mapping. Unexpected internal exceptions are not swallowed or reclassified.

## 6. Safety bounds

| Bound | Value | Basis |
| --- | --- | --- |
| designs | 6 | pinned `AiContract2.MaxDesigns` |
| objectives per design | 7 | pinned `AiContract2.MaxObjectives` |
| comparison alternatives | 5 | pinned `AiContract2.MaxCompareAlternatives` |
| request id | 64 | pinned schema |
| sha256 | 64 | pinned schema |
| JSON depth | 64 | pinned `AiContract2.MaxJsonDepth` (enforced by E3) |
| engine/analysis version | 128 | .NET safety bound |
| datasets | 256 | .NET safety bound (schema has no max) |
| provider requests | 4096 | .NET safety bound |
| warnings / limitations | 512 each | .NET safety bound |
| warning/limitation length | 4096 | .NET safety bound |
| metrics / findings / recommendations / layers / hotspots / site context per design | 1024 / 4096 / 1024 / 1024 / 4096 / 1024 | .NET safety bound |
| design warnings | 512 | .NET safety bound |
| files | 4096 | .NET safety bound |
| path / path segment | 512 / 255 | .NET safety bound |
| media type | 255 | .NET safety bound |
| timing modules / name | 64 / 64 | .NET safety bound |
| dataset identifier | 256 | .NET safety bound |
| provider field | 512 | .NET safety bound |
| comparison rows | 4096 | .NET safety bound |

Both pinned fixtures (sample-site and NC-01) pass every bound. Bounds only prevent pathological collections or
strings after parsing; they never reclassify scientific values.

## 7. Determinism and side effects

`AiResultNormalizer` is a pure static function. It performs no HTTP call, no storage access, no file open, no
persistence, no Worker call, no clock read (`DateTime.UtcNow`/`DateTimeOffset.UtcNow`/`DateTime.Now` are absent),
no `Guid.NewGuid`, no randomness, no filesystem access, no network, no database and no environment read. Identical
input and context produce a semantically identical normalized result. Tests normalize the same fixture twice and
compare every field, and prove retained JSON stays readable after the source document is disposed.

## 8. Verified gaps and conflicts (recorded, not silently resolved)

- **.NET cannot recompute `input_fingerprint`.** The Python canonicalization is authoritative. E4 enforces the format
  and an optional independently supplied expectation; it does not claim content integrity from the format alone.
- **Additive top-level result members are dropped by E3.** `AiContractAnalysisResult` is additive-tolerant but does
  not capture unknown top-level members, so E4 cannot preserve them. Additive members **inside** `designs`,
  `datasets`, `provider_requests` and `comparison` are preserved. Capturing top-level additive members would require
  an E3 model change and is out of E4 scope.
- **The pinned mock fixtures carry an empty `timings.modules`; live analyse at `df668dd` populates it.**
  Module-timing validation and preservation are tested with synthetic in-memory DTOs and with a
  live-shaped final fixture whose `modules` map is populated. No pinned mock fixture claims module
  timings.
- **No future-time check.** Pinned executable evidence does not compare `generated_at` to a clock, so E4 does not
  invent one and does not read a clock.
- **No artifact bytes, no size/hash verification, no storage handshake.** Candidates are untrusted metadata only.
- **No public error mapping.** Failure kinds are internal and stable; mapping to public ProblemDetails belongs to a
  future Worker/API increment.

## 9. What E4 explicitly does not do

No AI service call; no live or mock transport; no AnalysisJob execution or state transition; no persistence; no EF
Core model or migration; no artifact storage, B5 key, object key, artifact id, project id or signed URL; no Worker,
retry, backoff, scheduling or deadline logic; no controller, public route or OpenAPI change; no frontend change; no
Google Sign-In change; no change to E1/E2/E3, public Pipeline contracts, report tests, `AnalysisJob` or
`ArtifactStorage`.

## 10. Tests added (deterministic; pinned fixtures; no network)

- `AiResultNormalizerFixtureTests` — sample-site + NC-01 normalize; identity/status preserved; scientific sections
  equal to the fixture; warnings/limitations exact; artifact metadata exact; timings preserved; determinism; retained
  JSON readable after source disposal; two independent parses do not share transport state.
- `AiResultNormalizerIdentityTests` — job mismatch/malformed; request mismatch/missing; envelope/result/context
  version mismatch; empty/oversized versions; fingerprint format and independently supplied expectation; timestamp
  format/offset/future; tenant/job context; output-prefix claim.
- `AiResultNormalizerStatusTests` — succeeded/partial/failed; partial never upgraded; failed never usable; all
  status↔design consistency combinations; undefined statuses; empty designs; no AnalysisJob state.
- `AiResultNormalizerScientificSectionTests` — wrong JSON kinds; missing required sections at E3; additive members
  preserved; warning/limitation order and duplicates; bounds; datasets; provider requests; comparison; no invented
  winner; no rounding/reclassification; site-only design; duplicate ids; multiple baselines; design warnings.
- `AiResultNormalizerFileManifestTests` — valid/unsafe paths (traversal, absolute, drive, UNC, URI, percent, NUL,
  control, empty/dot segments, backslash); duplicates; case policy; file/directory collisions; media types; byte
  length; SHA-256; pinned manifest order; metadata-only shape.
- `AiResultNormalizerTimingTests` — preserved order; zero; negative; NaN/Infinity; names; parallel sum greater than
  total; bounds; no derived SLA/job duration; final live-shaped fixture with a populated `timings.modules` map
  parsed through the E3 strict path and normalized.
- `AiResultNormalizerFailureSafetyTests` — no scientific/path/key leakage; no transport/contract types; stable
  categories and field paths; no public ProblemDetails mapping.
- `AiE4ArchitectureTests` — internal Application-only types; no transport/persistence/ASP.NET/Infrastructure/Worker/
  storage/database dependency; no controller/public route; E3 port/client unchanged; public Pipeline contracts
  unchanged; no public scientific contract.

Regression: E1, E2, E3, Pipeline, architecture, Google Sign-In, B5 storage and report suites remain green.

## 11. Verification performed

| Command | Result |
| --- | --- |
| `dotnet restore backend/Urbanova.slnx` | up to date |
| `dotnet build backend/Urbanova.slnx` | succeeded, 0 errors; only pre-existing nullable warnings in E2 tests and `GoogleAuthTests.cs:149` (none in E4) |
| E4 targeted unit tests | 139 passed |
| `dotnet test ...Urbanova.UnitTests` | 1775 passed |
| `dotnet test ...Urbanova.IntegrationTests` | 615 passed |
| `node deploy/check-repository.mjs` | passed (872 Git upload candidates) |
| `node deploy/check-secrets.mjs --self-test` | passed (3 synthetic secrets detected) |
| `node deploy/check-secrets.mjs` | passed (816 files, 0 findings) |
| `git diff --check` | clean |

Working tree contains only the new E4 source and test directories; nothing is staged, committed, pushed or opened as
a PR.

## 12. Exact prerequisites for the next increment (not E4)

Before any AnalysisJob-Worker wiring, persistence or artifact step, the owner must confirm: (a) live upstream
analyse implemented — satisfied at `df668dd`; (b) artifact storage handshake and output-prefix→B5 key
translation ownership; (c) trusted source for `ExpectedInputFingerprint` (or acceptance of format-only checking);
(d) tenant/job/correlation issuance; (e) mapping from `AiResultNormalizationFailureKind` to public error behavior;
(f) authorization and `usage_context` policy; (g) whether top-level additive result members must be preserved (an E3
model change). E4 itself persists nothing and writes nothing.
