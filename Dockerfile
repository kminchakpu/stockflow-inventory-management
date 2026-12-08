
# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy the web project file and restore dependencies
COPY StockFlow.csproj ./
RUN dotnet restore StockFlow.csproj

# Copy application source
COPY . .

# Publish the application
RUN dotnet publish StockFlow.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

ENV ASPNETCORE_ENVIRONMENT=Production

EXPOSE 10000

COPY --from=build /app/publish .

ENTRYPOINT ["sh", "-c", "dotnet StockFlow.dll --urls http://0.0.0.0:${PORT:-10000}"]
