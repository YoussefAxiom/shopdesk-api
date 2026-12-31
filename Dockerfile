FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY ShopDesk.sln ./
COPY src/ShopDesk.Api/ShopDesk.Api.csproj src/ShopDesk.Api/
RUN dotnet restore src/ShopDesk.Api/ShopDesk.Api.csproj

COPY src/ src/
RUN dotnet publish src/ShopDesk.Api/ShopDesk.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
# System SQLite, not the bundled native binary: the bundled one carries
# CVE-2025-6965 and has no patched release. See README "Known advisories".
RUN apt-get update \
    && apt-get install -y --no-install-recommends libsqlite3-0 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
ENV DOTNET_RUNNING_IN_CONTAINER=true
COPY --from=build /app/publish .
EXPOSE 8080
ENTRYPOINT ["dotnet", "ShopDesk.Api.dll"]
