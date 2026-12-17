# API Gateway Platform (.NET)

A production-ready API Gateway built with ASP.NET Core 9, demonstrating API-as-product patterns including authentication/authorization, rate limiting, OpenAPI contract publishing, resilience policies, structured logging, and distributed tracing.

## Architecture Overview

```
┌─────────────┐     ┌──────────────────┐     ┌─────────────┐
│   Client    │────▶│   API Gateway    │────▶│  Downstream │
│  (API Key/  │     │  (Rate Limit,    │     │  Services   │
│   JWT)      │     │   Auth, Retry)   │     │             │
└─────────────┘     └────────┬─────────┘     └─────────────┘
                              │
                     ┌────────┴────────┐
                     │  Observability  │
                     │ (Logs, Metrics, │
                     │  Traces)        │
                     └─────────────────┘
```

## Features

- **Authentication & Authorization**: JWT Bearer tokens (OIDC) + API Key support
- **Rate Limiting**: Per-client sliding window with Redis backend
- **Resilience**: Polly retry, circuit breaker, and fallback policies
- **OpenAPI Contracts**: Versioned endpoints with Swagger UI at `/swagger`
- **Observability**: Structured logging (Serilog), OpenTelemetry metrics & traces (Jaeger)
- **Health Checks**: Liveness (`/health/live`) and readiness (`/health/ready`) probes
- **Container Ready**: Multi-stage Dockerfile, Docker Compose for local dev

## Quick Start

### Prerequisites

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) or Docker Engine + Compose
- [Git](https://git-scm.com/)

### Local Development with Docker Compose (Recommended)

```bash
# Clone and navigate
cd api-gateway-platform

# Start all services (gateway, Keycloak, Redis, Jaeger)
docker compose up -d

# Verify gateway is healthy
curl http://localhost:5000/health

# View Swagger UI
open http://localhost:5000/swagger

# View Jaeger UI
open http://localhost:16686
```

Services started:
- **API Gateway**: http://localhost:5000
- **Keycloak (Mock Identity)**: http://localhost:8080 (admin/admin)
- **Redis**: localhost:6379
- **Jaeger**: http://localhost:16686

### Local Development without Docker

```bash
# Restore and build
dotnet restore api-gateway.sln
dotnet build api-gateway.sln

# Run gateway (requires Redis and Keycloak running separately)
cd src/ApiGateway
dotnet run
```

### Get a Test Token

```bash
# Get token from Keycloak (password grant)
curl -X POST http://localhost:8080/realms/gateway/protocol/openid-connect/token \
  -H "Content-Type: application/x-www-form-urlencoded" \
  -d "grant_type=password" \
  -d "client_id=test-client" \
  -d "client_secret=test-secret" \
  -d "username=testuser" \
  -d "password=password123"

# Use token
curl -H "Authorization: Bearer <access_token>" http://localhost:5000/api/v1/products
```

## Project Structure

```
api-gateway-platform/
├── src/
│   └── ApiGateway/           # Main gateway application
│       ├── ApiGateway.csproj
│       ├── Program.cs        # Application entry point
│       ├── appsettings.json
│       ├── appsettings.Development.json
│       ├── Dockerfile
│       ├── Auth/             # Authentication & authorization
│       ├── Endpoints/        # Versioned API endpoints
│       ├── Middleware/       # Rate limiting, etc.
│       ├── OpenApi/          # OpenAPI contract test fixtures
│       ├── Polly/            # Resilience policies
│       └── Services/         # Downstream client
├── docker/
│   └── keycloak/
│       └── realm-export.json # Keycloak realm configuration
├── test/                     # Unit & integration tests
│   └── ApiGateway.Tests/
│       ├── Auth/
│       ├── Contract/         # OpenAPI contract tests
│       ├── Middleware/
│       └── Polly/
├── docs/
│   └── adr/                  # Architecture Decision Records
├── .github/workflows/
│   └── ci.yml               # CI pipeline
├── docker-compose.yml
├── .env.example
├── api-gateway.sln
└── README.md
```

## Configuration

| Setting | Environment Variable | Default | Description |
|---------|---------------------|---------|-------------|
| Auth Authority | `AUTH_AUTHORITY` | `http://localhost:8080/realms/gateway` | OIDC issuer URL |
| Auth Audience | `AUTH_AUDIENCE` | `api-gateway` | Expected JWT audience |
| Redis | `REDIS_CONNECTION` | `localhost:6379` | Redis connection string |
| Jaeger Host | `JAEGER_AGENT_HOST` | `localhost` | Jaeger agent hostname |
| Jaeger Port | `JAEGER_AGENT_PORT` | `6831` | Jaeger agent UDP port |
| Rate Limit | `RATE_LIMIT_DEFAULT_LIMIT` | `100` | Requests per window |
| Rate Window | `RATE_LIMIT_WINDOW_SECONDS` | `60` | Sliding window size |

Copy `.env.example` to `.env` for local overrides (not committed).

## API Endpoints

### Health
- `GET /health` - Basic health check
- `GET /health/live` - Liveness probe
- `GET /health/ready` - Readiness probe (checks Redis)

### OpenAPI
- `GET /openapi.json` - OpenAPI 3.0 spec (v1)
- `GET /swagger` - Swagger UI

### Versioned API (v1)
- `GET /api/v1/products` - List products (paginated)
- `POST /api/v1/products` - Create product (requires `write` scope)
- `GET /api/v1/orders` - List orders (paginated)
- `POST /api/v1/orders` - Create order (requires `write` scope)
- `GET /api/v1/orders/{id}` - Get order by ID

### Versioned API (v2)
- `GET /api/v2/products` - List products (v2)

## Testing

```bash
# Run all tests
dotnet test api-gateway.sln

# Run contract tests only
dotnet test test/ApiGateway.Tests/Contract/

# Run with coverage
dotnet test api-gateway.sln --collect:"XPlat Code Coverage"

# Format check
dotnet format --verify api-gateway.sln

# Vulnerability scan
dotnet list api-gateway.sln package --vulnerable --include-transitive
```

## CI/CD Pipeline

The GitHub Actions workflow (`.github/workflows/ci.yml`) runs on every push/PR:

1. **Format Check** - `dotnet format --verify`
2. **Build** - `dotnet build` (Release)
3. **Tests** - `dotnet test` with coverage
4. **Vulnerability Scan** - `dotnet list package --vulnerable`
5. **Docker Build & Compose Test** - Builds image, starts stack, verifies `/health` and `/openapi.json`

## Architecture Decisions

See [docs/adr/](docs/adr/) for Architecture Decision Records:
- ADR-001: Technology Stack Selection
- ADR-002: Opaque JWT vs Signed JWT (chosen: signed JWT with short expiry + refresh)

## License

MIT License - see LICENSE file for details.