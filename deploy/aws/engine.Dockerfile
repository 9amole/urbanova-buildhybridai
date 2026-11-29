# The URBANOVA engine for the hosted competition stack: the same image as ai-engine/docker/Dockerfile, plus the
# web/ folder that the engine's workflow API (python -m urbanova.main) serves. Build context: ai-engine/.
ARG BASE=python:3.11.17-slim-bookworm@sha256:f06d01d4ba3f8ad5af45a3ec87df19c1d317d8e8961edc0fabda61811af6f7cf
FROM ${BASE} AS build
WORKDIR /src
COPY requirements.txt .
RUN grep -v -E '^\s*pytest' requirements.txt > requirements.runtime.txt \
 && pip wheel --no-cache-dir --wheel-dir /wheels -r requirements.runtime.txt

FROM ${BASE} AS runtime
RUN apt-get update \
 && apt-get install -y --no-install-recommends tesseract-ocr tesseract-ocr-ara tesseract-ocr-eng \
 && rm -rf /var/lib/apt/lists/*
COPY --from=build /wheels /wheels
COPY --from=build /src/requirements.runtime.txt /tmp/requirements.runtime.txt
RUN pip install --no-cache-dir --no-index --find-links /wheels -r /tmp/requirements.runtime.txt \
 && rm -rf /wheels /tmp/requirements.runtime.txt
WORKDIR /app
COPY urbanova ./urbanova
COPY examples/service ./examples/service
COPY web ./web
RUN useradd --uid 10001 --no-create-home --shell /usr/sbin/nologin urbanova \
 && mkdir -p /var/lib/urbanova && chown urbanova /var/lib/urbanova
ENV URBANOVA_SERVICE_MODE=live URBANOVA_DATA_DIR=/var/lib/urbanova URBANOVA_OUTPUT_ROOT=/tmp \
    PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1 PYTHONPATH=/app MPLCONFIGDIR=/tmp/matplotlib \
    XDG_CACHE_HOME=/tmp/cache NUMBA_CACHE_DIR=/tmp/numba HOME=/tmp
USER 10001
CMD ["python", "-m", "urbanova.service"]
