using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace CrmApp.Controllers;

[ApiController]
[Route("auth")]
public class AuthController : ControllerBase
{
    private readonly AuthService _authService;
    private readonly ILogger<AuthController> _logger;

    public AuthController(AuthService authService, ILogger<AuthController> logger)
    {
        _authService = authService;
        _logger = logger;
    }

    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        _logger.LogInformation("Registration attempt for username: {Username}", request.Username);

        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password) || string.IsNullOrWhiteSpace(request.Name))
        {
            _logger.LogWarning("Registration failed: Missing required fields");
            return BadRequest(new { error = "Username, password, and name are required" });
        }

        if (request.Password.Length < 6)
        {
            _logger.LogWarning("Registration failed: Password too short");
            return BadRequest(new { error = "Password must be at least 6 characters long" });
        }

        var (success, error, userId) = await _authService.RegisterAsync(
            request.Username, 
            request.Password, 
            request.Name,
            request.Roles,
            request.UserInfo
        );

        if (!success)
        {
            _logger.LogWarning("Registration failed for {Username}: {Error}", request.Username, error);
            return BadRequest(new { error });
        }

        _logger.LogInformation("User registered successfully: {Username} with ID: {UserId}", request.Username, userId);
        return Created("", new 
        { 
            message = "User registered successfully", 
            userId 
        });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        _logger.LogInformation("Login attempt for username: {Username}", request.Username);
        _logger.LogDebug("Login request body - Username: '{Username}', Password length: {PasswordLength}", 
            request.Username ?? "null", 
            request.Password?.Length ?? 0);

        if (string.IsNullOrWhiteSpace(request.Username) || string.IsNullOrWhiteSpace(request.Password))
        {
            _logger.LogWarning("Login failed: Missing credentials - Username: '{Username}', Password: '{HasPassword}'", 
                request.Username ?? "null", 
                string.IsNullOrWhiteSpace(request.Password) ? "empty" : "provided");
            return BadRequest(new { error = "Username and password are required" });
        }

        var (success, error, token, userId, roles) = await _authService.LoginAsync(request.Username, request.Password);

        if (!success)
        {
            _logger.LogWarning("Login failed for {Username}: {Error}", request.Username, error);
            return Unauthorized(new { error });
        }

        _logger.LogInformation("Login successful for {Username} (ID: {UserId}) with roles: {Roles}", 
            request.Username, userId, string.Join(", ", roles ?? new List<string>()));

        return Ok(new 
        { 
            message = "Login successful",
            token,
            userId,
            roles
        });
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> GetCurrentUser()
    {
        var userId = User.FindFirst("userId")?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            _logger.LogWarning("Invalid token: userId claim not found");
            return Unauthorized(new { error = "Invalid token" });
        }

        var (user, roles) = await _authService.GetUserWithRolesAsync(userId);
        if (user == null)
        {
            _logger.LogWarning("User not found for ID: {UserId}", userId);
            return NotFound(new { error = "User not found" });
        }

        _logger.LogInformation("User info retrieved for: {UserId}", userId);
        return Ok(new { user, roles });
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var userId = User.FindFirst("userId")?.Value;
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new { error = "Invalid token" });
        }

        if (string.IsNullOrWhiteSpace(request.CurrentPassword) || string.IsNullOrWhiteSpace(request.NewPassword))
        {
            return BadRequest(new { error = "Current password and new password are required" });
        }

        if (request.NewPassword.Length < 6)
        {
            return BadRequest(new { error = "New password must be at least 6 characters long" });
        }

        var success = await _authService.ChangePasswordAsync(userId, request.CurrentPassword, request.NewPassword);
        if (!success)
        {
            _logger.LogWarning("Password change failed for user: {UserId}", userId);
            return BadRequest(new { error = "Current password is incorrect" });
        }

        _logger.LogInformation("Password changed successfully for user: {UserId}", userId);
        return Ok(new { message = "Password changed successfully" });
    }

    // === ROLE MANAGEMENT ENDPOINTS ===

    [HttpGet("roles")]
    [AllowAnonymous]
    public IActionResult GetAvailableRoles()
    {
        return Ok(new { roles = UserRoles.AllRoles });
    }

    [HttpGet("users/{userId}/roles")]
    [Authorize(Roles = "Admin,SalesManager")]
    public async Task<IActionResult> GetUserRoles(string userId)
    {
        var roles = await _authService.GetUserRolesAsync(userId);
        if (roles == null)
        {
            return NotFound(new { error = "User not found" });
        }

        return Ok(new { userId, roles });
    }

    [HttpPost("users/{userId}/roles")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> AddRoleToUser(string userId, AddRoleRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Role))
        {
            return BadRequest(new { error = "Role is required" });
        }

        var (success, error) = await _authService.AddRoleToUserAsync(userId, request.Role);
        if (!success)
        {
            return BadRequest(new { error });
        }

        _logger.LogInformation("Role {Role} added to user {UserId}", request.Role, userId);
        return Ok(new { message = $"Role '{request.Role}' added to user successfully" });
    }

    [HttpDelete("users/{userId}/roles/{role}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> RemoveRoleFromUser(string userId, string role)
    {
        var (success, error) = await _authService.RemoveRoleFromUserAsync(userId, role);
        if (!success)
        {
            return BadRequest(new { error });
        }

        _logger.LogInformation("Role {Role} removed from user {UserId}", role, userId);
        return Ok(new { message = $"Role '{role}' removed from user successfully" });
    }

    [HttpPut("users/{userId}/roles")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> SetUserRoles(string userId, SetRolesRequest request)
    {
        if (request.Roles == null || request.Roles.Count == 0)
        {
            return BadRequest(new { error = "At least one role is required" });
        }

        var (success, error) = await _authService.SetUserRolesAsync(userId, request.Roles);
        if (!success)
        {
            return BadRequest(new { error });
        }

        _logger.LogInformation("Roles updated for user {UserId}: {Roles}", userId, string.Join(", ", request.Roles));
        return Ok(new { message = "User roles updated successfully", roles = request.Roles });
    }
}

// UPDATED: Use property syntax instead of positional parameters
public class RegisterRequest
{
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public List<string>? Roles { get; set; }
    public UserInfo? UserInfo { get; set; }
}

public class LoginRequest
{
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class ChangePasswordRequest
{
    public string CurrentPassword { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
}

public class AddRoleRequest
{
    public string Role { get; set; } = string.Empty;
}

public class SetRolesRequest
{
    public List<string> Roles { get; set; } = new();
}
