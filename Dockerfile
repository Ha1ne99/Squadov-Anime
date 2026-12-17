FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src

COPY SquadovFilms.csproj ./
RUN dotnet restore SquadovFilms.csproj

COPY . .
RUN dotnet publish SquadovFilms.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS final
WORKDIR /app

COPY --from=build /app/publish ./
COPY --from=build /src/Logo.png ./Logo.png

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

ENTRYPOINT ["dotnet", "SquadovFilms.dll"]
