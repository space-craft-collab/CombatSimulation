# syntax=docker/dockerfile:1

# The backend's container image: the web host with its silo
# (ADR-0001, ADR-0002).
#
#   docker build -t orleans-monster-arena .

# Build, with the SDK. Everything here stays behind.
FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble AS build
ARG TARGETARCH=amd64
WORKDIR /source

# The project files alone first: the packages are restored again
# only when one of these files changes, not with every source file.
# .editorconfig is part of the build: it sets the analyzer rules,
# and warnings are errors.
COPY .editorconfig global.json Directory.Build.props Directory.Packages.props ./
COPY --parents src/*/*.csproj ./
# Map Docker's TARGETARCH (amd64, arm64) to .NET's RID so ARM64
# builds do not bundle linux-x64 native libraries.
RUN case "$TARGETARCH" in \
      amd64|"") rid=linux-x64 ;; \
      arm64) rid=linux-arm64 ;; \
      *) echo "Unsupported TARGETARCH: $TARGETARCH" >&2; exit 1 ;; \
    esac \
    && dotnet restore src/AppHost --runtime "$rid"

COPY src ./src
RUN case "$TARGETARCH" in \
      amd64|"") rid=linux-x64 ;; \
      arm64) rid=linux-arm64 ;; \
      *) echo "Unsupported TARGETARCH: $TARGETARCH" >&2; exit 1 ;; \
    esac \
    && dotnet publish src/AppHost --no-restore --configuration Release \
      --runtime "$rid" --no-self-contained --output /app

# Runtime: ASP.NET Core and the app, without shell or package
# manager. "extra" brings the culture data SQL Server's client
# needs.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled-extra AS runtime
WORKDIR /app
COPY --from=build /app ./
USER $APP_UID
EXPOSE 8080
# The exec form makes the host process 1, so it gets the stop signal
# itself and the silo signs off from the cluster.
ENTRYPOINT ["dotnet", "AppHost.dll"]
