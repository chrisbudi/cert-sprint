# syntax=docker/dockerfile:1
# ---- frontend (built once on the build host, output is arch-independent)
FROM --platform=$BUILDPLATFORM node:22-alpine AS web
WORKDIR /web
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY frontend/ ./
RUN npm run build

# ---- backend (cross-compiled for TARGETARCH)
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:8.0 AS api
ARG TARGETARCH
WORKDIR /src
COPY backend/CertSprint.Api/CertSprint.Api.csproj CertSprint.Api/
RUN dotnet restore CertSprint.Api/CertSprint.Api.csproj -a $TARGETARCH
COPY backend/CertSprint.Api/ CertSprint.Api/
RUN dotnet publish CertSprint.Api/CertSprint.Api.csproj -c Release -a $TARGETARCH --no-restore -o /out /p:UseAppHost=false
COPY --from=web /web/dist /out/wwwroot

# ---- runtime
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
ENV DOTNET_gcServer=0 DOTNET_GCHeapHardLimitPercent=0x46
COPY --from=api /out ./
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "CertSprint.Api.dll"]
