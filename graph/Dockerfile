FROM python:3.13-slim
WORKDIR /app
COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
COPY labgraph ./labgraph
RUN useradd --no-create-home --shell /usr/sbin/nologin app
USER app
ENTRYPOINT ["python", "-m", "labgraph"]
