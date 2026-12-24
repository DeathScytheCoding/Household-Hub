# Build and publish the app without carrying the SDK into the runtime image.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY HouseholdHub/HouseholdHub.csproj HouseholdHub/
COPY HouseholdHub/packages.lock.json HouseholdHub/
RUN dotnet restore HouseholdHub/HouseholdHub.csproj --locked-mode
COPY HouseholdHub/ HouseholdHub/
RUN dotnet publish HouseholdHub/HouseholdHub.csproj -c Release -o /out --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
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
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "HouseholdHub.dll"]
