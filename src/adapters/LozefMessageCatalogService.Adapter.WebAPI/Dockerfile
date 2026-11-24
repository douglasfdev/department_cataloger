# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src

# Copy project files for restore
COPY ["LozefMessageCatalogService.sln", "./"]
COPY ["Directory.Packages.props", "./"]
COPY ["Directory.Build.props", "./"]
COPY ["global.json", "./"]
COPY ["src/core/LozefMessageCatalogService.Core.Domain/LozefMessageCatalogService.Core.Domain.csproj", "src/core/LozefMessageCatalogService.Core.Domain/"]
COPY ["src/core/LozefMessageCatalogService.Core.Utils/LozefMessageCatalogService.Core.Utils.csproj", "src/core/LozefMessageCatalogService.Core.Utils/"]
COPY ["src/core/LozefMessageCatalogService.Core.Application/LozefMessageCatalogService.Core.Application.csproj", "src/core/LozefMessageCatalogService.Core.Application/"]
COPY ["src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/LozefMesageCatalogService.Adapter.Infrastructure.csproj", "src/adapters/LozefMesageCatalogService.Adapter.Infrastructure/"]
COPY ["src/adapters/LozefMessageCatalogService.Adapter.WebAPI/LozefMessageCatalogService.Adapter.WebAPI.csproj", "src/adapters/LozefMessageCatalogService.Adapter.WebAPI/"]

RUN dotnet restore "src/adapters/LozefMessageCatalogService.Adapter.WebAPI/LozefMessageCatalogService.Adapter.WebAPI.csproj"

# Copy source and build
COPY . .
WORKDIR "/src/src/adapters/LozefMessageCatalogService.Adapter.WebAPI"
RUN dotnet publish -c Release -o /app/publish --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app

# Install curl for health checks
RUN apk add --no-cache curl

# Create non-root user
RUN addgroup -g 1000 -S lozef && \
    adduser -u 1000 -S lozef -G lozef

# Copy published app
COPY --from=build /app/publish .

# Set ownership
RUN chown -R lozef:lozef /app

USER lozef

# Environment
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=10s --start-period=10s --retries=3 \
    CMD curl -f http://localhost:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "LozefMessageCatalogService.Adapter.WebAPI.dll"]