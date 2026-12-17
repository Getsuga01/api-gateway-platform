# Makefile for API Gateway Platform (.NET)
# Usage: make <target>

.PHONY: help build test test-unit test-integration lint fmt security docker-up docker-down clean verify

help:
	@echo "API Gateway Platform - Available targets:"
	@echo "  build              - Build with dotnet"
	@echo "  test               - Run all tests"
	@echo "  test-unit          - Run unit tests only"
	@echo "  test-integration   - Run integration tests"
	@echo "  lint               - Check format with dotnet format"
	@echo "  fmt                - Format code with dotnet format"
	@echo "  security           - Run vulnerability scan"
	@echo "  docker-up          - Start services with docker-compose"
	@echo "  docker-down        - Stop services"
	@echo "  clean              - Clean build artifacts"
	@echo "  verify             - Run all CI checks locally"

build:
	dotnet build api-gateway.sln --configuration Release

test: test-unit test-integration

test-unit:
	dotnet test api-gateway.sln --configuration Release --filter "FullyQualifiedName!~Integration"

test-integration:
	dotnet test api-gateway.sln --configuration Release --filter "FullyQualifiedName~Integration"

lint:
	dotnet format --verify --verbosity detailed api-gateway.sln

fmt:
	dotnet format --verbosity detailed api-gateway.sln

security:
	dotnet list package --vulnerable --include-transitive

docker-up:
	docker compose up -d
	@echo "Waiting for services..."
	@sleep 15
	@curl -sf http://localhost:5000/health || (echo "Health check failed" && exit 1)
	@echo "Services ready!"

docker-down:
	docker compose down -v

clean:
	dotnet clean api-gateway.sln
	docker compose down -v --remove-orphans 2>/dev/null || true

verify: lint fmt test security
	@echo "All checks passed!"