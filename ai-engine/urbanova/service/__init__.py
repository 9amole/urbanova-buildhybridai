"""URBANOVA engine as a private internal HTTP service (S20, ADR-003): contract 2.0.

    python -m urbanova.service            (URBANOVA_SERVICE_MODE=mock | live, URBANOVA_SERVICE_KEYS=...)

Separate from the prototype web app (urbanova/api.py): no users, no sessions, no database. The backend's job worker
calls it with X-Service-Key. See docs/INTEGRATION_CONTRACT.md §1 and docs/SERVICE.md.
"""
