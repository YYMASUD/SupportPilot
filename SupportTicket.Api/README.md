# SupportPilot

ASP.NET Core 8 customer-support ticketing application with JWT authentication, SQLite/PostgreSQL persistence, ML.NET ticket classification, comments, attachments, audit logging, and model training.

## Local development

```bash
dotnet ef database update
export Jwt__Key="development-only-key-that-is-at-least-32-characters"
export SeedAdmin__Email="admin@example.com"
export SeedAdmin__Password="StrongAdminPassword123!"
dotnet run --project SupportTicket.Api
```

Swagger is available only in Development at `/swagger`.

## Production

Set `Jwt__Key` to a long random secret. Set `ConnectionStrings__Default` to a PostgreSQL connection string beginning with `Host=` to use PostgreSQL, or keep SQLite with `Data Source=/data/supportpilot.db`.

```bash
docker compose up --build -d
```

Run database migrations automatically at startup. Back up SQLite with `scripts/backup.sh` or use PostgreSQL-native backups.

## Tests

```bash
dotnet test SupportTicket.Tests/SupportTicket.Tests.csproj
```
# Additional operational endpoints

`POST /api/ml/train` queues model training and returns `202 Accepted`; administrators
can poll `GET /api/ml/training` for queued/running/completed/failed status. Ticket
listing returns a bounded page envelope (`items`, `page`, `pageSize`, `total`) and
supports `page`, `pageSize`, `q`, `status`, and `priority`. The admin audit endpoint
supports pagination plus `action`, `userId`, `from`, and `to` filters. Authenticated
logout revokes its access token immediately and revokes the supplied refresh token.

HTTPS redirection is enabled outside Development. Enable it for local Development
with `Https:RedirectInDevelopment=true` when a local HTTPS endpoint is configured.
