FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

COPY ["src/Campaign.Api/Campaign.Api.csproj", "src/Campaign.Api/"]
COPY ["src/Notification.Contracts/Notification.Contracts.csproj", "src/Notification.Contracts/"]
COPY ["src/Notification.Persistence/Notification.Persistence.csproj", "src/Notification.Persistence/"]
RUN dotnet restore "src/Campaign.Api/Campaign.Api.csproj"

COPY . .
WORKDIR /source/src/Campaign.Api
RUN dotnet publish "Campaign.Api.csproj" --configuration Release --output /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
RUN apt-get update \
    && apt-get install --yes --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Campaign.Api.dll"]
