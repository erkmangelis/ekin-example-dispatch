# syntax=docker/dockerfile:1
# Multi-arch build: docker buildx build --platform linux/amd64,linux/arm64 .
# The SDK stage runs on the build machine's own architecture and cross-publishes for the target.

# Base images are pinned by digest, so a build gets the same bytes until Dependabot proposes the
# next .NET 10 patch (it keeps the tag and moves the digest).
# The web app (web/) is built once, on the build machine's own architecture: its output is plain
# files, the same for every target. npm ci installs exactly what package-lock.json lists.
FROM --platform=$BUILDPLATFORM node:24-alpine@sha256:deb5d6677935319519001805859a80efb24b45a7e9e291f574809f3b938eba6f AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY web/ ./
RUN npm run build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
ARG TARGETARCH
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Dispatch.Analyzers/Dispatch.Analyzers.csproj src/Dispatch.Analyzers/
COPY src/Dispatch.Analyzers.CodeFixes/Dispatch.Analyzers.CodeFixes.csproj src/Dispatch.Analyzers.CodeFixes/
COPY src/Dispatch.Api/Dispatch.Api.csproj src/Dispatch.Api/
COPY src/Dispatch.SharedKernel/Dispatch.SharedKernel.csproj src/Dispatch.SharedKernel/
COPY src/Modules/Fleet/Dispatch.Modules.Fleet/Dispatch.Modules.Fleet.csproj src/Modules/Fleet/Dispatch.Modules.Fleet/
COPY src/Modules/Fleet/Dispatch.Modules.Fleet.Contracts/Dispatch.Modules.Fleet.Contracts.csproj src/Modules/Fleet/Dispatch.Modules.Fleet.Contracts/
COPY src/Modules/Parcels/Dispatch.Modules.Parcels/Dispatch.Modules.Parcels.csproj src/Modules/Parcels/Dispatch.Modules.Parcels/
COPY src/Modules/Parcels/Dispatch.Modules.Parcels.Contracts/Dispatch.Modules.Parcels.Contracts.csproj src/Modules/Parcels/Dispatch.Modules.Parcels.Contracts/
COPY src/Dispatch.Worker/Dispatch.Worker.csproj src/Dispatch.Worker/
# Restoring the worker restores the API it references.
RUN dotnet restore src/Dispatch.Worker/Dispatch.Worker.csproj -a $TARGETARCH
COPY .editorconfig ./
COPY src/ src/
COPY --from=web /src/src/Dispatch.Api/wwwroot src/Dispatch.Api/wwwroot
RUN dotnet publish src/Dispatch.Api/Dispatch.Api.csproj -c Release -a $TARGETARCH --no-restore -o /app/publish -p:UseAppHost=false

# Migration bundle: a single executable that applies pending migrations, run before the API starts.
FROM build AS bundle
ARG TARGETARCH
COPY .config/dotnet-tools.json .config/
RUN dotnet tool restore
# One bundle per context: the app's tables, then each feature's (see Data/ModuleDatabase.cs).
RUN RID="linux-$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH")" \
    && dotnet ef migrations bundle --project src/Dispatch.Api --configuration Release --context AppDbContext \
       --target-runtime "$RID" --self-contained --output /app/efbundle
RUN RID="linux-$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH")" \
    && dotnet ef migrations bundle --project src/Dispatch.Api --configuration Release --context NotificationsDbContext \
       --target-runtime "$RID" --self-contained --output /app/efbundle-notifications
RUN RID="linux-$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH")" \
    && dotnet ef migrations bundle --project src/Dispatch.Api --configuration Release --context WebhooksDbContext \
       --target-runtime "$RID" --self-contained --output /app/efbundle-webhooks
RUN RID="linux-$([ "$TARGETARCH" = "amd64" ] && echo x64 || echo "$TARGETARCH")" \
    && dotnet ef migrations bundle --project src/Dispatch.Api --configuration Release --context SearchDbContext \
       --target-runtime "$RID" --self-contained --output /app/efbundle-search

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0@sha256:14ef568e29509363c849d0817d7cce71220d0c8b14d30911546320c956c09329 AS migrator
COPY --from=bundle /app/efbundle* /app/
USER $APP_UID
# The app's bundle first, then each feature's; the first that fails stops the rest.
ENTRYPOINT ["/bin/sh", "-c", "for bundle in /app/efbundle /app/efbundle-*; do \"$bundle\" || exit 1; done"]

FROM build AS worker-build
ARG TARGETARCH
RUN dotnet publish src/Dispatch.Worker/Dispatch.Worker.csproj -c Release -a $TARGETARCH --no-restore -o /app/worker -p:UseAppHost=false

# The worker image: runs the jobs the API queues. Build it with --target worker.
FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS worker
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
COPY --from=worker-build /app/worker .
USER $APP_UID
ENTRYPOINT ["dotnet", "Dispatch.Worker.dll"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS final
WORKDIR /app
# 8080 for HTTP/1.1 and 8081 for gRPC (HTTP/2 without TLS); see docs/grpc.md.
ENV ASPNETCORE_HTTP_PORTS=8080;8081
EXPOSE 8080 8081
COPY --from=build /app/publish .
# Runs as the image's non-root "app" user.
USER $APP_UID
ENTRYPOINT ["dotnet", "Dispatch.Api.dll"]
