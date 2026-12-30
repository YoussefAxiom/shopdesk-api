FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY ShopDesk.sln ./
COPY src/ShopDesk.Api/ShopDesk.Api.csproj src/ShopDesk.Api/
RUN dotnet restore src/ShopDesk.Api/ShopDesk.Api.csproj

COPY src/ src/
RUN dotnet publish src/ShopDesk.Api/ShopDesk.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
ENV DOTNET_RUNNING_IN_CONTAINER=true
COPY --from=build /app/publish .
EXPOSE 8080
ENTRYPOINT ["dotnet", "ShopDesk.Api.dll"]
