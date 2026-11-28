"""Request and response envelopes of the engine service (contract 2.0). Strict: unknown fields are rejected.

The analysis request and result inside the envelopes are the engine's own contract models
(urbanova.engine.contract), so one schema governs the library and the service.
"""

from __future__ import annotations

import re
from typing import Any, Literal
from uuid import UUID

from pydantic import BaseModel, ConfigDict, Field, model_validator

from ..engine.contract import AnalysisRequest, AnalysisResult, Site

TENANT_PATTERN = r"^[A-Za-z0-9_-]{1,64}$"


class _Strict(BaseModel):
    model_config = ConfigDict(extra="forbid")


class _Open(BaseModel):
    """Engine output passed through unchanged: the listed fields are guaranteed, others may be added later."""
    model_config = ConfigDict(extra="allow")


# ------------------------------------------------------------------ analyse
class AnalyseRequest(_Strict):
    job_id: UUID = Field(description="The backend's AnalysisJob id. A second call with a job_id that is still running gets 409.")
    tenant_id: str = Field(pattern=TENANT_PATTERN, description="Organisation id; used only for cache isolation and logs.")
    output_prefix: str = Field(description="Where the engine writes its files in the FileStore: exactly tenants/<tenant_id>/jobs/<job_id>.")
    request: AnalysisRequest = Field(description="The analysis request (contract 1.x or 2.0), see schemas/analysis_request.schema.json.")

    @model_validator(mode="after")
    def _prefix_matches(self):
        want = f"tenants/{self.tenant_id}/jobs/{self.job_id}"
        if self.output_prefix != want:
            raise ValueError(f"output_prefix must be exactly '{want}'.")
        return self


class OutputFile(_Strict):
    path: str = Field(description="Relative to output_prefix in the FileStore; the result refers to files by the same relative paths.")
    media_type: str
    bytes: int = Field(ge=0, description="Size in bytes (the file itself is already in the FileStore, never in this response).")
    sha256: str = Field(pattern=r"^[0-9a-f]{64}$")


class Timings(_Strict):
    total_s: float = Field(ge=0)
    modules: dict[str, float] = Field(default_factory=dict, description="Seconds per analysis module (summed over designs).")


class AnalyseResponse(_Strict):
    job_id: UUID
    contract_version: Literal["2.0"]
    result: AnalysisResult
    files: list[OutputFile]
    timings: Timings


# ------------------------------------------------------------------ extraction (multipart requests; see the routes)
class ExtractPlanResponse(_Open):
    detected_type: str
    warnings: list[str]
    features: dict[str, Any] = Field(description="GeoJSON FeatureCollection with feature_type, classification and review_status per feature.")
    summary: dict[str, Any]


class ExtractRulesResponse(_Open):
    pages: int
    pages_with_text: int
    pages_read_by_ocr: list[dict[str, Any]]
    ocr_available: bool
    candidates: list[dict[str, Any]] = Field(description="Candidate conditions with page, exact wording and confidence; none is applied until a person verifies it.")
    conflicts: list[dict[str, Any]]
    issues: list[str]
    pages_not_read: list[int] = Field(default_factory=list, description="Scanned pages not read within the time limit: their conditions are missing (show this to the user).")
    warnings: list[str] = Field(default_factory=list, description="Service notes, e.g. pages not read because of the 60 s limit.")


# ------------------------------------------------------------------ AI
class _AiBase(_Strict):
    tenant_id: str = Field(pattern=TENANT_PATTERN)
    user_id: str | None = Field(None, max_length=64, description="For logs only. The per-user daily AI limit (60) is enforced by the backend.")
    ai_allowed: bool = Field(False, description="False: the automatic (rule-based) answer, never a call to an AI provider.")
    local_only: bool = Field(False, description="True: only local models; when none is configured, the automatic answer.")


class _WithResult(_AiBase):
    result: AnalysisResult = Field(description="The AnalysisResult the backend stored. The engine keeps nothing between calls.")
    design_id: str | None = Field(None, description="Which design in the result; default the baseline, else the first design.")


class InsightsRequest(_WithResult):
    pass


