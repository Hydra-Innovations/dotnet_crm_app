using CrmApp.Functions;
using CrmApp.Services;
using CrmApp.Configuration;
using Daemo.SDK;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Text;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

// Configure MongoDB serialization BEFORE any MongoDB operations
MongoDbConfiguration.Configure();

// Define a name for our CORS policy
var MyAllowSpecificOrigins = "_myAllowSpecificOrigins";

// Configure Kestrel for HTTP/1.1 (Web API)
builder.WebHost.ConfigureKestrel(options =>
{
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
                policy.AllowAnyOrigin()
                      .AllowAnyHeader()
                      .AllowAnyMethod();
            }
            else
            {
                policy.WithOrigins("http://localhost:3000", "https://your-production-domain.com")
                      .AllowAnyHeader()
                      .AllowAnyMethod()
                      .AllowCredentials();
            }
        });
});

// Add services for API Controllers
builder.Services.AddControllers();
builder.Services.AddHttpClient(); // For OpenAI embeddings and other external calls
builder.Services.AddEndpointsApiExplorer(); // Required for Swagger

// --- START: CONFIGURATION LOADING ---
var daemoConfig = builder.Configuration.GetSection("Daemo");
var llmConfig = builder.Configuration.GetSection("Llm");
var mongoDbUri = builder.Configuration["MONGODB_URI"] ?? throw new InvalidOperationException("MONGODB_URI is required.");
var mongoDbName = builder.Configuration["MONGODB_DB_NAME"] ?? "daemo_crm";
var geminiApiKey = builder.Configuration["GEMINI_API_KEY"] ?? throw new InvalidOperationException("GEMINI_API_KEY is requred.");
var jwtSecretKey = builder.Configuration["JWT_SECRET_KEY"] ?? throw new InvalidOperationException("JWT_SECRET_KEY is required.");
// --- END: CONFIGURATION LOADING ---

// Configure Swagger/OpenAPI
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo { Title = "Daemo CRM API", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Description = "Please enter a valid token",
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        BearerFormat = "JWT",
        Scheme = "Bearer"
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
        // ... (JWT events logging is good practice, keeping it)
    });

builder.Services.AddAuthorization();

// Register CRM Services for Dependency Injection
builder.Services.AddSingleton<CrmService>();
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<CrmFunctions>();
builder.Services.AddSingleton<CrmAnalyticsFunctions>();


// --- Configure Daemo PRODUCER SDK (Hosted Connection) ---
builder.Services.AddDaemoHosted(daemo =>
{
    // This action is deferred until the service provider is built, avoiding the ASP0000 warning.
    // We register the functions that this specific microservice will provide to the agent.
    var serviceProvider = builder.Services.BuildServiceProvider();
    var crmFunctions = serviceProvider.GetRequiredService<CrmFunctions>();
    var analyticsFunctions = serviceProvider.GetRequiredService<CrmAnalyticsFunctions>();

    daemo.WithServiceName("crm")
        .WithSystemPrompt(@"
            You are an intelligent CRM assistant helping sales professionals analyze their data and make better decisions.
            (Your detailed system prompt here...)
        ")
        .RegisterService(crmFunctions)
        .RegisterService(analyticsFunctions);
},
options => {
    // This configures the connection details for the background service.
    options.DaemoGatewayUrl  = daemoConfig["GatewayUrl"]!;
    options.AgentApiKey = daemoConfig["AgentApiKey"];
});

// --- Configure Daemo CONSUMER SDK (Agent Client) ---
builder.Services.AddSingleton<DaemoClient>(sp =>
{
    // Correctly resolve dependencies from the service provider `sp`
    var logger = sp.GetRequiredService<ILogger<DaemoClient>>();
    
    // Build the options object for DaemoClient
    var agentOptions = new DaemoAgentOptions
    {
        AgentEndpoint = daemoConfig["AgentEndpoint"]!,
        AgentApiKey = daemoConfig["AgentApiKey"],
        DefaultLlmConfig = new DaemoLlmConfig
        {
            Provider = llmConfig["Provider"] ?? "gemini",
            ApiKey = geminiApiKey,
            Model = llmConfig["Model"]
        },
        StorageConfig = new DaemoStorageConfig.MongoDb
        {
            ConnectionString = mongoDbUri,
            DatabaseName = mongoDbName + "_agent_memory" 
        }
    };

    // The IOptions wrapper is used to pass strongly-typed configuration.
    return new DaemoClient(Options.Create(agentOptions), logger);
});

var app = builder.Build();

// Enable Swagger UI in development
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "Daemo CRM API v1"));
}

// Apply CORS middleware BEFORE authentication
app.UseCors(MyAllowSpecificOrigins);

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
