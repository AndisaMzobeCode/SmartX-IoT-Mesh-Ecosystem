# ---- Build stage ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/SmartX.Shared/SmartX.Shared.csproj src/SmartX.Shared/
COPY src/SmartX.DeviceSim/SmartX.DeviceSim.csproj src/SmartX.DeviceSim/
RUN dotnet restore src/SmartX.DeviceSim/SmartX.DeviceSim.csproj

COPY src/SmartX.Shared/ src/SmartX.Shared/
COPY src/SmartX.DeviceSim/ src/SmartX.DeviceSim/
RUN dotnet publish src/SmartX.DeviceSim/SmartX.DeviceSim.csproj -c Release -o /app/publish --no-restore

# ---- Runtime stage (console app, no web server needed) ----
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "SmartX.DeviceSim.dll"]
