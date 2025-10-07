using CrmApp.Functions; 
using CrmApp.Services;
using CrmApp.Configuration;
using Daemo.SDK;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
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

// Add CORS Policy
builder.Services.AddCors(options =>
{
    options.AddPolicy(name: MyAllowSpecificOrigins,
                      policy  =>
                      {
                          policy.WithOrigins("http://localhost:3000") // Frontend URL
                                .AllowAnyHeader()
                                .AllowAnyMethod();
                      });
});

// Add services for API Controllers
builder.Services.AddControllers();
builder.Services.AddHttpClient(); // For OpenAI embeddings

// Configuration
var mongoDbUri = builder.Configuration["MONGODB_URI"] ?? throw new InvalidOperationException("MONGODB_URI is required.");
var mongoDbName = builder.Configuration["MONGODB_DB_NAME"] ?? "daemo_crm";
var openAiApiKey = builder.Configuration["OPENAI_API_KEY"]; // Required for note embeddings
var geminiApiKey = builder.Configuration["GEMINI_API_KEY"]; // For the agent
var jwtSecretKey = builder.Configuration["JWT_SECRET_KEY"] ?? throw new InvalidOperationException("JWT_SECRET_KEY is required.");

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
builder.Services.AddDaemoWithAgent(daemo =>
{
    var serviceProvider = builder.Services.BuildServiceProvider();
    var crmFunctions = serviceProvider.GetRequiredService<CrmFunctions>();
    var analyticsFunctions = serviceProvider.GetRequiredService<CrmAnalyticsFunctions>(); // Add this line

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

// Enable Daemo gRPC service and agent client
app.MapDaemoWithAgent();

// Apply CORS middleware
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

app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/auth/login") && context.Request.Method == "POST")
    {
        context.Request.EnableBuffering();
        var buffer = new byte[Convert.ToInt32(context.Request.ContentLength ?? 0)];
        await context.Request.Body.ReadAsync(buffer, 0, buffer.Length);
        var bodyAsText = Encoding.UTF8.GetString(buffer);
        context.Request.Body.Position = 0;
        
        var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
        logger.LogInformation("Raw login request body: {Body}", bodyAsText);
    }
    
    await next();
});

// ADD AUTHENTICATION & AUTHORIZATION MIDDLEWARE
app.UseAuthentication();
app.UseAuthorization();

// Enable Web API controllers
app.MapControllers();

// Root endpoint (no auth required)
app.MapGet("/", () => Results.Json(new { message = "Welcome to Daemo CRM!" }));

// Test endpoint (no auth required)
app.MapGet("/hello/{name?}", (string? name) => Results.Json(new { message = $"Hello {name ?? "World"}!" }));

Console.WriteLine("🚀 Starting CRM app with Daemo AI Agent and JWT Authentication...");
Console.WriteLine($"📦 MongoDB connected to database: {mongoDbName}");
Console.WriteLine("🤖 gRPC server for functions available on port 50051");
Console.WriteLine("🌐 Web API for CRM REST endpoints available on http://localhost:3001");
Console.WriteLine("🧠 AI Agent endpoint available at POST /api/agent/ask");
Console.WriteLine("🔐 JWT Authentication enabled - Use /auth/login and /auth/register");

app.Run();
