using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;

namespace ApiGateway.Endpoints;

/// <summary>
/// Product data transfer objects.
/// </summary>
public static class ProductsEndpoints
{
    /// <summary>
    /// Request model for creating a product.
    /// </summary>
    public sealed record CreateProductRequest(
        [Required, MaxLength(200)] string Name,
        [MaxLength(1000)] string? Description,
        [Range(0.01, double.MaxValue)] decimal Price,
        [MaxLength(50)] string? Sku);

    /// <summary>
    /// Response model for product.
    /// </summary>
    public sealed record ProductResponse(
        int Id,
        string Name,
        string? Description,
        decimal Price,
        string? Sku,
        DateTimeOffset CreatedAt);

    /// <summary>
    /// Maps product endpoints to the route builder with versioning.
    /// </summary>
    public static RouteGroupBuilder MapProductsEndpoints(this RouteGroupBuilder group)
    {
        // GET /api/v1/products - List products
        group.MapGet("/", GetProductsAsync)
            .WithName("GetProducts")
            .WithSummary("List all products")
            .WithDescription("Returns a paginated list of products. Requires authentication.")
            .Produces<IEnumerable<ProductResponse>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status429TooManyRequests)
            .RequireAuthorization("RequireClientId")
            .WithTags("Products")
            .WithOpenApi();

        // POST /api/v1/products - Create product
        group.MapPost("/", CreateProductAsync)
            .WithName("CreateProduct")
            .WithSummary("Create a new product")
            .WithDescription("Creates a new product. Requires authentication and write scope.")
            .Accepts<CreateProductRequest>("application/json")
            .Produces<ProductResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status429TooManyRequests)
            .RequireAuthorization("RequireClientId", "WriteScope")
            .WithTags("Products")
            .WithOpenApi();

        return group;
    }

    private static async Task<IResult> GetProductsAsync(
        HttpContext context,
        [AsParameters] ProductQueryParameters query,
        CancellationToken cancellationToken)
    {
        // Simulate product data - in real implementation, this would come from a service/database
        var products = new[]
        {
            new ProductResponse(1, "Product 1", "Description for product 1", 29.99m, "PRD-001", DateTimeOffset.UtcNow.AddDays(-10)),
            new ProductResponse(2, "Product 2", "Description for product 2", 49.99m, "PRD-002", DateTimeOffset.UtcNow.AddDays(-5)),
            new ProductResponse(3, "Product 3", "Description for product 3", 19.99m, "PRD-003", DateTimeOffset.UtcNow.AddDays(-1)),
        };

        // Apply pagination
        var pagedProducts = products
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize);

        // Add pagination headers
        context.Response.Headers["X-Total-Count"] = products.Length.ToString();
        context.Response.Headers["X-Page"] = query.Page.ToString();
        context.Response.Headers["X-Page-Size"] = query.PageSize.ToString();

        return Results.Ok(pagedProducts);
    }

    private static async Task<IResult> CreateProductAsync(
        HttpContext context,
        [FromBody] CreateProductRequest request,
        CancellationToken cancellationToken)
    {
        // Validate request
        var validationResults = new List<ValidationResult>();
        var validationContext = new ValidationContext(request);
        
        if (!Validator.TryValidateObject(request, validationContext, validationResults, true))
        {
            var errors = validationResults
                .GroupBy(r => r.MemberNames.FirstOrDefault() ?? "general")
                .ToDictionary(g => g.Key, g => g.Select(r => r.ErrorMessage ?? "Invalid value").ToArray());
            
            return Results.ValidationProblem(errors);
        }

        // Simulate product creation - in real implementation, this would call a service
        var product = new ProductResponse(
            Id: Random.Shared.Next(1000, 9999),
            Name: request.Name,
            Description: request.Description,
            Price: request.Price,
            Sku: request.Sku ?? $"PRD-{Random.Shared.Next(1000, 9999)}",
            CreatedAt: DateTimeOffset.UtcNow);

        return Results.Created($"/api/v1/products/{product.Id}", product);
    }
}

/// <summary>
/// Query parameters for product listing.
/// </summary>
public sealed record ProductQueryParameters(
    [FromQuery(Name = "page"), Range(1, int.MaxValue)] int Page = 1,
    [FromQuery(Name = "pageSize"), Range(1, 100)] int PageSize = 20);