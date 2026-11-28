"""Stage S18: number binding in the grounding checker, per-user AI limit, token logging and cost report, downscaler
cross-checks. Offline (the model endpoint is mocked)."""

import copy

import httpx
import numpy as np
import pytest

from test_stage_s4 import SENTINEL, ai_env, bundles, good, pack  # noqa: F401  (fixtures)


def _claim(out: dict, block: str, pred):
    return next(c for c in out[block] if pred(c))


# ------------------------------------------------------------------ the checker
def test_the_automatic_text_still_passes_and_cites_the_run_summary(good, pack):
    from urbanova.ai.validate import validate

    assert validate(good, pack)[1] == []
    assert all("site" in c["evidence_ids"] for c in good["site_status"][:2])


def test_a_run_summary_number_needs_a_site_citation(good, pack):
    from urbanova.ai.validate import validate

    out = copy.deepcopy(good)
    c = _claim(out, "site_status", lambda c: c["evidence_ids"] == ["site"])
    c["evidence_ids"] = []  # the same true sentence, but not citing the run summary
    errs = validate(out, pack)[1]
    assert errs and "not in the cited evidence" in errs[0]


def test_a_number_from_another_cited_record_is_rejected(good, pack):
    from urbanova.ai import evidence
    from urbanova.ai.validate import validate

    out = copy.deepcopy(good)
    c = _claim(out, "attention_first", lambda c: len(c["evidence_ids"]) >= 2)
    idx = evidence.index(pack)
    hs = next(idx[i] for i in c["evidence_ids"] if i.startswith("hs_"))
    # A sentence that names only the option but quotes the hotspot's share of the site: the number is in the cited
    # evidence, yet it belongs to a record the sentence does not name.
    c["text"] = f"The suggested option removes {hs['site_share_pct']:g} % of the problem."
    errs = validate(out, pack)[1]
    assert any("does not name near it" in e for e in errs), errs


def test_a_percentage_written_without_its_unit_is_not_a_count(good, pack):
    from urbanova.ai.validate import validate

    out = copy.deepcopy(good)
    c = _claim(out, "top_issues", lambda c: " % of the site" in c["text"])
    c["text"] = c["text"].replace(" % of the site", " of the site", 1)
    assert validate(out, pack)[1]


# ------------------------------------------------------------------ per-user limit
def test_each_user_has_a_daily_ai_limit(ai_env, monkeypatch):
    from urbanova.ai import llm

    monkeypatch.setenv("URBANOVA_AI_MAX_PER_USER_DAY", "2")
    assert llm.user_take("usr_a") and llm.user_take("usr_a") and not llm.user_take("usr_a")
    assert llm.user_take("usr_b")  # other users are not affected


def test_over_the_limit_the_chat_answers_automatically(client, auth, monkeypatch):
    from test_stage_s4 import _project_with_run

    monkeypatch.setenv("URBANOVA_AI_MAX_PER_USER_DAY", "0")
    pid, b = _project_with_run(client, auth, monkeypatch, ai=True)
    r = client.post(f"/api/v1/analysis-runs/{b['run']['id']}/chat", headers=auth, json={"question": "How large is hotspot 1?"})
    assert r.status_code == 201, r.text
    body = r.json()
    reply = body.get("reply", body)
    assert reply.get("generated_by") != "ai" and "daily AI limit" in reply.get("notice", "")


# ------------------------------------------------------------------ tokens and cost
def test_tokens_are_logged_and_the_reply_length_is_capped(ai_env, monkeypatch):
    from urbanova import db
    from urbanova.ai import llm

    sent = {}

    def fake_post(url, json=None, headers=None, timeout=None):
        sent.update(json)
        return httpx.Response(200, json={"choices": [{"message": {"content": "{}"}}], "usage": {"prompt_tokens": 1234, "completion_tokens": 56}},
                              request=httpx.Request("POST", url))

    monkeypatch.setattr(llm.httpx, "post", fake_post)
    prov = {"name": "groq", "base_url": "https://api.groq.com/openai/v1", "model": "openai/gpt-oss-120b", "key": SENTINEL, "temperature": 0}
    llm.chat_json(prov, [{"role": "user", "content": "hi"}], purpose="chat")
    assert sent["max_tokens"] == llm.max_output_tokens() == 4096
    row = db.select("provider_logs", "provider = 'groq'", order="id DESC")[0]
    assert (row["tokens_in"], row["tokens_out"], row["purpose"]) == (1234, 56, "chat")


def test_the_cost_report_prices_logged_tokens(ai_env):
    import sys
    from pathlib import Path

    from urbanova import db

    sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
    import ai_cost_report

    db.insert("provider_logs", {"provider": "groq", "url": "x", "status_code": 200, "duration_ms": 900, "outcome": "ok", "attempt": 1, "cache_hit": 0,
                                "message": "model openai/gpt-oss-120b", "at": db.now(), "tokens_in": 2_000_000, "tokens_out": 1_000_000, "purpose": "chat"})
    r = ai_cost_report.report(days=1)
    key = next(k for k in r["rows"] if "chat" in k and "gpt-oss-120b" in k)
    assert r["rows"][key]["cost_usd"] == pytest.approx(2 * 0.15 + 1 * 0.75, rel=1e-6)


# ------------------------------------------------------------------ other sites (chat evaluation question 32)
def test_questions_about_another_site_are_refused_before_the_model(bundles, monkeypatch):
    from urbanova.ai import chat, llm

    def no_model(*a, **k):
        raise AssertionError("the model must not be called")

    monkeypatch.setattr(llm, "chat_json", no_model)
    for q in ("What are the hotspots at the Smart Village site in Giza?", "How does this compare with another project?",
              "What about the Madinaty compound?", "ما هي النقاط الساخنة في موقع آخر؟"):
        out = chat.turn(bundles["full"], q, [], True)
        assert out["generated_by"] == "rule" and out["refusal"] == "other_site", q


def test_this_sites_own_name_and_ordinary_questions_are_not_refused():
    from urbanova.ai.chat import asks_about_other_site

    assert not asks_about_other_site("What are the hotspots at the New Cairo site?", "New Cairo housing")
    for q in ("What is the flood risk of the site?", "How large is hotspot 1?", "Which hotspot in the north of the site comes first?",
              "What is the green-space proportion of the design?", "Is this site approved?"):
        assert not asks_about_other_site(q), q


# ------------------------------------------------------------------ downscaler honesty
def test_downscaler_reports_spatial_and_random_cv_and_a_linear_baseline():
    from urbanova.analysis import lst_downscale

    rng = np.random.default_rng(0)
    ok = np.ones((16, 16), bool)
    ndvi = rng.random(256)
    fx = np.stack([ndvi, rng.random(256)], axis=1)
    ft = 40 - 10 * ndvi + rng.normal(0, 0.3, 256)
    c = lst_downscale.cross_checks(fx, ft, ok, ["ndvi", "ndbi"])
    assert c["tiles"] == 16 and c["tile_m"] == 360
    assert all(isinstance(c[k], float) for k in ("spatial_cv_rmse_c", "random_cv_rmse_c", "linear_ndvi_spatial_cv_rmse_c"))
    assert c["linear_ndvi_spatial_cv_rmse_c"] < 1.0  # the linear model fits a linear truth
