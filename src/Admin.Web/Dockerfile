FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

COPY ["src/Admin.Web/Admin.Web.csproj", "src/Admin.Web/"]
RUN dotnet restore "src/Admin.Web/Admin.Web.csproj"

COPY . .
WORKDIR /source/src/Admin.Web
RUN dotnet publish "Admin.Web.csproj" --configuration Release --output /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Admin.Web.dll"]
