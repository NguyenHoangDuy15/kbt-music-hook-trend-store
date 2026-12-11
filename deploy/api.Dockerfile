# syntax=docker/dockerfile:1
# Image của Api = API .NET + trang web React (đã build) trong cùng 1 container, cùng 1 cổng.
# Build từ thư mục gốc repo:  docker build -f deploy/api.Dockerfile .
# (Thường không gọi tay: deploy/compose.yml tự build.)

# ---------- Tầng 1: build web React ra file tĩnh (HTML/JS/CSS) ----------
FROM node:24-bookworm-slim AS web
WORKDIR /src/frontend
RUN npm install -g pnpm@12.29.0
# Chép file khai báo thư viện TRƯỚC code → đổi code mà không đổi thư viện thì Docker dùng lại lớp cache "pnpm install"
COPY frontend/package.json frontend/pnpm-lock.yaml ./
RUN pnpm install --frozen-lockfile
COPY frontend/ ./
RUN pnpm build

# ---------- Tầng 2: build API .NET ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src/backend
COPY backend/Directory.Build.props backend/Directory.Packages.props backend/TrendHub.slnx ./
COPY backend/src/ src/
# OpenApiGenerateDocuments=false: bỏ bước tự ghi openapi.json lúc build (chỉ cần trên máy dev)
RUN dotnet publish src/TrendHub.Api -c Release -o /out -p:OpenApiGenerateDocuments=false

# ---------- Tầng 3: image chạy thật — chỉ có runtime ASP.NET, không có SDK/Node/mã nguồn ----------
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /out ./
COPY --from=web /src/frontend/dist ./wwwroot
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
# Chạy bằng user thường "app" (có sẵn trong image .NET), không phải root → bị khai thác cũng khó leo quyền
USER app
ENTRYPOINT ["dotnet", "TrendHub.Api.dll"]
