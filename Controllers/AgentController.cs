using Daemo.SDK;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using MongoDB.Bson;

namespace CrmApp.Controllers;

[ApiController]
[Route("api/agent")]
[Authorize]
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

        _logger.LogInformation("Received agent query: '{Query}' for thread ID: '{ThreadId}' with Role: '{Role}'", request.Query, request.ThreadId ?? "new thread", request.Role ?? "none");

        // The LLM and Storage configuration are handled by the client's default settings in Program.cs
        var result = await _agentClient.ProcessQueryAsync(request.Query, request.ThreadId, request.Role, request.Context);

        if (!result.Success)
        {
            return StatusCode(500, new { error = "Agent failed to process the query.", details = result.ErrorMessage });
        }

        return Ok(result);
    }

    [HttpPost("thread")]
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
}

public record AgentQueryRequest(
    string Query, 
    string? ThreadId,
    string? Role,
    Dictionary<string, string>? Context
);
