using System.Diagnostics;
using System.IO;
using System.Reflection;
using ApiGateway.Auth;
using ApiGateway.Endpoints;
using ApiGateway.Health;
using ApiGateway.Middleware;
using ApiGateway.Observability;
using ApiGateway.Polly;
using ApiGateway.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Polly;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Register IHttpContextAccessor for RequestEnricher
builder.Services.AddHttpContextAccessor();

builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .Enrich.WithMachineName()
    .Enrich.WithThreadId()
    .Enrich.With(new RequestEnricher(services.GetRequiredService<IHttpContextAccessor>()))
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}")
    .WriteTo.File("logs/gateway-.log", rollingInterval: RollingInterval.Day, outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}"));

// Native OpenAPI (Microsoft.AspNetCore.OpenApi) - for /openapi.json
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        document.Info.Title = "API Gateway";
        document.Info.Version = "v1";
        document.Info.Description = "API Gateway for managing external API access";
        return Task.CompletedTask;
    });
});

// Swagger/OpenAPI (Swashbuckle) - for /swagger UI and versioned documents
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "API Gateway",
        Version = "v1",
        Description = "API Gateway for managing external API access"
    });
    c.SwaggerDoc("v2", new OpenApiInfo
    {
        Title = "API Gateway",
        Version = "v2",
        Description = "API Gateway for managing external API access (v2)"
    });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "JWT Authorization header using the Bearer scheme."
    });
    c.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
    {
        Name = "X-Api-Key",
        Type = SecuritySchemeType.ApiKey,
        In = ParameterLocation.Header,
        Description = "API Key authentication"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        },
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "ApiKey"
                }
            },
            Array.Empty<string>()
        }
    });
    
    // Include XML comments if available
    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath))
    {
        c.IncludeXmlComments(xmlPath);
    }
});

builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(Assembly.GetExecutingAssembly()));

// Configure JWT Bearer authentication using JwtBearerConfig
var jwtConfig = new JwtBearerConfig(builder.Configuration);
builder.Services.AddSingleton(jwtConfig);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        jwtConfig.ConfigureJwtBearerOptions(options);
        options.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = context =>
            {
                Log.Warning("Authentication failed: {Message}", context.Exception.Message);
                return Task.CompletedTask;
            },
            OnTokenValidated = context =>
            {
                Log.Debug("Token validated for client: {ClientId}", context.Principal?.FindFirst("client_id")?.Value);
                return Task.CompletedTask;
            }
        };
    })
    .AddApiKeyAuth(options =>
    {
        // API keys loaded from configuration
        var apiKeysSection = builder.Configuration.GetSection("ApiKeys");
        if (apiKeysSection.Exists())
        {
            foreach (var key in apiKeysSection.GetChildren())
            {
                var clientId = key["ClientId"];
                var name = key["Name"];
                var scopes = key.GetSection("Scopes").Get<string[]>() ?? Array.Empty<string>();
                var apiKey = key.Key;

                if (!string.IsNullOrEmpty(clientId))
                {
                    options.ValidApiKeys[apiKey] = new ClientIdentity
                    {
                        ClientId = clientId,
                        Name = name ?? clientId,
                        Scopes = scopes
                    };
                }
            }
        }
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("RequireClientId", policy =>
        policy.RequireClaim("client_id"));
    options.AddPolicy("WriteScope", policy =>
        policy.RequireClaim("scope", "write"));
    options.AddPolicy(RequireClientRequirement.PolicyName, RequireClientRequirement.CreatePolicy());
});

// Health checks - Redis (ready) and Gateway (live)
builder.Services.AddHealthChecks()
    .AddRedis(builder.Configuration.GetConnectionString("Redis") ?? "localhost:6379", name: "redis", tags: new[] { "ready" })
    .AddGatewayHealthCheck("gateway", tags: new[] { "live" });

// Configure GatewayHealthCheck options
builder.Services.Configure<GatewayHealthCheckOptions>(builder.Configuration.GetSection("GatewayHealthCheck"));

builder.Services.AddHttpClient("downstream", client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
});

// Redis cache is configured via AddStackExchangeRedisCache in the RateLimitingMiddleware
// Note: Using StackExchange.Redis directly for rate limiting

// Register Resilience Pipelines
builder.Services.Configure<ResiliencePipelinesOptions>(builder.Configuration.GetSection("Polly"));
builder.Services.AddSingleton<ResiliencePipeline<HttpResponseMessage>>(sp =>
{
    var options = sp.GetRequiredService<IOptions<ResiliencePipelinesOptions>>().Value;
    var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("ApiGateway.Resilience");
    return ResiliencePipelines.CreateDownstreamPipeline(options, logger);
});

// Register Downstream Client with resilience
builder.Services.AddDownstreamClient(options =>
{
    options.BaseAddress = builder.Configuration["Downstream:BaseAddress"] ?? "http://localhost:5001/";
    options.Timeout = TimeSpan.FromSeconds(30);
});

// OpenTelemetry configuration
builder.Services.AddApiGatewayTelemetry(builder.Configuration);

builder.Services.AddControllers();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    // Native OpenAPI endpoint at /openapi.json
    app.MapOpenApi();
    
    // Swagger UI
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "API Gateway v1");
        c.SwaggerEndpoint("/swagger/v2/swagger.json", "API Gateway v2");
        c.RoutePrefix = "swagger";
    });
}

app.UseSerilogRequestLogging(options =>
{
    options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        diagnosticContext.Set("ClientId", httpContext.User.FindFirst("client_id")?.Value ?? "anonymous");
        diagnosticContext.Set("TraceId", Activity.Current?.TraceId.ToString() ?? "");
    };
});

app.UseAuthentication();
app.UseAuthorization();

// Rate limiting middleware - after auth so we have client_id
app.UseRateLimiting();

app.MapControllers();

// Versioned API endpoints
var v1Group = app.MapGroup("/api/v1").WithTags("v1");
v1Group.MapProductsEndpoints();
v1Group.MapOrdersEndpoints();

// Version 2 endpoints (placeholder for future expansion)
var v2Group = app.MapGroup("/api/v2").WithTags("v2");
v2Group.MapGet("/products", () => Results.Ok(new[] { new { id = 1, name = "Product 1 (v2)", version = "2.0" } }))
    .RequireAuthorization("RequireClientId")
    .WithTags("Products")
    .WithOpenApi();

app.MapGet("/health", () => Results.Ok(new { status = "Healthy", timestamp = DateTimeOffset.UtcNow }))
    .AllowAnonymous()
    .WithTags("Health")
    .WithOpenApi();

app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json";
        var result = new
        {
            status = report.Status.ToString(),
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString(),
                description = e.Value.Description,
                duration = e.Value.Duration.TotalMilliseconds
            }),
            timestamp = DateTimeOffset.UtcNow
        };
        await context.Response.WriteAsJsonAsync(result);
    }
}).AllowAnonymous();

app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live"),
    ResponseWriter = async (context, report) =>
    {
        context.Response.ContentType = "application/json";
        var result = new
        {
            status = report.Status.ToString(),
            checks = report.Entries.Select(e => new
            {
                name = e.Key,
                status = e.Value.Status.ToString()
            }),
            timestamp = DateTimeOffset.UtcNow
        };
        await context.Response.WriteAsJsonAsync(result);
    }
}).AllowAnonymous();

app.MapGet("/", () => Results.Redirect("/swagger"))
    .AllowAnonymous()
    .WithTags("Root");

app.Run();

public partial class Program { }