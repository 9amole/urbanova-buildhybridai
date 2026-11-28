"""What the AI layer uses and would cost (S18), measured from the request log, not estimated.

Reads `provider_logs` (language-model calls log tokens_in, tokens_out and the asking feature since S18) and reports,
per day, feature and model: calls, failures and tokens; then what those tokens would cost at paid per-million-token
prices. The default prices below are ASSUMPTIONS to check on each provider's pricing page; override them with
--price=model:input:output (US$ per million tokens). Free-tier use costs nothing today; the cost column answers
"what would this cost on a paid plan, per active user?".

    python scripts/ai_cost_report.py [--days=30] [--price=openai/gpt-oss-120b:0.15:0.75 ...]   (URBANOVA_DATA_DIR as the app)
"""

from __future__ import annotations

import sys
from collections import defaultdict
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))

from urbanova import db  # noqa: E402

# Assumed paid prices, US$ per million tokens (input, output). Check before quoting them.
PRICES = {"openai/gpt-oss-120b": (0.15, 0.75), "openai/gpt-oss-20b": (0.075, 0.30), "qwen/qwen3.8-27b": (0.29, 0.59), "gpt-5.4-mini": (0.75, 4.50)}
LLM_PROVIDERS = ("groq", "openrouter", "ollama", "openai")


def report(days: int = 30, prices: dict | None = None) -> dict:
    prices = {**PRICES, **(prices or {})}
    since = (datetime.now(timezone.utc) - timedelta(days=days)).isoformat()
    rows = [r for r in db.select("provider_logs", "at >= ?", [since]) if r.get("provider") in LLM_PROVIDERS]
    agg = defaultdict(lambda: {"calls": 0, "failures": 0, "tokens_in": 0, "tokens_out": 0, "cost_usd": 0.0})
    for r in rows:
        model = (r.get("message") or "").removeprefix("model ") if (r.get("message") or "").startswith("model ") else "?"
        k = (r["at"][:10], r.get("purpose") or "?", f"{r['provider']}:{model}")
        a = agg[k]
        a["calls"] += 1
        if r.get("outcome") != "ok":
            a["failures"] += 1
            continue
        ti, to = int(r.get("tokens_in") or 0), int(r.get("tokens_out") or 0)
        a["tokens_in"] += ti
        a["tokens_out"] += to
        pin, pout = prices.get(model, (0.0, 0.0))
        a["cost_usd"] += ti / 1e6 * pin + to / 1e6 * pout
    # Active users: anyone who used the results chat (created_by) or the help assistant (user_id) in the period.
    users = {r.get("created_by") or r.get("user_id") for t in ("chat_messages", "support_messages") for r in db.select(t, "created_at >= ?", [since])}
    users.discard(None)
    total = {k: sum(v[k] for v in agg.values()) for k in ("calls", "failures", "tokens_in", "tokens_out", "cost_usd")}
    return {"days": days, "rows": {" | ".join(k): v for k, v in sorted(agg.items())}, "total": total, "active_users": len(users),
            "cost_per_active_user_usd": round(total["cost_usd"] / len(users), 4) if users else None, "prices_assumed": prices}


def main() -> None:
    opts = dict(a.split("=", 1) for a in sys.argv[1:] if a.startswith("--") and "=" in a)
    prices = {}
    for a in sys.argv[1:]:
        if a.startswith("--price="):
            m, pin, pout = a.split("=", 1)[1].rsplit(":", 2)
            prices[m] = (float(pin), float(pout))
    r = report(int(opts.get("--days", 30)), prices)
    print(f"Last {r['days']} days — language-model calls by day, feature and model")
    print("| Day | Feature | Model | Calls | Failed | Tokens in | Tokens out | Cost at paid prices (US$) |\n|---|---|---|---|---|---|---|---|")
    for k, v in r["rows"].items():
        print(f"| {k.replace(' | ', ' | ')} | {v['calls']} | {v['failures']} | {v['tokens_in']:,} | {v['tokens_out']:,} | {v['cost_usd']:.4f} |")
    t = r["total"]
    print(f"\nTotal: {t['calls']} calls ({t['failures']} failed), {t['tokens_in']:,} tokens in, {t['tokens_out']:,} out → "
          f"US$ {t['cost_usd']:.4f} at the assumed paid prices; {r['active_users']} active user(s)"
          + (f", US$ {r['cost_per_active_user_usd']} per active user." if r["cost_per_active_user_usd"] is not None else "."))
    print("Free tier today: US$ 0. Prices are assumptions (PRICES in this script); calls before S18 have no token counts.")


if __name__ == "__main__":
    main()
