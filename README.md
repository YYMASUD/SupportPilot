# SupportPilot

AI-powered customer support ticket platform built with **ASP.NET Core 8**, **Entity Framework Core**, and **ML.NET**.

## Features

- JWT authentication with access and rotating refresh tokens
- Customer, Agent, and Admin roles
- Email verification and password reset flows
- SMTP email support with development logging fallback
- Ticket creation with automatic ML.NET category classification
- Priority and department prediction with security safety rules
- Ticket search, filtering, pagination, comments, and status workflows
- Secure ticket attachments with magic-byte validation and authorization
- Audit logging and model version history
- SQLite by default with PostgreSQL support through configuration
- EF Core migrations
- Rate limiting, health checks, and production exception handling
- Docker and Docker Compose support
- Automated unit and integration tests
- GitHub Actions CI workflow

## Project structure

```text
SupportTicket.Api/      ASP.NET Core API, frontend, ML, migrations
SupportTicket.Tests/    xUnit unit and integration tests
.github/workflows/      CI pipeline
SupportTicket.sln       .NET solution
```

## Local development

Requirements: .NET 8 SDK.

```bash
export Jwt__Key="development-only-secret-that-is-at-least-32-characters"
export SeedAdmin__Email="admin@example.com"
export SeedAdmin__Password="StrongAdminPassword123!"
dotnet run --project SupportTicket.Api
```

Open `http://localhost:5000`.

Swagger is enabled only in Development:

```text
http://localhost:5000/swagger
```

## Tests

```bash
dotnet test SupportTicket.Tests/SupportTicket.Tests.csproj
```

## Production configuration

Required environment variables:

```text
Jwt__Key
SeedAdmin__Email
SeedAdmin__Password
```

Optional production settings:

```text
ConnectionStrings__Default=Host=...;Database=...;Username=...;Password=...
App__PublicUrl=https://support.example.com
Email__SmtpHost=smtp.example.com
Email__SmtpPort=587
Email__UseSsl=true
Email__Username=...
Email__Password=...
Email__From=no-reply@example.com
Storage__UploadsPath=/data/uploads
```

When `Email__SmtpHost` is not configured, emails are logged to the application logger for local development.

## Docker

```bash
cd SupportTicket.Api
JWT_KEY="your-long-random-secret" \
SEED_ADMIN_EMAIL="admin@example.com" \
SEED_ADMIN_PASSWORD="StrongAdminPassword123!" \
docker compose up --build -d
```

## Health endpoints

```text
GET /health
GET /health/live
GET /health/ready
```

## License

MIT
