"""The service's OpenAPI document, built from the routes (written to schemas/service_openapi.json by
`python -m urbanova.engine schema`). Built with a placeholder key: no real key is needed or written."""

from __future__ import annotations


def openapi_document() -> dict:
    from .app import create_app

    return create_app(mode="mock", keys=["x" * 32]).openapi()
