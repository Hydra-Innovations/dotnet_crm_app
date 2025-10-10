using CrmApp.Functions; 
using CrmApp.Services;
using CrmApp.Configuration;
using Daemo.SDK;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// Configure MongoDB serialization BEFORE any MongoDB operations
MongoDbConfiguration.Configure();

// Define a name for our CORS policy
var MyAllowSpecificOrigins = "_myAllowSpecificOrigins";

// Configure Kestrel for HTTP/2 (Daemo) and HTTP/1.1 (Web API)
builder.WebHost.ConfigureKestrel(options =>
{
    // Daemo function bridge server (Rust -> .NET calls)
    options.ListenAnyIP(50051, listenOptions => listenOptions.Protocols = HttpProtocols.Http2);
    // Standard Web API server
    options.ListenAnyIP(3001);
});

// Add CORS Policy - Permissive in development
builder.Services.AddCors(options =>
{
    options.AddPolicy(name: MyAllowSpecificOrigins,
        policy =>
        {
            if (builder.Environment.IsDevelopment())
            {
                // In development, allow all origins (Postman, curl, etc.)
                policy.AllowAnyOrigin()
                      .AllowAnyHeader()
                      .AllowAnyMethod();
            }
            else
            {
                // In production, be restrictive
                policy.WithOrigins("http://localhost:3000", "https://your-production-domain.com")
                      .AllowAnyHeader()
                      .AllowAnyMethod()
                      .AllowCredentials();
            }
        });
});

// Add services for API Controllers
builder.Services.AddControllers();
builder.Services.AddHttpClient(); // For OpenAI embeddings
builder.Services.AddEndpointsApiExplorer(); // Required for Swagger

// Configuration
var mongoDbUri = builder.Configuration["MONGODB_URI"] ?? throw new InvalidOperationException("MONGODB_URI is required.");
var mongoDbName = builder.Configuration["MONGODB_DB_NAME"] ?? "daemo_crm";
var openAiApiKey = builder.Configuration["OPENAI_API_KEY"]; // Required for note embeddings
var geminiApiKey = builder.Configuration["GEMINI_API_KEY"]; // For the agent
var jwtSecretKey = builder.Configuration["JWT_SECRET_KEY"] ?? throw new InvalidOperationException("JWT_SECRET_KEY is required.");

// Configure Swagger/OpenAPI
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Daemo CRM API",
        Version = "v1",
        Description = "A comprehensive CRM API with AI-powered agent capabilities, built with Daemo SDK",
        Contact = new OpenApiContact
        {
            Name = "CRM Team",
            Email = "support@crmapp.com"
        }
    });

    // Configure JWT Bearer authentication in Swagger
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "JWT Authorization header using the Bearer scheme. Enter 'Bearer' [space] and then your token in the text input below.",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer",
        BearerFormat = "JWT"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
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
        }
    });

    // Enable annotations for better documentation
    options.EnableAnnotations();
});

