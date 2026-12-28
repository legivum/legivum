# syntax=docker/dockerfile:1

# Multi-stage build for the Legivum self-host image. The final runtime stage
# ships only the ASP.NET runtime, the published Host, Migrator, and Management
# executables, and the built frontend. No SDK, Node.js, pnpm, source, or tests
# reach the runtime.

# ---------------------------------------------------------------------------
# Stage 1: build the production frontend bundle with pinned Node.js and pnpm.
# ---------------------------------------------------------------------------
FROM node:24.18.0-bookworm-slim@sha256:6f7b03f7c2c8e2e784dcf9295400527b9b1270fd37b7e9a7285cf83b6951452d AS web-build
ENV CI=true
WORKDIR /src
COPY package.json pnpm-lock.yaml pnpm-workspace.yaml ./
COPY apps/web/package.json apps/web/package.json
COPY scripts/check-web-bundle.mjs scripts/check-web-bundle.mjs
# Bound registry fan-out and preserve verified downloads across interrupted
# builds. Script-only manifest changes must not force every package over the
# network again. Lockfile and supply-chain validation remain enabled.
RUN --mount=type=cache,id=legivum-pnpm-store-v11,target=/root/.local/share/pnpm/store \
    --mount=type=cache,id=legivum-pnpm-metadata,target=/root/.cache/pnpm \
    corepack enable \
    && corepack pnpm install --frozen-lockfile --network-concurrency=8
COPY apps/web apps/web
RUN corepack pnpm --filter @legivum/web build

# ---------------------------------------------------------------------------
# Stage 2: restore and publish the Host and Migrator with the pinned SDK.
# ---------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0.100@sha256:c7445f141c04f1a6b454181bd098dcfa606c61ba0bd213d0a702489e5bd4cd71 AS dotnet-build
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1
WORKDIR /src
ARG TARGETARCH
COPY .editorconfig global.json Directory.Build.props Directory.Packages.props Legivum.slnx ./
COPY src src
RUN --mount=type=cache,id=legivum-nuget-packages,target=/root/.nuget/packages \
    case "$TARGETARCH" in amd64) target_rid=linux-x64 ;; arm64) target_rid=linux-arm64 ;; *) exit 1 ;; esac \
    && dotnet restore src/Legivum.Host/Legivum.Host.csproj -r "$target_rid" \
    && dotnet restore src/Legivum.Migrator/Legivum.Migrator.csproj -r "$target_rid" \
    && dotnet restore src/Legivum.Management/Legivum.Management.csproj -r "$target_rid"

# The Host serves the frontend from its web root; place the built bundle there
# before publish so the static assets travel inside the published output.
COPY --from=web-build /src/apps/web/dist src/Legivum.Host/wwwroot
# The migrator models Media rows but never decodes an image, so its published
# output can omit the native decoder. The Host retains its own copy.
RUN --mount=type=cache,id=legivum-nuget-packages,target=/root/.nuget/packages \
    case "$TARGETARCH" in amd64) target_rid=linux-x64 ;; arm64) target_rid=linux-arm64 ;; *) exit 1 ;; esac \
    && dotnet publish src/Legivum.Host/Legivum.Host.csproj \
        --configuration Release \
        --no-restore \
        --runtime "$target_rid" --self-contained false \
        --output /publish/app \
    && dotnet publish src/Legivum.Migrator/Legivum.Migrator.csproj \
        --configuration Release \
        --no-restore \
        --runtime "$target_rid" --self-contained false \
        --output /publish/app/migrator \
    && dotnet publish src/Legivum.Management/Legivum.Management.csproj \
        --configuration Release \
        --no-restore \
        --runtime "$target_rid" --self-contained false \
        --output /publish/app/management \
    && rm /publish/app/migrator/libSkiaSharp.so

# The Migrator and Management carry the same libraries as the Host. Each stays
# complete in its own directory, but a file identical to the Host's becomes a
# hard link to it, so the image holds its bytes once (about 25 MB less). The
# runtime stage must copy the tree in one step: links do not span layers.
RUN for part in migrator management; do \
        for file in "/publish/app/$part"/*; do \
            same="/publish/app/${file##*/}"; \
            if [ -f "$file" ] && [ -f "$same" ] && cmp -s "$file" "$same"; then \
                ln -f "$same" "$file"; \
            fi; \
        done; \
    done

# ---------------------------------------------------------------------------
# Stage 3: the minimal runtime image. Default command starts the Host.
# ---------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7 AS runtime
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_NOLOGO=1

LABEL org.opencontainers.image.title="Legivum" \
      org.opencontainers.image.description="Legivum self-host application image" \
      org.opencontainers.image.licenses="AGPL-3.0-only AND Apache-2.0"

WORKDIR /app
COPY --from=dotnet-build /publish/app ./
# What an installation from a home server's app store runs before the Host. It
# comes with the image, because such a store passes on a single compose file.
COPY --chmod=755 deploy/store/prepare.sh deploy/store/backup-before-update.sh \
     scripts/recovery/artifact.sh scripts/recovery/backup.sh \
     scripts/recovery/verify-artifact.sh ./store/
COPY LICENSE NOTICE /licenses/legivum/
COPY LICENSES /licenses/legivum/LICENSES

# glibc 2.39-0ubuntu8.14 fixes CVE-2026-136270 (high), CVE-2026-146837,
# CVE-2026-146838 and CVE-2026-148716; shadow 1:4.13+dfsg1-4ubuntu3.4 fixes
# CVE-2026-150246 (high). The 10.0.16 runtime image still ships the versions
# before them. Exact versions keep the build reproducible, so the build fails
# when Ubuntu replaces one: read its changelog, then move to it. Remove this
# step once the pinned base image includes the fixes.
RUN apt-get update \
    && apt-get install -y --no-install-recommends --only-upgrade \
        libc6=2.39-0ubuntu8.14 libc-bin=2.39-0ubuntu8.14 \
        login=1:4.13+dfsg1-4ubuntu3.4 passwd=1:4.13+dfsg1-4ubuntu3.4 \
    && rm -rf /var/lib/apt/lists/*

# The Host persists its ASP.NET Core Data Protection key ring here. The read-only
# rootfs makes this the mount point for a persistent named volume, so pre-create
# it owned by the shipped non-root user (UID 1654): a fresh named volume inherits
# this ownership on first mount and the app can write its keys without root.
RUN mkdir -p /var/lib/legivum/data-protection-keys /var/lib/legivum/media/covers \
    && chown -R $APP_UID:$APP_UID /var/lib/legivum \
    && chmod 0750 /var/lib/legivum/media /var/lib/legivum/media/covers

# Run as the non-root user shipped by the .NET runtime image.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet"]
CMD ["Legivum.Host.dll"]
