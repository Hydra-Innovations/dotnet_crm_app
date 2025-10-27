using Daemo.SDK;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Runtime.CompilerServices;
using CrmApp.Extensions;

namespace CrmApp.Controllers;

[ApiController]
[Route("api/agent")]
[Authorize] // Require JWT authentication for all agent interactions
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

        var userId = User.FindFirst("userId")?.Value;
        var roles = User.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList();
        
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new { error = "Invalid token: userId not found" });
        }

        var primaryRole = DeterminePrimaryRole(roles);

        _logger.LogInformation(
            "Agent query from user {UserId} with role {Role} in thread {ThreadId}: {Query}", 
            userId, 
            primaryRole, 
            request.ThreadId ?? "new",
            request.Query);

        var context = new Dictionary<string, string>
        {
            ["ownerId"] = userId,
            ["userId"] = userId,
            ["role"] = primaryRole
        };

        if (request.Context != null)
        {
            foreach (var kvp in request.Context)
            {
                context[kvp.Key] = kvp.Value;
            }
        }

        var result = await _agentClient.ProcessQueryAsync(
            request.Query, 
            request.ThreadId, 
            primaryRole,
            context
        );

        if (!result.Success)
        {
            return StatusCode(500, new { error = "Agent failed to process the query.", details = result.ErrorMessage });
        }

        return Ok(result);
    }

    [HttpPost("ask-stream")]
    public async Task AskStream([FromBody] AgentQueryRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
        {
            Response.StatusCode = 400;
            await Response.WriteAsync("Query cannot be empty.");
            return;
        }

        var userId = User.FindFirst("userId")?.Value;
        var roles = User.FindAll(ClaimTypes.Role).Select(c => c.Value).ToList();
        
        if (string.IsNullOrEmpty(userId))
        {
            Response.StatusCode = 401;
            await Response.WriteAsync("Invalid token: userId not found");
            return;
        }

        // Set headers for Server-Sent Events (SSE)
        Response.Headers.Append("Content-Type", "text/event-stream");
        Response.Headers.Append("Cache-Control", "no-cache");
        Response.Headers.Append("Connection", "keep-alive");

        var primaryRole = DeterminePrimaryRole(roles);

        var context = new Dictionary<string, string>
        {
            ["ownerId"] = userId,
            ["userId"] = userId,
            ["role"] = primaryRole
        };
        
        var stream = _agentClient.ProcessQueryStreamedAsync(
            request.Query,
            request.ThreadId,
            primaryRole,
            context,
            cancellationToken: HttpContext.RequestAborted // This is crucial for cancellation
        );
        
        var jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        try
        {
            await foreach (var streamEvent in stream)
            {
                var eventType = streamEvent.Type.ToString().ToLowerInvariant();
                var jsonData = JsonSerializer.Serialize(streamEvent, jsonOptions);

                await Response.WriteAsync($"event: {eventType}\n");
                await Response.WriteAsync($"data: {jsonData}\n\n");
                await Response.Body.FlushAsync();
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Request was cancelled by the client.");
        }
        finally
        {
            _logger.LogInformation("Agent stream finished for user {UserId}.", userId);
        }
    }

    [HttpPost("threads")]
    public async Task<IActionResult> CreateThread()
    {
        var result = await _agentClient.CreateThreadAsync();
        if (!result.Success)
        {
            return StatusCode(500, new { error = "Failed to create a new thread.", details = result.ErrorMessage });
        }
        return Ok(new { threadId = result.ThreadId });
    }

    [HttpGet("threads")]
    public async Task<IActionResult> ListThreads()
    {
        var result = await _agentClient.ListThreadsAsync();
        if (!result.Success)
        {
            return StatusCode(500, new { error = "Failed to list threads.", details = result.ErrorMessage });
        }
        return Ok(result.Threads);
    }

    [HttpGet("threads/{id}")]
    public async Task<IActionResult> GetThread(string id)
    {
        var result = await _agentClient.GetThreadAsync(id);
        if (!result.Success || result.Thread == null)
        {
            return NotFound(new { error = "Thread not found or failed to retrieve.", details = result.ErrorMessage });
        }
        return Ok(result);
    }

    [HttpDelete("threads/{id}")]
    public async Task<IActionResult> DeleteThread(string id)
    {
        var result = await _agentClient.DeleteThreadAsync(id);
        if (!result.Success)
        {
            return StatusCode(500, new { error = "Failed to delete thread.", details = result.ErrorMessage });
        }
        return Ok(new { message = $"Thread {id} deleted successfully." });
    }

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
