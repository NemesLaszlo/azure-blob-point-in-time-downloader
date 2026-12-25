# syntax=docker/dockerfile:1
# Builds on the machine's own architecture for any target: docker buildx build --platform linux/amd64,linux/arm64 .
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
ARG TARGETARCH
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY Blobdl/Blobdl.csproj Blobdl/
RUN dotnet restore Blobdl --os linux --arch $TARGETARCH
COPY Blobdl Blobdl
RUN dotnet publish Blobdl --os linux --arch $TARGETARCH --no-restore -p:InvariantGlobalization=false -o /app

# No shell and no package manager. "extra" has the Unicode data that blobdl needs to compare names with accents. APP_UID is the image's user without rights, 1654.
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-noble-chiseled-extra
COPY --from=build /app/blobdl /usr/local/bin/blobdl
USER $APP_UID
ENTRYPOINT ["blobdl"]
