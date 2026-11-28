# URBANOVA engine service (S20, ADR-003). Built, tested and published by CI (.github/workflows/ci.yml).
#
#   docker run --read-only --tmpfs /tmp -v urbanova-data:/var/lib/urbanova -p 8080:8080 \
#     -e URBANOVA_SERVICE_KEYS=<key of 32+ characters> ghcr.io/urbanoova/urbanova-engine:<tag>
#
# Base image pinned by digest: python 3.11.17-slim-bookworm, published 21 Oct 2026 (at least 14 days old when pinned).
ARG BASE=python:3.11.17-slim-bookworm@sha256:f06d01d4ba3f8ad5af45a3ec87df19c1d317d8e8961edc0fabda61811af6f7cf

# ------------------------------------------------------------------ build: wheels for every pinned dependency
FROM ${BASE} AS build
WORKDIR /src
COPY requirements.txt .
RUN grep -v -E '^\s*pytest' requirements.txt > requirements.runtime.txt \
 && pip wheel --no-cache-dir --wheel-dir /wheels -r requirements.runtime.txt

# ------------------------------------------------------------------ runtime
FROM ${BASE} AS runtime
LABEL org.opencontainers.image.title="urbanova-engine" \
      org.opencontainers.image.description="URBANOVA engine service: heat analysis, plan and rule extraction, AI answers and reports (contract 2.0)" \
      org.opencontainers.image.source="https://github.com/Urbanoova/urbanova-1.1"

# Tesseract with Arabic and English for scanned planning documents; nothing else from apt.
RUN apt-get update \
 && apt-get install -y --no-install-recommends tesseract-ocr tesseract-ocr-ara tesseract-ocr-eng \
 && rm -rf /var/lib/apt/lists/*

COPY --from=build /wheels /wheels
COPY --from=build /src/requirements.runtime.txt /tmp/requirements.runtime.txt
RUN pip install --no-cache-dir --no-index --find-links /wheels -r /tmp/requirements.runtime.txt \
 && rm -rf /wheels /tmp/requirements.runtime.txt

# The application: package (config, model card and model, fonts) and the examples for mock mode. Owned by root, so the
# service user cannot change it.
WORKDIR /app
COPY urbanova ./urbanova
COPY examples/service ./examples/service

RUN useradd --uid 10001 --no-create-home --shell /usr/sbin/nologin urbanova \
 && mkdir -p /var/lib/urbanova && chown urbanova /var/lib/urbanova

# Writable places only: /tmp (work folders and library caches) and /var/lib/urbanova (the two caches and a local FileStore).
ENV URBANOVA_SERVICE_MODE=live \
    URBANOVA_DATA_DIR=/var/lib/urbanova \
    URBANOVA_OUTPUT_ROOT=/tmp \
    PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    PYTHONPATH=/app \
    MPLCONFIGDIR=/tmp/matplotlib \
    XDG_CACHE_HOME=/tmp/cache \
    NUMBA_CACHE_DIR=/tmp/numba \
    HOME=/tmp

USER 10001
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=40s --retries=3 \
  CMD ["python", "-c", "import urllib.request,sys; sys.exit(0 if urllib.request.urlopen('http://127.0.0.1:8080/internal/health', timeout=4).status == 200 else 1)"]
CMD ["python", "-m", "urbanova.service"]
