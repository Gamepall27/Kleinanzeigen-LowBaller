# syntax=docker/dockerfile:1

# ---- Build -------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first for better layer caching.
COPY Directory.Build.props LowBaller.slnx ./
COPY src/LowBaller.Domain/LowBaller.Domain.csproj src/LowBaller.Domain/
COPY src/LowBaller.Application/LowBaller.Application.csproj src/LowBaller.Application/
COPY src/LowBaller.Infrastructure/LowBaller.Infrastructure.csproj src/LowBaller.Infrastructure/
COPY src/LowBaller.Api/LowBaller.Api.csproj src/LowBaller.Api/
RUN dotnet restore src/LowBaller.Api/LowBaller.Api.csproj

COPY src/ src/
RUN dotnet publish src/LowBaller.Api/LowBaller.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

# ---- Runtime -----------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    Logging__Format=json
COPY --from=build /app/publish .
EXPOSE 8080
# Non-root user provided by the official .NET images.
USER $APP_UID
ENTRYPOINT ["dotnet", "LowBaller.Api.dll"]
