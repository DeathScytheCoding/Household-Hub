# Build and publish the app without carrying the SDK into the runtime image.
# Base images are pinned by digest. Dependabot proposes newer ones.
FROM mcr.microsoft.com/dotnet/sdk:11.0@sha256:d50f6bd1a60bcc7a16eb0ea542e5663a7ddba5308a35f106c53e5c4465873831 AS build
WORKDIR /src
COPY HouseholdHub/HouseholdHub.csproj HouseholdHub/
COPY HouseholdHub/packages.lock.json HouseholdHub/
RUN dotnet restore HouseholdHub/HouseholdHub.csproj --locked-mode
COPY HouseholdHub/ HouseholdHub/
RUN dotnet publish HouseholdHub/HouseholdHub.csproj -c Release -o /out --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0@sha256:7307feb1b08419ff3d001b9f0280fbc090f5ec31f8de3caddac5b460e9e284a9 AS runtime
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
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "HouseholdHub.dll"]
