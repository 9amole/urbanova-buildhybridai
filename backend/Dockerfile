# ==============================================================================
# Urbanova Backend Multi-Stage Dockerfile (ASP.NET Core 10)
# ==============================================================================

# Stage 1: Build & Restore
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy Directory.Build.props for consistent project settings
COPY ["Directory.Build.props", "./"]

# Copy project files first for optimal Docker layer caching
COPY ["src/Urbanova.Domain/Urbanova.Domain.csproj", "src/Urbanova.Domain/"]
COPY ["src/Urbanova.Application/Urbanova.Application.csproj", "src/Urbanova.Application/"]
COPY ["src/Urbanova.Infrastructure/Urbanova.Infrastructure.csproj", "src/Urbanova.Infrastructure/"]
COPY ["src/Urbanova.Api/Urbanova.Api.csproj", "src/Urbanova.Api/"]

# Restore NuGet dependencies
RUN dotnet restore "src/Urbanova.Api/Urbanova.Api.csproj"

# Install dotnet-ef CLI in SDK stage to support on-demand migration runner
RUN dotnet tool install --global dotnet-ef --version 10.0.10 || true
ENV PATH="$PATH:/root/.dotnet/tools"

# Copy source code and publish release build
COPY ["src/", "src/"]
WORKDIR "/src/src/Urbanova.Api"
RUN dotnet publish "Urbanova.Api.csproj" -c Release -o /app/publish --no-restore

# Stage 2: Runtime Environment
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# Install curl for reliable container health probes
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*

# Default container listening port
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

# Copy published application binaries
COPY --from=build /app/publish .

# Ensure storage directories exist for local file uploads, mail drop and artifacts
RUN mkdir -p /app/AppData/uploads /app/AppData/mail /app/AppData/artifacts

# Health check probe against ASP.NET Core liveness endpoint
HEALTHCHECK --interval=15s --timeout=5s --start-period=20s --retries=3 \
  CMD curl -f http://localhost:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "Urbanova.Api.dll"]
