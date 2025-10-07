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

    public async Task<(bool success, string? error, string? userId)> RegisterAsync(string username, string password, string name, UserInfo? userInfo = null)
    {
        // Check if username already exists
        var existingCredential = await _credentials.Find(c => c.Username == username).FirstOrDefaultAsync();
        if (existingCredential != null)
        {
            return (false, "Username already exists", null);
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
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _credentials.InsertOneAsync(credential);

        return (true, null, user.Id);
    }

    public async Task<(bool success, string? error, string? token, string? userId)> LoginAsync(string username, string password)
    {
        // Find credentials by username
        var credential = await _credentials.Find(c => c.Username == username).FirstOrDefaultAsync();
        if (credential == null)
        {
            return (false, "Invalid username or password", null, null);
        }

        // Verify password
        if (!BCrypt.Net.BCrypt.Verify(password, credential.PasswordHash))
        {
            return (false, "Invalid username or password", null, null);
        }

        // Get user details
        var user = await _users.Find(u => u.Id == credential.UserId).FirstOrDefaultAsync();
        if (user == null)
        {
            return (false, "User not found", null, null);
        }

        // Generate JWT token
        var token = GenerateJwtToken(credential.UserId, username);

        return (true, null, token, credential.UserId);
    }

    public async Task<User?> GetUserByIdAsync(string userId)
    {
        return await _users.Find(u => u.Id == userId).FirstOrDefaultAsync();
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

    private string GenerateJwtToken(string userId, string username)
    {
        var securityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.SecretKey));
        var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);

        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, userId),
            new Claim(JwtRegisteredClaimNames.UniqueName, username),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim("userId", userId) // Custom claim for easy access
        };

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
