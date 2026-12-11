FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY global.json Directory.Build.props FoodLoop.slnx ./
COPY src/FoodLoop.SharedKernel/FoodLoop.SharedKernel.csproj src/FoodLoop.SharedKernel/
COPY src/FoodLoop.Infrastructure/FoodLoop.Infrastructure.csproj src/FoodLoop.Infrastructure/
COPY src/FoodLoop.Api/FoodLoop.Api.csproj src/FoodLoop.Api/
COPY src/Modules/FoodLoop.Modules.Identity/FoodLoop.Modules.Identity.csproj src/Modules/FoodLoop.Modules.Identity/
COPY src/Modules/FoodLoop.Modules.Organizations/FoodLoop.Modules.Organizations.csproj src/Modules/FoodLoop.Modules.Organizations/
COPY src/Modules/FoodLoop.Modules.Offers/FoodLoop.Modules.Offers.csproj src/Modules/FoodLoop.Modules.Offers/
COPY src/Modules/FoodLoop.Modules.Safety/FoodLoop.Modules.Safety.csproj src/Modules/FoodLoop.Modules.Safety/
COPY src/Modules/FoodLoop.Modules.Discovery/FoodLoop.Modules.Discovery.csproj src/Modules/FoodLoop.Modules.Discovery/
COPY src/Modules/FoodLoop.Modules.Claims/FoodLoop.Modules.Claims.csproj src/Modules/FoodLoop.Modules.Claims/
COPY src/Modules/FoodLoop.Modules.Pickup/FoodLoop.Modules.Pickup.csproj src/Modules/FoodLoop.Modules.Pickup/
COPY src/Modules/FoodLoop.Modules.Moderation/FoodLoop.Modules.Moderation.csproj src/Modules/FoodLoop.Modules.Moderation/
COPY src/Modules/FoodLoop.Modules.Notifications/FoodLoop.Modules.Notifications.csproj src/Modules/FoodLoop.Modules.Notifications/
COPY src/Modules/FoodLoop.Modules.Reporting/FoodLoop.Modules.Reporting.csproj src/Modules/FoodLoop.Modules.Reporting/

RUN dotnet restore src/FoodLoop.Api/FoodLoop.Api.csproj -p:ContinuousIntegrationBuild=true

COPY src/ src/
RUN dotnet publish src/FoodLoop.Api/FoodLoop.Api.csproj -c Release --no-restore -p:ContinuousIntegrationBuild=true -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN apt-get update \
    && apt-get upgrade -y --no-install-recommends \
    && rm -rf /var/lib/apt/lists/* \
    && groupadd --system appgroup \
    && useradd --system --gid appgroup appuser
USER appuser

COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "FoodLoop.Api.dll"]
