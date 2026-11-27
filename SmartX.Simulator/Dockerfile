# Multi-stage build for the Smart-X device simulator (Docker Docs, 2026).

# STAGE 1: BUILD
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ["SmartX.Simulator.csproj", "./"]
RUN dotnet restore "SmartX.Simulator.csproj"
COPY . .
RUN dotnet publish "SmartX.Simulator.csproj" -c Release -o /app/publish /p:UseAppHost=false

# STAGE 2: RUNTIME - console app, so the smaller runtime image is enough
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID

# Inside Docker the API is reached by its compose service name.
ENTRYPOINT ["dotnet", "SmartX.Simulator.dll"]
CMD ["--api", "http://smartx-api:8080", "--no-keys", "--spike-every", "20"]

# Reference List
# Docker Docs, 2026. Multi-stage builds. [online] Available at: <https://docs.docker.com/build/building/multi-stage/> [Accessed 19 October 2026].
