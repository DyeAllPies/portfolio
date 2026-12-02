FROM python:3.13-slim
RUN apt-get update && apt-get install -y --no-install-recommends libgomp1 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
COPY turnaround/ turnaround/
COPY model.joblib .
EXPOSE 8100
CMD ["uvicorn", "turnaround.app:app", "--host", "0.0.0.0", "--port", "8100"]
