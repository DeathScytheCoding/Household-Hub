# Build and publish the app without carrying the SDK into the runtime image.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY HouseholdHub/HouseholdHub.csproj HouseholdHub/
COPY HouseholdHub/packages.lock.json HouseholdHub/
RUN dotnet restore HouseholdHub/HouseholdHub.csproj --locked-mode
COPY HouseholdHub/ HouseholdHub/
RUN dotnet publish HouseholdHub/HouseholdHub.csproj -c Release -o /out --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2=1.20.1-6ubuntu2.10 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_EnableDiagnostics=0
COPY --from=build --chown=app:app /out/ ./
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "HouseholdHub.dll"]
