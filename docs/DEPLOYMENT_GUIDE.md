# STAR MULTIMEDIA v2.0 — Deployment Guide

## Topology

- **Windows Host / VM:** Hosts `STAR_MUTIMEDIA` (ASP.NET Core `.NET 10` API) and `ImgToText_UI` behind IIS / Kestrel + TLS reverse proxy (Nginx, Caddy, or Azure App Gateway).
- **SQL Server:** Dedicated instance (`StarMultimediaDb`), managed backups, TLS (`Encrypt=True;TrustServerCertificate=False`).
- **Container Dependencies (`docker-compose.yml`):** Optional `redis:7.4-alpine` (`--maxmemory 256mb --maxmemory-policy allkeys-lru`) and `star-python-ai` (`python-ai/Dockerfile`).

## Security Checklist Before Exposure

1. Copy `TDM_MULTIMEDIA DOTNET CORE/ImgToText/appsettings.Production.template.json` to `appsettings.Production.json` outside git or supply via environment variables/Key Vault.
2. Set `Security__RequireAuth=true`.
3. Set `Security__JwtSigningKey` to a cryptographically random 32+ character secret.
4. Set `STAR_AI_INTERNAL_TOKEN` identically in both Python AI sidecar and API configuration.
5. Configure explicit `Cors__AllowedOrigins` (never wildcard with credentials).
6. Keep `Security__EnableHttpsRedirection=true`.
7. Leave `ASPNETCORE_ENVIRONMENT=Production` so `DetectionController_test` is excluded via `ExcludeTestControllerFeatureProvider`.
8. Store `Storage__RootPath` outside `wwwroot` with least-privilege NTFS permissions.

## Starting Optional Containers

```bash
export STAR_AI_INTERNAL_TOKEN="<32-byte-random-secret>"
docker compose up -d redis python-ai
docker compose ps
```

## Health & Readiness Probes

- API Liveness: `GET /api/system/health` (`200`)
- API Readiness: `GET /ready` (`200` when models/tessdata/DB ready, `503` otherwise)
- Python AI Liveness: `GET http://python-ai:8000/health`
- Python AI Readiness: `GET http://python-ai:8000/ready`
