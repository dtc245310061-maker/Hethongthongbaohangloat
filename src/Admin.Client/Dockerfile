FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

COPY ["src/Admin.Client/Admin.Client.csproj", "src/Admin.Client/"]
RUN dotnet restore "src/Admin.Client/Admin.Client.csproj"

COPY . .
WORKDIR /source/src/Admin.Client
RUN dotnet publish "Admin.Client.csproj" --configuration Release --output /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV CAMPAIGN_API_URL=http://campaign-api:8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Admin.Client.dll"]
