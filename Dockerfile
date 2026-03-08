# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:8.0-alpine AS build
WORKDIR /src

COPY . .

# ВАЖНО: публикуем конкретный csproj API (а не solution)
RUN dotnet restore ./MindIxDb/MindIxDb.csproj
RUN dotnet publish ./MindIxDb/MindIxDb.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0-alpine AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://0.0.0.0:4000
ENV PORT=4000

RUN getent group app >/dev/null || addgroup -S app \
 && getent passwd app >/dev/null || adduser -S -G app app

COPY --from=build /app/publish ./
RUN mkdir -p /app/wwwroot \
 && chown -R app:app /app/wwwroot
USER app

EXPOSE 4000
ENTRYPOINT ["dotnet", "MindIxDb.dll"]