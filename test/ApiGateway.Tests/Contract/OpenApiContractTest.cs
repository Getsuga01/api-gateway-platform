using Microsoft.OpenApi.Models;
using Microsoft.OpenApi.Readers;
using Xunit;
using ApiGateway.Tests.Contract.Fixtures;

namespace ApiGateway.Tests.Contract;

/// <summary>
/// Contract tests that verify the OpenAPI document matches expected endpoint structure.
/// These tests ensure the API contract is published correctly and doesn't drift.
/// </summary>
public class OpenApiContractTest : IClassFixture<ContractTestFixture>
{
    private readonly ContractTestFixture _fixture;

    public OpenApiContractTest(ContractTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task OpenApi_ContainsProductsEndpoint_GetAndPost()
    {
        // Act
        var json = await _fixture.FetchOpenApiJsonAsync();

        // Parse OpenAPI document
        var reader = new OpenApiStringReader();
        var document = reader.Read(json, out var diagnostic);

        // Assert - No parsing errors
        Assert.Empty(diagnostic.Errors);

        // Assert - Document has paths
        Assert.NotNull(document.Paths);
        Assert.True(document.Paths.Count > 0);

        // Assert - Contains /api/v1/products path
        Assert.True(document.Paths.ContainsKey("/api/v1/products"),
            $"OpenAPI document missing /api/v1/products path. Available paths: {string.Join(", ", document.Paths.Keys)}");

        var productsPath = document.Paths["/api/v1/products"];

        // Assert - GET operation exists
        Assert.True(productsPath.Operations.ContainsKey(OperationType.Get),
            "/api/v1/products missing GET operation");

        var getOperation = productsPath.Operations[OperationType.Get];
        Assert.NotNull(getOperation);
        Assert.Contains("Products", getOperation.Tags.Select(t => t.Name));

        // Assert - POST operation exists
        Assert.True(productsPath.Operations.ContainsKey(OperationType.Post),
            "/api/v1/products missing POST operation");

        var postOperation = productsPath.Operations[OperationType.Post];
        Assert.NotNull(postOperation);
        Assert.Contains("Products", postOperation.Tags.Select(t => t.Name));

        // Assert - GET returns 200 response
        Assert.True(getOperation.Responses.ContainsKey("200"),
            "GET /api/v1/products missing 200 response");

        // Assert - POST returns 201 response
        Assert.True(postOperation.Responses.ContainsKey("201"),
            "POST /api/v1/products missing 201 response");
    }

    [Fact]
    public async Task OpenApi_ContainsOrdersEndpoint_GetAndPost()
    {
        // Act
        var json = await _fixture.FetchOpenApiJsonAsync();

        // Parse OpenAPI document
        var reader = new OpenApiStringReader();
        var document = reader.Read(json, out var diagnostic);

        // Assert - No parsing errors
        Assert.Empty(diagnostic.Errors);

        // Assert - Contains /api/v1/orders path
        Assert.True(document.Paths.ContainsKey("/api/v1/orders"),
            $"OpenAPI document missing /api/v1/orders path. Available paths: {string.Join(", ", document.Paths.Keys)}");

        var ordersPath = document.Paths["/api/v1/orders"];

        // Assert - GET operation exists
        Assert.True(ordersPath.Operations.ContainsKey(OperationType.Get),
            "/api/v1/orders missing GET operation");

        var getOperation = ordersPath.Operations[OperationType.Get];
        Assert.NotNull(getOperation);
        Assert.Contains("Orders", getOperation.Tags.Select(t => t.Name));

        // Assert - POST operation exists
        Assert.True(ordersPath.Operations.ContainsKey(OperationType.Post),
            "/api/v1/orders missing POST operation");

        var postOperation = ordersPath.Operations[OperationType.Post];
        Assert.NotNull(postOperation);
        Assert.Contains("Orders", postOperation.Tags.Select(t => t.Name));
    }

    [Fact]
    public async Task OpenApi_ContainsVersionedEndpoints_V2()
    {
        // Act
        var json = await _fixture.FetchOpenApiJsonAsync();

        // Parse OpenAPI document
        var reader = new OpenApiStringReader();
        var document = reader.Read(json, out var diagnostic);

        // Assert - No parsing errors
        Assert.Empty(diagnostic.Errors);

        // Assert - Contains /api/v2/products path
        Assert.True(document.Paths.ContainsKey("/api/v2/products"),
            $"OpenAPI document missing /api/v2/products path. Available paths: {string.Join(", ", document.Paths.Keys)}");
    }

    [Fact]
    public async Task OpenApi_HasCorrectInfo()
    {
        // Act
        var json = await _fixture.FetchOpenApiJsonAsync();

        // Parse OpenAPI document
        var reader = new OpenApiStringReader();
        var document = reader.Read(json, out var diagnostic);

        // Assert
        Assert.Empty(diagnostic.Errors);
        Assert.NotNull(document.Info);
        Assert.Equal("API Gateway", document.Info.Title);
        Assert.Equal("v1", document.Info.Version);
    }

    [Fact]
    public async Task SwaggerUi_IsAccessible()
    {
        // Arrange
        var client = _fixture.CreateOpenApiClient();

        // Act
        var response = await client.GetAsync("/swagger");

        // Assert - Swagger UI should be accessible (redirect or 200)
        Assert.True(response.IsSuccessStatusCode || response.StatusCode == System.Net.HttpStatusCode.Redirect);
    }
}