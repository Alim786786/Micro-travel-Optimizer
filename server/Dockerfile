# Builds either service: docker build --build-arg PROJECT=Commute.Api server
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /source
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ src/
RUN dotnet publish "src/$PROJECT" -c Release -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG PROJECT
ENV PROJECT=$PROJECT
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
# Arguments are passed on, e.g. docker compose run --rm worker import-gtfs
ENTRYPOINT ["sh", "-c", "exec dotnet \"$PROJECT.dll\" \"$@\"", "--"]
