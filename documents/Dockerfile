# Build from the repository root: docker build -f services/documents/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props .editorconfig ./
COPY services/documents/src/ services/documents/src/
RUN dotnet publish services/documents/src/BuildingEngine.Documents/BuildingEngine.Documents.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV Urls=http://+:8080 \
    Storage__Path=/data/documents
RUN mkdir -p /data/documents && chown -R $APP_UID /data
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "BuildingEngine.Documents.dll"]
