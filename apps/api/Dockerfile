FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Switchyard.slnx ./
COPY apps/api/Switchyard.Api.csproj apps/api/
RUN dotnet restore apps/api/Switchyard.Api.csproj -p:NuGetAudit=false
COPY apps/api apps/api
RUN dotnet publish apps/api/Switchyard.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
RUN mkdir -p /data/mail && chown "$APP_UID:$APP_UID" /data/mail
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Switchyard.Api.dll"]
