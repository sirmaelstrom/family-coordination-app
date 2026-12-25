# Stage 1: Build the SvelteKit SPA shell (de-Blazor WP-12: the app's entire UI).
# A full SvelteKit app (adapter-static) that emits ./build/ (SPA fallback index.html +
# fingerprinted _app/ assets + static/ manifest + service worker), which the .NET stage
# copies into wwwroot/ so ASP.NET serves it at the site root.
# Node 22 LTS: SvelteKit 3 requires Node >=22.17 (frontend/app/package.json engines).
FROM node:22-alpine AS app-spa-node-build
WORKDIR /frontend
COPY frontend/app/package.json frontend/app/package-lock.json* ./
RUN if [ -f package-lock.json ]; then npm ci; else npm install --no-audit --no-fund; fi
COPY frontend/app/ ./
RUN npm run build

# Stage 2: Build the .NET app.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project file and restore dependencies
COPY src/FamilyCoordinationApp/FamilyCoordinationApp.csproj ./FamilyCoordinationApp/
# One runtime: without it, publish also ships the image library's native files for every other platform (470 MB).
RUN dotnet restore FamilyCoordinationApp/FamilyCoordinationApp.csproj -r linux-x64

# Copy source and the SPA build output (served at root)
COPY src/FamilyCoordinationApp/ ./FamilyCoordinationApp/
COPY --from=app-spa-node-build /frontend/build/ ./FamilyCoordinationApp/wwwroot/

# Explicitly set working directory to project folder before publish
WORKDIR /src/FamilyCoordinationApp
RUN dotnet publish \
    -c Release \
    -r linux-x64 --self-contained false \
    -o /app/publish
RUN echo "=== Checking publish output ===" && \
    ls -la /app/publish/wwwroot/ && \
    echo "=== Checking for the SPA shell ===" && \
    ls -la /app/publish/wwwroot/_app/ >/dev/null && test -f /app/publish/wwwroot/index.html \
    || (echo "ERROR: SPA build output missing from wwwroot" && exit 1)

# yt-dlp download stage. Uses alpine so we avoid the Debian base image's
# apt sources, which have been flaky on the trixie transition (libcurl4t64
# unmet deps). Alpine's apk is reliable and we just need the binary.
# Pinned by version and SHA-256 (the release's SHA2-256SUMS entry for yt-dlp_linux), so a build
# never runs an unreviewed binary. .github/workflows/ytdlp-pin.yml checks weekly that the pin still
# matches upstream and is not stale; bump both lines together.
FROM alpine:3.20 AS ytdlp-downloader
ARG YTDLP_VERSION=2026.12.12
ARG YTDLP_SHA256=57fb976d662123be366065e364f0f4a8924007c2988c7b1ca3b309201333cc7a
RUN apk add --no-cache curl ca-certificates \
    && curl -fsSL -o /yt-dlp \
       "https://github.com/yt-dlp/yt-dlp/releases/download/${YTDLP_VERSION}/yt-dlp_linux" \
    && echo "${YTDLP_SHA256}  /yt-dlp" | sha256sum -c - \
    && chmod 0755 /yt-dlp

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app

# Pull in the pinned yt-dlp from the alpine downloader.
COPY --from=ytdlp-downloader /yt-dlp /usr/local/bin/yt-dlp

# Copy published app
COPY --from=build /app/publish .

# Run as the base image's non-root `app` user (uid/gid 1654). It owns only the directories it writes:
# logs, uploads and the DataProtection keyring (Program.cs keeps keys under the user profile, so
# /home/app/.aspnet). In production these are host bind mounts, whose host permissions must grant
# uid 1654 access (docs/deploy.md); ownership in the image does not reach a mounted directory.
RUN mkdir -p /app/logs /app/wwwroot/uploads /home/app/.aspnet/DataProtection-Keys \
    && chown app:app /app/logs /app/wwwroot/uploads /home/app/.aspnet /home/app/.aspnet/DataProtection-Keys
USER app

# Set environment variables
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

# The commit this image is built from, served at /health/version (publish.yml passes it).
ARG FCA_BUILD_SHA=unknown
ENV FCA_BUILD_SHA=$FCA_BUILD_SHA

# Expose port
EXPOSE 8080

# Health check — uses /dev/tcp to avoid curl/wget dependency in slim images
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
    CMD bash -c '</dev/tcp/localhost/8080' || exit 1

ENTRYPOINT ["dotnet", "FamilyCoordinationApp.dll"]
