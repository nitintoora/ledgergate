# Build from the repository root:
#   docker build -f deploy/docker/Dockerfile -t ledgergate .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish src/Ledgergate.Gateway/Ledgergate.Gateway.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
COPY policies ./policies
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
# The official image ships a non-root "app" user
USER $APP_UID
ENTRYPOINT ["dotnet", "Ledgergate.Gateway.dll"]
