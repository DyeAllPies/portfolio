# Build from the repo root: docker build -t lab-geo geo
FROM python:3.13-slim
ENV PYTHONDONTWRITEBYTECODE=1
WORKDIR /geo
COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt
# Build the font cache now, so the notebook's first run does not log it as stderr output.
RUN python -c "import matplotlib.font_manager"
COPY . .
CMD ["python", "-m", "pytest", "-q"]