// JWT AUTHENTICATION CONFIGURATION
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["JWT_ISSUER"] ?? "CrmApp",
            ValidAudience = builder.Configuration["JWT_AUDIENCE"] ?? "CrmApp",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecretKey)),
            ClockSkew = TimeSpan.Zero
        };

        // Add detailed logging for authentication failures
        options.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = context =>
            {
                var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
                logger.LogWarning("Authentication failed: {Error}", context.Exception.Message);
                return Task.CompletedTask;
            },
            OnChallenge = context =>
            {
                var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
                logger.LogWarning("Authentication challenge: {Error}", context.Error);
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();

// Register CRM Services for Dependency Injection
builder.Services.AddSingleton<CrmService>();
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<CrmFunctions>();
builder.Services.AddSingleton<CrmAnalyticsFunctions>();

// Register JSON License
DaemoService.RegisterLicense("5712-P5nRvZLfq4BsJXdARcCvnbP/gb92a9Dt/cH6qXAHvZjXUXGsYctSd4VVhTSak/hpL/r4NqZy4LnrQ5lkoRqJc1fCYYIPhyqg8s42looV/xG/bUbOjH8cWGGrgeaZAxPDm00F1+Sm5K60Tne16GqvfS9r9Too3S6ExFjVpu1lh1h7IklkIjo1NzEyLCJFeHBpcnlEYXRlIjoiMjAyNi0wOS0xOFQwMTozMjo1Mi4wNzYzMTAzWiIsIlR5cGUiOiJKc29uU2NoZW1hSW5kaWUifQ==");

// Configure Daemo with CRM functions and the AI agent
builder.Services.AddDaemoHosted(daemo =>
{
    var serviceProvider = builder.Services.BuildServiceProvider();
    var crmFunctions = serviceProvider.GetRequiredService<CrmFunctions>();
    var analyticsFunctions = serviceProvider.GetRequiredService<CrmAnalyticsFunctions>();

    daemo.WithServiceName("crm")
        .WithSystemPrompt(@"
            You are an intelligent CRM assistant helping sales professionals analyze their data and make better decisions.
            
            **Your Capabilities:**
            - Deal Analytics: Pipeline analysis, win rates, forecasting, deal velocity
            - Contact Intelligence: Relationship history, company insights, engagement metrics
            - Time-based Analysis: Trends, historical performance, date range queries
            
            **Role-Based Access:**
            - Sales Reps can only see their own data
            - Sales Managers and Admins can see all data
            
            **Best Practices:**
            - Use multiple functions in combination for complex queries
            - Provide actionable insights, not just raw data
            - Format numbers clearly (use currency for money, percentages for rates)
            - Highlight important trends and anomalies
            - When analyzing time periods, be specific about the date range
            
            **Example Queries You Can Handle:**
            - 'What's my pipeline value by stage?'
            - 'Show me deals closing in the next 30 days'
            - 'What's our win rate this quarter?'
            - 'Find all contacts at Acme Corp'
            - 'Which contacts haven't been engaged in 90 days?'
            - 'What's my average deal size?'
            - 'Show me monthly deal creation trends'
        ")
        .RegisterService(crmFunctions)
        .RegisterService(analyticsFunctions);
},
options => {
    options.DaemoGatewayUrl  = builder.Configuration["Daemo:GatewayUrl"]!;
    options.AgentApiKey = builder.Configuration["Daemo:AgentApiKey"];
});

// ADD THIS. This configures the GRPC client (DaemoClient) for the AgentController
builder.Services.Configure<DaemoAgentOptions>(options =>
{
    // The C# DaemoClient still needs to know where the Rust engine *would* host a gRPC service
    // even if we haven't fully implemented it yet.
    options.AgentEndpoint = builder.Configuration["Daemo:AgentEndpoint"] ?? "http://localhost:50052";

    // These options are now also needed by the gRPC client, not just the websocket client.
    options.DefaultLlmConfig = new DaemoLlmConfig
    {
        Provider = "gemini",
        ApiKey = geminiApiKey,
        Model = "gemini-2.5-flash"
    };
    options.StorageConfig = new DaemoStorageConfig.MongoDb
    {
        ConnectionString = mongoDbUri,
        DatabaseName = "daemo_crm_agent_memory" 
    };
});

var app = builder.Build();

// Enable Swagger UI in development
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Daemo CRM API v1");
        options.RoutePrefix = "swagger"; // Access at http://localhost:3001/swagger
        options.DocumentTitle = "Daemo CRM API Documentation";
    });
}

// Enable Daemo gRPC service and agent client
app.MapDaemo();

// Apply CORS middleware BEFORE authentication
app.UseCors(MyAllowSpecificOrigins);

// ADD REQUEST LOGGING MIDDLEWARE
app.Use(async (context, next) =>
{
    var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
    var startTime = DateTime.UtcNow;
    
    logger.LogInformation("🌐 {Method} {Path} - Started", 
        context.Request.Method, 
        context.Request.Path);
    
    await next();
    
    var duration = DateTime.UtcNow - startTime;
    logger.LogInformation("✅ {Method} {Path} - {StatusCode} ({Duration}ms)", 
        context.Request.Method, 
        context.Request.Path, 
        context.Response.StatusCode,
        duration.TotalMilliseconds);
});

// ADD AUTHENTICATION & AUTHORIZATION MIDDLEWARE
app.UseAuthentication();
app.UseAuthorization();

// Enable Web API controllers
app.MapControllers();

// Root endpoint (no auth required)
app.MapGet("/", () => Results.Json(new { 
    message = "Welcome to Daemo CRM!", 
    swagger = "/swagger",
    health = "/health"
}))
.WithName("Root")
.WithTags("General")
.Produces<object>(200);

// Health check endpoint
app.MapGet("/health", () => Results.Json(new { 
    status = "healthy", 
    timestamp = DateTime.UtcNow,
    service = "Daemo CRM API"
}))
.WithName("HealthCheck")
.WithTags("General")
.Produces<object>(200);

Console.WriteLine("🚀 Starting CRM app with Daemo AI Agent and JWT Authentication...");
Console.WriteLine($"📦 MongoDB connected to database: {mongoDbName}");
Console.WriteLine("🤖 gRPC server for functions available on port 50051");
Console.WriteLine("🌐 Web API for CRM REST endpoints available on http://localhost:3001");
Console.WriteLine("📚 Swagger UI available at http://localhost:3001/swagger");
Console.WriteLine("🧠 AI Agent endpoint available at POST /api/agent/ask");
Console.WriteLine("🔐 JWT Authentication enabled - Use /auth/login and /auth/register");

app.Run();
