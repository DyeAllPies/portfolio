# Build from the repo root: docker build -f lakehouse/Dockerfile -t lakehouse .
FROM python:3.12-slim-bookworm
RUN apt-get update \
    && apt-get install -y --no-install-recommends openjdk-17-jre-headless procps \
    && rm -rf /var/lib/apt/lists/*
# With --network none the container hostname does not resolve, so Spark is told where it is.
ENV PYTHONDONTWRITEBYTECODE=1 SPARK_LOCAL_IP=127.0.0.1 SPARK_LOCAL_HOSTNAME=localhost
WORKDIR /repo/lakehouse
COPY lakehouse/requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
# Creating one session here downloads the Delta jar into the image, so a run needs no network.
COPY lakehouse/spark_local.py .
RUN python spark_local.py
COPY lakehouse/ .
COPY analytics/results.csv analytics/check_measures.py /repo/analytics/
CMD ["python", "-m", "pytest", "-q"]
