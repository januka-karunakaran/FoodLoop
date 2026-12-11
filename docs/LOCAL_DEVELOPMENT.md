# Local Development Guide — FoodLoop

## Prerequisites

- **.NET 10 SDK** (`10.0.x`, pinned in `global.json`)
- **Docker Desktop** (or Docker Engine + Compose v2) for PostgreSQL + PostGIS, Redis, MinIO, and Mailpit
- **Node.js 24 LTS** (for upcoming Next.js web and Expo mobile clients)

## 1. Start Local Infrastructure

All local infrastructure services are defined in `docker-compose.yml`. Synthetic local-only defaults are provided in `.env.example`:

```bash
docker compose --env-file .env.example up -d
```

Wait until all services report healthy:

```bash
docker compose --env-file .env.example ps
```

Services:
- **PostgreSQL + PostGIS:** `localhost:5432` (`foodloop_dev`)
- **Redis:** `localhost:6379`
- **MinIO (S3-compatible object storage):** API `localhost:9000`, Console `localhost:9001`
- **Mailpit (SMTP / Email test UI):** SMTP `localhost:1025`, Web UI `localhost:8025`

> **Security Note:** `.env.example` and `src/FoodLoop.Api/appsettings.Development.json` contain synthetic development-only placeholders. Never commit `.env` files, production credentials, or real secrets.

## 2. Apply Database Migrations

Restore local tools (including `dotnet-ef` 10.x) and apply EF Core migrations from an empty database:

```bash
dotnet tool restore
dotnet ef database update --project src/FoodLoop.Infrastructure/FoodLoop.Infrastructure.csproj --startup-project src/FoodLoop.Infrastructure/FoodLoop.Infrastructure.csproj
```

## 3. Build & Run the API

```bash
dotnet restore FoodLoop.slnx
dotnet build FoodLoop.slnx -c Release --no-restore
dotnet run --project src/FoodLoop.Api/FoodLoop.Api.csproj
```

Key baseline endpoints:
- `GET /health/live` — Liveness probe
- `GET /health/ready` — Readiness probe (checks PostgreSQL connectivity)
- `GET /api/v1/system/info` — Versioned API baseline metadata

## 4. Run Tests

Run unit tests:

```bash
dotnet test tests/FoodLoop.UnitTests/FoodLoop.UnitTests.csproj -c Release
```

Run integration tests (requires Docker daemon for Testcontainers PostgreSQL + PostGIS):

```bash
dotnet test tests/FoodLoop.IntegrationTests/FoodLoop.IntegrationTests.csproj -c Release
```
