using Daemo.SDK;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;

namespace CrmApp.Controllers;

[ApiController]
[Route("api/agent")]
[Authorize] // Require JWT authentication
public class AgentController : ControllerBase
{
    private readonly DaemoClient _agentClient;
    private readonly ILogger<AgentController> _logger;

    public AgentController(DaemoClient agentClient, ILogger<AgentController> logger)
    {
        _agentClient = agentClient;
        _logger = logger;
    }

    [HttpPost("ask")]
    public async Task<IActionResult> Ask([FromBody] AgentQueryRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            return BadRequest(new { error = "Query cannot be empty." });
        }

        // Extract userId and roles from JWT token
        var userId = User.FindFirst("userId")?.Value;
        var roles = User.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList();
        
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new { error = "Invalid token: userId not found" });
        }

        // Determine the primary role (for single-role RBAC in Daemo)
        var primaryRole = DeterminePrimaryRole(roles);

        _logger.LogInformation(
            "Agent query from user {UserId} with role {Role}: {Query}", 
            userId, 
            primaryRole, 
            request.Query);

        // Build context with userId and role for automatic injection
        var context = new Dictionary<string, string>
        {
            ["ownerId"] = userId,
            ["userId"] = userId
        };

        // Merge any additional context from the request
        if (request.Context != null)
        {
            foreach (var kvp in request.Context)
            {
                context[kvp.Key] = kvp.Value;
            }
        }

        // The LLM and Storage configuration are handled by the client's default settings in Program.cs
        var result = await _agentClient.ProcessQueryAsync(
            request.Query, 
            request.ThreadId, 
            primaryRole, // Pass role for RBAC
            context      // Pass context for parameter injection
        );

        if (!result.Success)
        {
            return StatusCode(500, new 
            { 
                error = "Agent failed to process the query.", 
                details = result.ErrorMessage 
            });
        }

        return Ok(result);
    }

    [HttpPost("thread")]
    public async Task<IActionResult> CreateThread()
    {
        var result = await _agentClient.CreateThreadAsync();
        if (!result.Success)
        {
            return StatusCode(500, new 
            { 
                error = "Failed to create a new thread.", 
                details = result.ErrorMessage 
            });
        }
        return Ok(new { threadId = result.ThreadId });
    }

    [HttpGet("threads")]
    public async Task<IActionResult> ListThreads()
    {
        var result = await _agentClient.ListThreadsAsync();
        if (!result.Success)
        {
            return StatusCode(500, new 
            { 
                error = "Failed to list threads.", 
                details = result.ErrorMessage 
            });
        }
        return Ok(result.Threads);
    }

    /// <summary>
    /// Determines the primary role for RBAC. Priority: Admin > SalesManager > SalesRep
    /// </summary>
    private static string DeterminePrimaryRole(List<string> roles)
    {
        if (roles.Contains("Admin")) return "Admin";
        if (roles.Contains("SalesManager")) return "SalesManager";
        if (roles.Contains("SalesRep")) return "SalesRep";
        return "SalesRep"; // Default fallback
    }
}

public record AgentQueryRequest(
    string Query, 
    string? ThreadId,
    Dictionary<string, string>? Context
);
