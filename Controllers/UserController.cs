using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using Microsoft.AspNetCore.Authorization;

namespace CrmApp.Controllers;

[ApiController]
[Route("users")]
[Authorize(Roles = "Admin")]
public class UsersController : ControllerBase
{
    private readonly CrmService _crmService;

    public UsersController(CrmService crmService) => _crmService = crmService;

    [HttpGet]
    public async Task<ActionResult> Get() => Ok(new { users = await _crmService.GetAllUsersAsync() });

    [HttpGet("{id}")]
    public async Task<ActionResult> Get(string id)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid user ID format" });
        var user = await _crmService.GetUserByIdAsync(id);
        if (user is null) return NotFound(new { error = "User not found" });
        return Ok(new { user });
    }

    [HttpPost]
    public async Task<IActionResult> Post(CreateUserRequest request)
    {
        if (string.IsNullOrEmpty(request.Name)) return BadRequest(new { error = "Name is required" });
        
        var user = new User 
        { 
            Name = request.Name,
            UserInfo = request.UserInfo ?? new UserInfo()
        };
        
        var newId = await _crmService.CreateUserAsync(user);
        return CreatedAtAction(nameof(Get), new { id = newId }, new { message = "User created successfully", userId = newId });
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, UpdateUserRequest request)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid user ID format" });
        var user = await _crmService.GetUserByIdAsync(id);
        if (user is null) return NotFound(new { error = "User not found" });

        // Update only provided fields
        if (request.Name != null) user.Name = request.Name;
        if (request.UserInfo != null) user.UserInfo = request.UserInfo;
        
        await _crmService.UpdateUserAsync(id, user);
        return Ok(new { message = "User updated successfully" });
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        if (!ObjectId.TryParse(id, out _)) return BadRequest(new { error = "Invalid user ID format" });
        var user = await _crmService.GetUserByIdAsync(id);
        if (user is null) return NotFound(new { error = "User not found" });
        await _crmService.DeleteUserAsync(id);
        return Ok(new { message = "User deleted successfully" });
    }
}

public record CreateUserRequest(string Name, UserInfo? UserInfo);
public record UpdateUserRequest(string? Name, UserInfo? UserInfo);
