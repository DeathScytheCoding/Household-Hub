# Build and publish the app without carrying the SDK into the runtime image.
# Base images are pinned by digest. Dependabot proposes newer ones.
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src
COPY HouseholdHub/HouseholdHub.csproj HouseholdHub/
COPY HouseholdHub/packages.lock.json HouseholdHub/
RUN dotnet restore HouseholdHub/HouseholdHub.csproj --locked-mode
COPY HouseholdHub/ HouseholdHub/
RUN dotnet publish HouseholdHub/HouseholdHub.csproj -c Release -o /out --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS runtime
# This MCR base tracks Ubuntu security updates; an exact package revision pin
# becomes unavailable as the base advances, so install its current patched candidate.
# hadolint ignore=DL3008
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 tzdata \
    && rm -rf /var/lib/apt/lists/*
# A new page files volume takes its ownership from this folder.
RUN install -d -o app -g app -m 0700 /data/page-files
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0
COPY --from=build --chown=app:app /out/ ./
ARG SOURCE_REVISION=unknown
LABEL org.opencontainers.image.source="https://github.com/DeathScytheCoding/Personal-Tracker" \
      org.opencontainers.image.revision="${SOURCE_REVISION}"
# The base image defines this account, and nothing here depends on its number.
# hadolint ignore=DL3066
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "HouseholdHub.dll"]
