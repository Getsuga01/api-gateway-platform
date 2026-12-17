# Changelog - API Gateway Platform

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] - 2026-12-12

### Added
- ASP.NET Core 9 Minimal APIs with versioned endpoints (v1, v2)
- JWT Bearer authentication with issuer/audience/lifetime validation
- API Key authentication (`X-Api-Key` header) with in-memory/Redis store
- Scope-based authorization (`RequireClientPolicy`)
- Per-client rate limiting with sliding window (Redis-backed)
- Polly resilience: retry (exponential backoff + jitter), circuit breaker, fallback
- Typed `HttpClient` with trace context propagation (W3C TraceContext)
- OpenAPI/Swagger v1/v2 with contract tests
- Structured JSON logging with Serilog + trace correlation
- Health checks: `/health` (liveness), `/health/ready` (readiness with Redis)
- OpenTelemetry tracing to Jaeger (OTLP)
- Prometheus metrics at `/metrics`
- Docker multi-stage build with distroless base

### Security
- No secrets in code; `.env.example` only
- Dependency vulnerability scanning
- Input validation on all endpoints
- Rate limiting prevents abuse

### Observability
- Serilog enrichers for TraceId, SpanId, ClientId
- OpenTelemetry ASP.NET Core + HttpClient instrumentation
- Prometheus metrics: request rate, latency, errors, rate limit hits
- Health checks with downstream dependency checks

---

## [Unreleased]

### Planned
- OAuth2/OIDC integration with Keycloak
- GraphQL gateway support
- Request/response transformation policies
- Canary deployment support
- API key rotation API