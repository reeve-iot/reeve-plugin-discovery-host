# syntax=docker/dockerfile:1@sha256:572cebbc2b15e6f84c077742952674889cb63cd5e9b80abdffcbe587b6f19183

FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src

COPY nuget.config Directory.Build.props Directory.Build.targets ./
COPY tools/third-party-notices/ tools/third-party-notices/
COPY services/Reeve.Discovery.Host/ services/Reeve.Discovery.Host/

RUN dotnet publish services/Reeve.Discovery.Host/Reeve.Discovery.Host.csproj \
    -c Release \
    -o /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:7307feb1b08419ff3d001b9f0280fbc090f5ec31f8de3caddac5b460e9e284a9 AS final

ARG VERSION=dev

LABEL org.opencontainers.image.title="Reeve Discovery Host scanner" \
      org.opencontainers.image.description="Per-node SSDP, USB and GPU scanner for the Reeve Discovery Host plugin." \
      org.opencontainers.image.source="https://github.com/reeve-iot/reeve-plugin-discovery-host" \
      org.opencontainers.image.version="${VERSION}" \
      org.opencontainers.image.licenses="MIT"

COPY LICENSE /usr/share/licenses/reeve/LICENSE

RUN --mount=type=bind,source=tools/third-party-notices/os-packages.sh,target=/tmp/os-packages.sh \
    sh /tmp/os-packages.sh /usr/share/doc/reeve/OS-PACKAGES.md

WORKDIR /app
COPY --from=build /app/publish .
RUN printf '%s\n' \
        '' \
        '## Operating system packages and .NET' \
        '' \
        'The operating system packages of this image, with their licences and the written offer' \
        'for their source code, are listed in `/usr/share/doc/reeve/OS-PACKAGES.md`. The .NET runtime of the base' \
        'image carries its licence in `/usr/share/dotnet/LICENSE.txt` and its third-party notices in' \
        '`/usr/share/dotnet/ThirdPartyNotices.txt`.' \
        >> /app/THIRD-PARTY-NOTICES.md \
    && { groupadd -g 20 dialout 2>/dev/null || true; } \
    && useradd -u 2000 -g dialout -M -s /sbin/nologin discovery-host

USER 2000

ENTRYPOINT ["dotnet", "Reeve.Discovery.Host.dll"]
