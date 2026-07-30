FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY apps/worker/Switchyard.Worker.csproj apps/worker/
RUN dotnet restore apps/worker/Switchyard.Worker.csproj -p:NuGetAudit=false
COPY apps/worker apps/worker
RUN dotnet publish apps/worker/Switchyard.Worker.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "Switchyard.Worker.dll"]
