"""S20 Step 3: the readiness checks, each in its ok / degraded / fail case."""

import time
from collections import namedtuple

import pytest


def test_all_checks_are_present_and_overall_status_follows_the_worst(monkeypatch):
    from urbanova.service import ready

    out = ready.readiness()
    assert set(out["checks"]) == {"tesseract", "config", "shape_model", "output_dir", "filestore", "temp_disk", "ai_providers", "data_providers"}
    monkeypatch.setitem(ready.CHECKS, "tesseract", lambda: {"status": "degraded", "reason": "x"})
    for k in ready.CHECKS:
        if k != "tesseract":
            monkeypatch.setitem(ready.CHECKS, k, lambda: {"status": "ok", "reason": None})
    assert ready.readiness()["status"] == "degraded"
    monkeypatch.setitem(ready.CHECKS, "config", lambda: {"status": "fail", "reason": "y"})
    assert ready.readiness()["status"] == "fail"


def test_a_check_that_crashes_counts_as_fail(monkeypatch):
    from urbanova.service import ready

    def boom():
        raise RuntimeError("broken")

    monkeypatch.setitem(ready.CHECKS, "temp_disk", boom)
    assert ready.readiness()["checks"]["temp_disk"]["status"] == "fail"


def test_disk_threshold(monkeypatch):
    from urbanova.service import ready

    usage = namedtuple("usage", "total used free")
    monkeypatch.setenv("URBANOVA_MIN_FREE_GB", "2")
    for free_gb, want in ((10, "ok"), (4, "ok"), (3, "degraded"), (2, "degraded"), (1.999, "fail"), (1, "fail")):  # exactly 2 GB is allowed
        monkeypatch.setattr(ready.shutil, "disk_usage", lambda p, f=free_gb: usage(0, 0, f * 1e9))
        assert ready.check_temp_disk()["status"] == want, free_gb


def test_unset_or_bad_settings_fall_back_to_defaults(monkeypatch):
    import tempfile

    from urbanova.service import ready

    monkeypatch.delenv("URBANOVA_MIN_FREE_GB", raising=False)
    monkeypatch.delenv("URBANOVA_OUTPUT_ROOT", raising=False)
    assert ready.min_free_gb() == 2.0 and str(ready.output_dir()) == tempfile.gettempdir()
    monkeypatch.setenv("URBANOVA_MIN_FREE_GB", "lots")
    assert ready.min_free_gb() == 2.0
    monkeypatch.setenv("URBANOVA_OUTPUT_ROOT", "")
    assert str(ready.output_dir()) == tempfile.gettempdir()


def test_unwritable_output_folder_fails(monkeypatch, tmp_path):
    from urbanova.service import ready

    monkeypatch.setenv("URBANOVA_OUTPUT_ROOT", str(tmp_path))
    assert ready.check_output_dir()["status"] == "ok"

    def deny(*a, **k):
        raise PermissionError(13, "Permission denied")

    monkeypatch.setattr(ready.Path, "write_text", deny)
    c = ready.check_output_dir()
    assert c["status"] == "fail" and str(tmp_path) not in c["reason"]  # no path in the probe answer


def test_shape_model_is_fine_switched_off_and_checked_when_on(monkeypatch):
    from urbanova import shape_model
    from urbanova.service import ready

    monkeypatch.setattr(shape_model, "enabled", lambda: False)
    assert ready.check_shape_model()["status"] == "ok"
    monkeypatch.setattr(shape_model, "enabled", lambda: True)
    monkeypatch.setattr(shape_model, "integrity", lambda: ("fail", "does not match"))
    assert ready.check_shape_model()["status"] == "fail"


def test_ai_providers_degraded_when_none_is_configured(monkeypatch):
    from urbanova.ai import llm
    from urbanova.service import ready

    monkeypatch.setattr(llm, "configured", lambda *a, **k: [])
    assert ready.check_ai_providers()["status"] == "degraded"


def test_data_providers_follow_the_last_outcome(monkeypatch):
    from urbanova.providers import base
    from urbanova.service import ready

    monkeypatch.setattr(base, "LAST_OUTCOME", {})
    assert ready.check_data_providers()["status"] == "ok"
    base.LAST_OUTCOME["open_meteo_archive"] = ("success", time.time())
    assert ready.check_data_providers()["status"] == "ok"
    base.LAST_OUTCOME["osm_overpass"] = ("timeout", time.time())
    c = ready.check_data_providers()
    assert c["status"] == "degraded" and "osm_overpass" in c["reason"]
    base.LAST_OUTCOME["osm_overpass"] = ("timeout", time.time() - 2 * 3600)  # an old failure no longer counts
    assert ready.check_data_providers()["status"] == "ok"
    base.LAST_OUTCOME["groq"] = ("http_error", time.time())  # AI providers are not data providers
    assert ready.check_data_providers()["status"] == "ok"


@pytest.mark.parametrize("name", ["providers.json", "i18n_ar.json"])
def test_a_broken_config_file_fails(monkeypatch, name):
    from urbanova import settings as s
    from urbanova.service import ready

    real = s.load_config

    def broken(n):
        if n == name:
            raise ValueError("bad JSON")
        return real(n)

    monkeypatch.setattr(s, "load_config", broken)
    assert ready.check_config()["status"] == "fail"
