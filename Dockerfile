# syntax=docker/dockerfile:1
# IfcDelta API (ASP.NET Core 10). Built and smoke-tested in GitHub Actions (docker.yml).
#   docker build -t ifcdelta-api .

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first, from project files only, so the package layer is cached until a .csproj changes.
COPY Directory.Build.props .editorconfig ./
COPY src/IfcDelta.Core/IfcDelta.Core.csproj src/IfcDelta.Core/
COPY src/IfcDelta.Ifc/IfcDelta.Ifc.csproj src/IfcDelta.Ifc/
COPY src/IfcDelta.Api/IfcDelta.Api.csproj src/IfcDelta.Api/
RUN dotnet restore src/IfcDelta.Api/IfcDelta.Api.csproj

COPY src/ src/
COPY samples/ samples/
RUN dotnet publish src/IfcDelta.Api/IfcDelta.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
# The publish output includes samples/ (see IfcDelta.Api.csproj) for optional demo seeding.
COPY --from=build /app/publish .
# Uploaded IFC files. Owned by the non-root `app` user so a mounted volume inherits write access.
RUN mkdir -p /app/data/uploads && chown -R app /app/data

ENV ASPNETCORE_URLS=http://+:8080 \
    Storage__Root=/app/data/uploads \
    DOTNET_gcServer=0
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "IfcDelta.Api.dll"]
