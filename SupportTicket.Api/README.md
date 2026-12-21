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
