using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Driver;
using CrmApp.Models;
using BCrypt.Net;

namespace CrmApp.Services;

public class AuthService
{
    private readonly IMongoCollection<UserCredential> _credentials;
    private readonly IMongoCollection<User> _users;
    private readonly JwtSettings _jwtSettings;

    public AuthService(IConfiguration config)
    {
        var connectionString = config["MONGODB_URI"] ?? throw new InvalidOperationException("MONGODB_URI not configured");
        var databaseName = config["MONGODB_DB_NAME"] ?? "daemo_crm";

        var client = new MongoClient(connectionString);
        var database = client.GetDatabase(databaseName);

        _credentials = database.GetCollection<UserCredential>("user_credentials");
        _users = database.GetCollection<User>("users");

        _jwtSettings = new JwtSettings
        {
            SecretKey = config["JWT_SECRET_KEY"] ?? throw new InvalidOperationException("JWT_SECRET_KEY not configured"),
            Issuer = config["JWT_ISSUER"] ?? "CrmApp",
            Audience = config["JWT_AUDIENCE"] ?? "CrmApp",
            ExpirationMinutes = int.Parse(config["JWT_EXPIRATION_MINUTES"] ?? "60")
        };
    }

    public async Task<(bool success, string? error, string? userId)> RegisterAsync(
        string username, 
        string password, 
        string name, 
        List<string>? roles = null,
        UserInfo? userInfo = null)
    {
        // Check if username already exists
        var existingCredential = await _credentials.Find(c => c.Username == username).FirstOrDefaultAsync();
        if (existingCredential != null)
        {
            return (false, "Username already exists", null);
        }

        // Validate roles if provided
        var userRoles = roles ?? new List<string> { UserRoles.SalesRep }; // Default to SalesRep
        foreach (var role in userRoles)
        {
            if (!UserRoles.IsValidRole(role))
            {
                return (false, $"Invalid role: {role}. Valid roles are: {string.Join(", ", UserRoles.AllRoles)}", null);
            }
        }

        // Create user first
        var user = new User
        {
            Name = name,
            UserInfo = userInfo ?? new UserInfo()
        };
        await _users.InsertOneAsync(user);

        // Hash password and create credentials
        var passwordHash = BCrypt.Net.BCrypt.HashPassword(password);
        var credential = new UserCredential
        {
            UserId = user.Id,
            Username = username,
            PasswordHash = passwordHash,
            Roles = userRoles,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _credentials.InsertOneAsync(credential);

        return (true, null, user.Id);
    }

    public async Task<(bool success, string? error, string? token, string? userId, List<string>? roles)> LoginAsync(string username, string password)
    {
        // Find credentials by username
        var credential = await _credentials.Find(c => c.Username == username).FirstOrDefaultAsync();
        if (credential == null)
        {
            return (false, "Invalid username or password", null, null, null);
        }

        // Verify password
        if (!BCrypt.Net.BCrypt.Verify(password, credential.PasswordHash))
        {
            return (false, "Invalid username or password", null, null, null);
        }

        // Get user details
        var user = await _users.Find(u => u.Id == credential.UserId).FirstOrDefaultAsync();
        if (user == null)
        {
            return (false, "User not found", null, null, null);
        }

        // Generate JWT token with roles
        var token = GenerateJwtToken(credential.UserId, username, credential.Roles);

        return (true, null, token, credential.UserId, credential.Roles);
    }

    public async Task<User?> GetUserByIdAsync(string userId)
    {
        return await _users.Find(u => u.Id == userId).FirstOrDefaultAsync();
    }

    public async Task<(User? user, List<string>? roles)> GetUserWithRolesAsync(string userId)
    {
        var user = await _users.Find(u => u.Id == userId).FirstOrDefaultAsync();
        if (user == null)
        {
            return (null, null);
        }

        var credential = await _credentials.Find(c => c.UserId == userId).FirstOrDefaultAsync();
        return (user, credential?.Roles);
    }

    public async Task<bool> ChangePasswordAsync(string userId, string currentPassword, string newPassword)
    {
        var credential = await _credentials.Find(c => c.UserId == userId).FirstOrDefaultAsync();
        if (credential == null)
        {
            return false;
        }

        // Verify current password
        if (!BCrypt.Net.BCrypt.Verify(currentPassword, credential.PasswordHash))
        {
            return false;
        }

        // Hash new password and update
        var newPasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        var update = Builders<UserCredential>.Update
            .Set(c => c.PasswordHash, newPasswordHash)
            .Set(c => c.UpdatedAt, DateTime.UtcNow);

        var result = await _credentials.UpdateOneAsync(c => c.UserId == userId, update);
        return result.ModifiedCount > 0;
    }

    public async Task<(bool success, string? error)> AddRoleToUserAsync(string userId, string role)
    {
        if (!UserRoles.IsValidRole(role))
        {
            return (false, $"Invalid role: {role}. Valid roles are: {string.Join(", ", UserRoles.AllRoles)}");
        }

        var credential = await _credentials.Find(c => c.UserId == userId).FirstOrDefaultAsync();
        if (credential == null)
        {
            return (false, "User not found");
        }

        if (credential.Roles.Contains(role))
        {
            return (false, "User already has this role");
        }

        var update = Builders<UserCredential>.Update
            .Push(c => c.Roles, role)
            .Set(c => c.UpdatedAt, DateTime.UtcNow);

        var result = await _credentials.UpdateOneAsync(c => c.UserId == userId, update);
        return (result.ModifiedCount > 0, null);
    }

    public async Task<(bool success, string? error)> RemoveRoleFromUserAsync(string userId, string role)
    {
        var credential = await _credentials.Find(c => c.UserId == userId).FirstOrDefaultAsync();
        if (credential == null)
        {
            return (false, "User not found");
        }

        if (!credential.Roles.Contains(role))
        {
            return (false, "User does not have this role");
        }

        // Prevent removing the last role
        if (credential.Roles.Count == 1)
        {
            return (false, "Cannot remove the last role from a user");
        }

        var update = Builders<UserCredential>.Update
            .Pull(c => c.Roles, role)
            .Set(c => c.UpdatedAt, DateTime.UtcNow);

        var result = await _credentials.UpdateOneAsync(c => c.UserId == userId, update);
        return (result.ModifiedCount > 0, null);
    }

    public async Task<(bool success, string? error)> SetUserRolesAsync(string userId, List<string> roles)
    {
        if (roles == null || roles.Count == 0)
        {
            return (false, "At least one role is required");
        }

        foreach (var role in roles)
        {
            if (!UserRoles.IsValidRole(role))
            {
                return (false, $"Invalid role: {role}. Valid roles are: {string.Join(", ", UserRoles.AllRoles)}");
            }
        }

        var credential = await _credentials.Find(c => c.UserId == userId).FirstOrDefaultAsync();
        if (credential == null)
        {
            return (false, "User not found");
        }

        var update = Builders<UserCredential>.Update
            .Set(c => c.Roles, roles)
            .Set(c => c.UpdatedAt, DateTime.UtcNow);

        var result = await _credentials.UpdateOneAsync(c => c.UserId == userId, update);
        return (result.ModifiedCount > 0, null);
    }

    public async Task<List<string>?> GetUserRolesAsync(string userId)
    {
        var credential = await _credentials.Find(c => c.UserId == userId).FirstOrDefaultAsync();
        return credential?.Roles;
    }

    private string GenerateJwtToken(string userId, string username, List<string> roles)
    {
        var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.SecretKey));
        var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new Claim(JwtRegisteredClaimNames.Sub, userId),
            new Claim(JwtRegisteredClaimNames.UniqueName, username),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim("userId", userId) // Custom claim for easy access
        };

        // Add role claims
        foreach (var role in roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var token = new JwtSecurityToken(
            issuer: _jwtSettings.Issuer,
            audience: _jwtSettings.Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(_jwtSettings.ExpirationMinutes),
            signingCredentials: credentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
