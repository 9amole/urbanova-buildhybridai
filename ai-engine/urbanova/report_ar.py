"""The Arabic front part of the report (stage S16): executive summary, hotspot table, measured options, next steps.

Built from the same stored results and the same helpers as the English sections (report_front: suited option, cost
range, number format), with fixed Arabic sentences from config/i18n_ar.json. Nothing is machine-translated and no
number is recomputed: every number is inserted from the stored records, so the Arabic and English reports agree.
The technical appendices stay in English. The wording is marked for review by a native-speaking planner.
"""

from __future__ import annotations

from functools import lru_cache

from .report_front import _n, _options_by_hotspot, _range, suited
from .settings import load_config


@lru_cache(maxsize=1)
def T() -> dict:
    return load_config("i18n_ar.json")


def _types(h: dict) -> str:
    return " + ".join(T()["types"].get(t, t) for t in h["types"])


def _cause(h: dict) -> str:
    c = h["likely_causes"]
    return T()["causes"].get(c[0]["code"], c[0]["code"]) if c else T()["text"]["no_cause"]


def option_label(o: dict) -> str:
    """Arabic name of a measured option: intervention, intensity and (S12) optimised placement."""
    t = T()
    iid, v = o["intervention_id"], o.get("intensity")
    name = t["interventions"].get(iid, o["title"])
    fmt = t["intensity"].get(iid)
    try:
        inten = fmt.format(v=float(v), p=100 * float(v)) if fmt and v is not None else (fmt or "")
    except (KeyError, ValueError, TypeError):
        inten = ""
    extra = f"، {t['intensity']['optimised']}" if o.get("placement") == "optimised" else ""
    return f"{name} ({inten}{extra})" if inten else name


def _effect(o: dict) -> str:
    e = o["effect"]
    if o.get("separate"):
        return f"{_n(e['treated_m2'])} م²"
    unit = T()["text"]["effect_unit"].get(e["unit"], e["unit"])
    return f"{_n(e['before'])} ← {_n(e['after'])} {unit} (−{e['change_pct']:g}%)"


def build(project: dict, run: dict, bundle: dict, comparison: dict | None = None) -> list[tuple[str, list]]:
    t, x = T(), T()["text"]
    hs = bundle.get("hotspots") or []
    opts = _options_by_hotspot(bundle)
    sections = []

    # 1. executive summary
    ex = []
    if hs:
        sev = {lvl: sum(1 for h in hs if h["severity"] == lvl) for lvl in ("high", "moderate", "low")}
        ex.append(x["hotspots_found"].format(n=len(hs), area=_n(sum(h["area_m2"] for h in hs if not h.get("site_wide"))), **sev))
    elif not run.get("scenario_id"):
        ex.append(x["site_only"])
    else:
        ex.append(x["no_hotspots"])
    for h in hs[:3]:
        ex.append(x["priority"].format(n=h["number"], types=_types(h), area=_n(h["area_m2"]), severity=t["severity"].get(h["severity"], h["severity"]), cause=_cause(h)))
    chosen = [(h, o) for h in hs for o in [suited(opts.get(h["id"], []))[0]] if o]
    priced = [o for _, o in chosen if o["cost"].get("status") == "priced"]
    curs = {o["cost"]["currency"] for o in priced}
    if chosen and len(priced) == len(chosen) and len(curs) == 1:
        ex.append(x["cost_total"].format(range=_range(sum(o["cost"]["low"] for o in priced), sum(o["cost"]["high"] for o in priced), next(iter(curs)))))
    elif chosen:
        ex.append(x["cost_missing"].format(missing=len(chosen) - len(priced), n=len(chosen)))
    if chosen:
        e = {k: sum(1 for _, o in chosen if o["effect_confidence"]["level"] == k) for k in ("high", "medium", "low")}
        c = {k: sum(1 for _, o in chosen if (o["cost"].get("confidence") or {}).get("level") == k) for k in ("high", "medium", "low")}
        ex.append(x["confidence_line"].format(eh=e["high"], em=e["medium"], el=e["low"], ch=c["high"], cm=c["medium"], cl=c["low"]))
    sections.append((t["sections"]["summary"], [("ul", ex)]))

    # 2. hotspot table
    rows = []
    for h in hs:
        sm = {s["name"]: s for s in h["supporting_metrics"]}
        utci = (f"{sm['utci_sun_peak_c']['value']:g} / {sm['utci_shade_peak_c']['value']:g}" if "utci_sun_peak_c" in sm and "utci_shade_peak_c" in sm else "—")
        rows.append([str(h["number"]), _types(h), _n(h["area_m2"]), t["severity"].get(h["severity"], h["severity"]), utci,
                     "؛ ".join(t["causes"].get(c["code"], c["code"]) for c in h["likely_causes"]) or x["no_cause"]])
    sections.append((t["sections"]["hotspots"], [("table", x["hotspot_header"], rows)] if rows else [("p", x["no_hotspots"])]))

    # 3. measured options (the Pareto front and separately listed ones, as in the English section 2)
    rows = []
    for h in hs:
        for o in opts.get(h["id"], []):
            if not (o.get("pareto") or o.get("separate")):
                continue
            c = o["cost"]
            cost = _range(c["low"], c["high"], c["currency"]) if c.get("status") == "priced" else x["price_required"]
            conf = f"{t['confidence'].get(o['effect_confidence']['level'], '—')} / {t['confidence'].get((c.get('confidence') or {}).get('level'), '—')}"
            rows.append([str(h["number"]), option_label(o), _effect(o), cost, conf])
    sections.append((t["sections"]["options"], [("table", x["options_header"], rows)] if rows else [("p", x["no_options"])]))

    # 4. next steps
    steps = [x["next_draft"].format(n=h["number"], option=option_label(o)) for h, o in chosen[:5]]
    if any(o["cost"].get("status") != "priced" for _, o in chosen):
        steps.append(x["next_quotes"])
    if any(h.get("provisional_basis") for h in hs):
        steps.append(x["next_approve"])
    checks = (((run.get("module_status") or {}).get("planning_compliance") or {}).get("details") or {}).get("checks") or []
    if hs and (not checks or any(ch["status"] == "not_assessed" for ch in checks)):
        steps.append(x["next_rules"])
    if hs:
        steps.append(x["next_study"].format(n=hs[0]["number"]))
    sections.append((t["sections"]["next"], [("ul", steps or [x["no_steps"]])]))
    return sections
