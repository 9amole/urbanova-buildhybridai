"""The one retry after a rejected AI answer stays within the size budget (found by the NC-01 end-to-end test).

The retry used to resend the rejected answer with the validator's notes, roughly doubling the request, so on NC-01 every
free model refused it (HTTP 413). It now sends the original request plus the notes only.
"""

from __future__ import annotations

import json
from pathlib import Path

import pytest

from urbanova.ai import bundle_from_result, evidence, fallback, insights, llm

EX = Path(__file__).resolve().parents[1] / "examples" / "service"
BAD = '{"site_status": [{"text": "The site has 977 hotspots.", "claim_type": "metric_value", "evidence_ids": ["site"]}]}'


def _size(messages: list[dict]) -> int:
    return sum(len(m["content"]) for m in messages)


@pytest.fixture()
def nc01_bundle():
    res = json.loads((EX / "analyse.response.nc01.json").read_text(encoding="utf-8"))["result"]
    return bundle_from_result(res, "baseline")


@pytest.fixture()
def fake_model(env, monkeypatch):
    """One provider; the first answer is wrong (an invented number), later answers come from `good`."""
    sent: list[list[dict]] = []
    state = {"good": None}
    prov = {"name": "groq", "model": "fake-model"}
    monkeypatch.setattr(llm, "available", lambda *a, **k: [prov])
    monkeypatch.setattr(llm, "cache_get", lambda key: None)
    monkeypatch.setattr(llm, "cache_put", lambda key, value: None)

    def chat_json(p, messages, **kw):
        sent.append([dict(m) for m in messages])
        return BAD if len(sent) == 1 else state["good"]

    monkeypatch.setattr(llm, "chat_json", chat_json)
    return sent, state


def test_the_insights_retry_is_the_original_request_plus_short_notes(nc01_bundle, fake_model):
    sent, state = fake_model
    pack = evidence.build(nc01_bundle)
    state["good"] = json.dumps(fallback.build(pack))  # valid for this pack, so the retry is accepted
    out = insights.generate(nc01_bundle, ai_allowed=True)
    assert out["generated_by"] == "ai" and len(sent) == 2
    first, retry = sent
    assert retry[:len(first)] == first  # the original request, unchanged
    assert len(retry) == len(first) + 1 and retry[-1]["role"] == "user"
    assert BAD not in retry[-1]["content"] and all(m["role"] != "assistant" for m in retry)  # the rejected answer is not resent
    assert "977" in retry[-1]["content"]  # the note names what was wrong
    assert _size(retry) - _size(first) < 3_000  # the notes are small: the retry fits where the first request fits
    assert len(evidence.canonical(pack)) <= evidence.PACK_BUDGET_CHARS


def test_the_ask_retry_stays_small_too(nc01_bundle, fake_model):
    sent, state = fake_model
    pack = evidence.for_question(evidence.build(nc01_bundle))
    state["good"] = json.dumps({"answer": [{"text": f"{pack['site']['hotspot_count']} design hotspots were found.",
                                            "claim_type": "metric_value", "evidence_ids": ["site"]}]})
    insights.answer(nc01_bundle, "How many hotspots are there?", ai_allowed=True)
    assert len(sent) == 2
    first, retry = sent
    assert retry[:len(first)] == first and all(m["role"] != "assistant" for m in retry)
    assert _size(retry) - _size(first) < 3_000


def test_retry_note_caps_the_number_and_length_of_points():
    from urbanova.ai.validate import retry_note

    note = retry_note(["x" * 1000] * 30, 12, "Reply.")
    assert note["role"] == "user" and note["content"].count("\n- ") == 12
    assert len(note["content"]) < 12 * 230 + 300
    assert retry_note([], 12, "Reply.")["content"].endswith("Reply.")  # no errors still gives a well-formed note


def test_the_chat_retry_keeps_the_request_but_not_the_rejected_answer(nc01_bundle, fake_model):
    from urbanova.ai import chat

    sent, state = fake_model
    pack = evidence.for_question(evidence.build(nc01_bundle))
    state["good"] = json.dumps({"answer": [{"text": f"{pack['site']['hotspot_count']} design hotspots were found.",
                                            "claim_type": "metric_value", "evidence_ids": ["site"]}]})
    out = chat.turn(nc01_bundle, "How many hotspots are there?", [], ai_allowed=True)
    assert out["generated_by"] == "ai" and len(sent) == 2
    first, retry = sent
    assert retry[:len(first)] == first and all(m["role"] != "assistant" for m in retry)  # no past turns, no resent answer
    assert _size(retry) - _size(first) < 3_000
