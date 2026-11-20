FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

COPY ["src/Notification.Worker/Notification.Worker.csproj", "src/Notification.Worker/"]
COPY ["src/Notification.Contracts/Notification.Contracts.csproj", "src/Notification.Contracts/"]
COPY ["src/Notification.Persistence/Notification.Persistence.csproj", "src/Notification.Persistence/"]
RUN dotnet restore "src/Notification.Worker/Notification.Worker.csproj"

COPY . .
WORKDIR /source/src/Notification.Worker
RUN dotnet publish "Notification.Worker.csproj" --configuration Release --output /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "Notification.Worker.dll"]
