# syntax=docker/dockerfile:1
# Image của Worker = chạy job Hangfire + ffmpeg + Python (uv) cho cluster.py + efbundle (lệnh migrate DB).
# Build từ thư mục gốc repo:  docker build -f deploy/worker.Dockerfile .

# ---------- Tầng 1: build Worker + efbundle ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src/backend
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/TrendHub.slnx backend/dotnet-tools.json ./
COPY backend/src/ src/
RUN dotnet publish src/TrendHub.Worker -c Release -o /out
# efbundle: 1 file chạy migration (Bước 2). Build cùng kiến trúc CPU với image → chạy được ngay trong image này.
RUN dotnet tool restore \
 && dotnet ef migrations bundle --project src/TrendHub.Infrastructure --startup-project src/TrendHub.Infrastructure \
      --configuration Release --output /out/efbundle --force

# ---------- Tầng 2: image chạy thật ----------
FROM mcr.microsoft.com/dotnet/runtime:10.0
# ffmpeg: cắt khung hình + đếm cắt cảnh (Bước 7). libgomp1: thư viện đa luồng mà whisper.cpp cần.
RUN apt-get update \
 && apt-get install -y --no-install-recommends ffmpeg libgomp1 ca-certificates \
 && rm -rf /var/lib/apt/lists/*
# uv (quản lý Python) lấy thẳng từ image chính thức của Astral — không cần cài Python hệ thống
COPY --from=ghcr.io/astral-sh/uv:0.9 /uv /usr/local/bin/uv

# Python + thư viện cho cluster.py cài SẴN lúc build → lần chạy từ điển đầu tiên không phải tải ~300 MB
ENV UV_PYTHON_INSTALL_DIR=/opt/python \
    UV_CACHE_DIR=/tmp/uv-cache \
    UV_PROJECT_ENVIRONMENT=/opt/analysis/.venv \
    UV_FROZEN=1 \
    UV_NO_PROGRESS=1
WORKDIR /opt/analysis
COPY analysis/pyproject.toml analysis/uv.lock analysis/.python-version ./
RUN uv sync --no-install-project && rm -rf /tmp/uv-cache
COPY analysis/cluster.py ./

WORKDIR /app
COPY --from=build /out ./
# /models: model Whisper (~140 MB) + model nhúng câu (~70 MB). Gắn volume vào đây → tải 1 lần, giữ qua mọi lần build lại.
RUN mkdir -p /models && chown -R app:app /models /opt/analysis
ENV DOTNET_ENVIRONMENT=Production \
    Analysis__WhisperModelPath=/models/ggml-base.en.bin \
    TRENDHUB_EMBED_CACHE=/models/fastembed \
    Dictionary__AnalysisDir=/opt/analysis \
    HOME=/home/app
USER app
ENTRYPOINT ["dotnet", "TrendHub.Worker.dll"]