class AskRequest(_WithResult):
    question: str = Field(min_length=1, max_length=500)


class ChatTurn(_Strict):
    role: Literal["user", "assistant"]
    text: str = Field(max_length=4000)


class ChatRequest(_WithResult):
    question: str = Field(min_length=1, max_length=500)
    history: list[ChatTurn] = Field(default_factory=list, max_length=20, description="Earlier turns, oldest first (at most 20).")
    site_name: str | None = Field(None, max_length=160, description="The project's name, so a question naming this site is not refused as another site.")


class WhatIfParseRequest(_AiBase):
    mode: Literal["parse"]
    text: str = Field(min_length=1, max_length=300, description="One change in English or Egyptian Arabic.")
    hotspot_numbers: list[int] = Field(default_factory=list, description="Hotspots with a place on the drawing in the latest result.")


class WhatIfApplyRequest(_Strict):
    tenant_id: str = Field(pattern=TENANT_PATTERN)
    user_id: str | None = Field(None, max_length=64)
    mode: Literal["apply"]
    design: dict[str, Any] = Field(description="The design FeatureCollection as sent to analyse.")
    site: Site
    request: dict[str, Any] = Field(description="The structured change: {action, target, amount} (see engine.propose_change).")
    hotspots: list[dict[str, Any]] | None = Field(None, description="The hotspots of the design's latest result (needed for a hotspot target).")


class AiAnswer(_Open):
    generated_by: Literal["ai", "fallback", "rule"] = Field(description="ai: written by a model and checked; fallback: the automatic answer because AI was "
                                                                       "off, over quota or failed the check; rule: a fixed answer (refusal or no AI needed).")
    fallback_reason: Literal["ai_disabled", "ai_quota", "ai_failed", "local_only_unavailable"] | None = None


class WhatIfParseResponse(_Open):
    generated_by: Literal["ai", "fallback"]
    fallback_reason: Literal["ai_disabled", "ai_quota", "ai_failed", "local_only_unavailable"] | None = None
    request: dict[str, Any] | None = Field(description="The structured change for mode 'apply', or null when it could not be understood.")
    description: str | None = None
    message: str | None = Field(None, description="Why there is no request (shown to the user).")


class WhatIfApplyResponse(_Open):
    features: dict[str, Any]
    request: dict[str, Any]
    description: str
    changes: Any


# ------------------------------------------------------------------ report
class ProjectMeta(_Strict):
    name: str = Field(min_length=1, max_length=160)
    location_label: str | None = Field(None, max_length=160)
    prepared_for: str | None = Field(None, max_length=160)


class ReportRequest(_Strict):
    tenant_id: str = Field(pattern=TENANT_PATTERN)
    result: AnalysisResult
    request: AnalysisRequest = Field(description="The AnalysisRequest that produced the result (the backend stores it): the report takes the "
                                                 "site, the design drawing, the verified rules and whether prices are test values from it.")
    insights: dict[str, Any] | None = Field(None, description="A stored ai/insights answer for the AI section; without it the automatic summary is used.")
    design_id: str | None = None
    lang: Literal["en", "ar"] = "en"
    project: ProjectMeta
    output_prefix: str = Field(description="tenants/<tenant_id>/jobs/<job_id>/report")

    @model_validator(mode="after")
    def _prefix_ok(self):
        if not re.fullmatch(rf"tenants/{re.escape(self.tenant_id)}/jobs/[0-9a-fA-F-]{{36}}/report", self.output_prefix):
            raise ValueError("output_prefix must be tenants/<tenant_id>/jobs/<job_id>/report.")
        return self


class ReportResponse(_Strict):
    files: list[OutputFile]


# ------------------------------------------------------------------ probes
class HealthResponse(_Strict):
    status: Literal["ok"]
    engine_version: str
    contract_version: str
    mode: Literal["live", "mock"]


class Check(_Strict):
    status: Literal["ok", "degraded", "fail"]
    reason: str | None = None


class ReadyResponse(_Strict):
    status: Literal["ok", "degraded", "fail"]
    checks: dict[str, Check]
