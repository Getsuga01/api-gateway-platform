using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;

namespace ApiGateway.Endpoints;

/// <summary>
/// Order data transfer objects and endpoints.
/// </summary>
public static class OrdersEndpoints
{
    /// <summary>
    /// Request model for creating an order.
    /// </summary>
    public sealed record CreateOrderRequest(
        [Required] int ProductId,
        [Range(1, 1000)] int Quantity,
        [MaxLength(500)] string? ShippingAddress,
        [MaxLength(100)] string? CustomerEmail);

    /// <summary>
    /// Response model for order.
    /// </summary>
    public sealed record OrderResponse(
        int Id,
        int ProductId,
        string ProductName,
        int Quantity,
        decimal UnitPrice,
        decimal TotalPrice,
        string? ShippingAddress,
        string? CustomerEmail,
        OrderStatus Status,
        DateTimeOffset CreatedAt);

    /// <summary>
    /// Order status enumeration.
    /// </summary>
    public enum OrderStatus
    {
        Pending = 0,
        Confirmed = 1,
        Shipped = 2,
        Delivered = 3,
        Cancelled = 4
    }

    /// <summary>
    /// Maps order endpoints to the route builder with versioning.
    /// </summary>
    public static RouteGroupBuilder MapOrdersEndpoints(this RouteGroupBuilder group)
    {
        // GET /api/v1/orders - List orders
        group.MapGet("/", GetOrdersAsync)
            .WithName("GetOrders")
            .WithSummary("List all orders")
            .WithDescription("Returns a paginated list of orders for the authenticated client. Requires authentication.")
            .Produces<IEnumerable<OrderResponse>>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status429TooManyRequests)
            .RequireAuthorization("RequireClientId")
            .WithTags("Orders")
            .WithOpenApi();

        // POST /api/v1/orders - Create order
        group.MapPost("/", CreateOrderAsync)
            .WithName("CreateOrder")
            .WithSummary("Create a new order")
            .WithDescription("Creates a new order for a product. Requires authentication and write scope.")
            .Accepts<CreateOrderRequest>("application/json")
            .Produces<OrderResponse>(StatusCodes.Status201Created)
            .Produces<ValidationProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status429TooManyRequests)
            .RequireAuthorization("RequireClientId", "WriteScope")
            .WithTags("Orders")
            .WithOpenApi();

        // GET /api/v1/orders/{id} - Get order by ID
        group.MapGet("/{id:int}", GetOrderByIdAsync)
            .WithName("GetOrderById")
            .WithSummary("Get order by ID")
            .WithDescription("Returns a specific order by its ID. Requires authentication.")
            .Produces<OrderResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces(StatusCodes.Status404NotFound)
            .Produces(StatusCodes.Status429TooManyRequests)
            .RequireAuthorization("RequireClientId")
            .WithTags("Orders")
            .WithOpenApi();

        return group;
    }

    private static async Task<IResult> GetOrdersAsync(
        HttpContext context,
        [AsParameters] OrderQueryParameters query,
        CancellationToken cancellationToken)
    {
        // Simulate order data - in real implementation, this would come from a service/database
        // Filter by client_id from claims
        var clientId = context.User.FindFirst("client_id")?.Value ?? "anonymous";
        
        var orders = new[]
        {
            new OrderResponse(1, 1, "Product 1", 2, 29.99m, 59.98m, "123 Main St", "customer1@example.com", OrderStatus.Confirmed, DateTimeOffset.UtcNow.AddDays(-3)),
            new OrderResponse(2, 2, "Product 2", 1, 49.99m, 49.99m, "456 Oak Ave", "customer2@example.com", OrderStatus.Shipped, DateTimeOffset.UtcNow.AddDays(-1)),
            new OrderResponse(3, 3, "Product 3", 3, 19.99m, 59.97m, "789 Pine Rd", "customer1@example.com", OrderStatus.Pending, DateTimeOffset.UtcNow),
        };

        // Apply pagination
        var pagedOrders = orders
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize);

        // Add pagination headers
        context.Response.Headers["X-Total-Count"] = orders.Length.ToString();
        context.Response.Headers["X-Page"] = query.Page.ToString();
        context.Response.Headers["X-Page-Size"] = query.PageSize.ToString();

        return Results.Ok(pagedOrders);
    }

    private static async Task<IResult> CreateOrderAsync(
        HttpContext context,
        [FromBody] CreateOrderRequest request,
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

        // Simulate product lookup
        var productName = request.ProductId switch
        {
            1 => "Product 1",
            2 => "Product 2",
            3 => "Product 3",
            _ => "Unknown Product"
        };

        var unitPrice = request.ProductId switch
        {
            1 => 29.99m,
            2 => 49.99m,
            3 => 19.99m,
            _ => 0m
        };

        if (unitPrice == 0m)
        {
            return Results.NotFound(new { error = "Product not found", productId = request.ProductId });
        }

        // Simulate order creation
        var order = new OrderResponse(
            Id: Random.Shared.Next(1000, 9999),
            ProductId: request.ProductId,
            ProductName: productName,
            Quantity: request.Quantity,
            UnitPrice: unitPrice,
            TotalPrice: unitPrice * request.Quantity,
            ShippingAddress: request.ShippingAddress,
            CustomerEmail: request.CustomerEmail,
            Status: OrderStatus.Pending,
            CreatedAt: DateTimeOffset.UtcNow);

        return Results.Created($"/api/v1/orders/{order.Id}", order);
    }

    private static async Task<IResult> GetOrderByIdAsync(
        HttpContext context,
        int id,
        CancellationToken cancellationToken)
    {
        // Simulate order lookup
        var order = new OrderResponse(
            Id: id,
            ProductId: 1,
            ProductName: "Product 1",
            Quantity: 2,
            UnitPrice: 29.99m,
            TotalPrice: 59.98m,
            ShippingAddress: "123 Main St",
            CustomerEmail: "customer1@example.com",
            Status: OrderStatus.Confirmed,
            CreatedAt: DateTimeOffset.UtcNow.AddDays(-3));

        if (id > 9999 || id < 1000)
        {
            return Results.NotFound(new { error = "Order not found", orderId = id });
        }

        return Results.Ok(order);
    }
}

/// <summary>
/// Query parameters for order listing.
/// </summary>
public sealed record OrderQueryParameters(
    [FromQuery(Name = "page"), Range(1, int.MaxValue)] int Page = 1,
    [FromQuery(Name = "pageSize"), Range(1, 100)] int PageSize = 20,
    [FromQuery(Name = "status")] OrdersEndpoints.OrderStatus? Status = null);