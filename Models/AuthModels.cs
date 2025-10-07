using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace CrmApp.Models;

// Stored in user_credentials collection
[BsonIgnoreExtraElements]
public class UserCredential
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = string.Empty;

    [BsonElement("user_id")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string UserId { get; set; } = string.Empty;

    [BsonElement("username")]
    public string Username { get; set; } = string.Empty;

    [BsonElement("password_hash")]
    public string PasswordHash { get; set; } = string.Empty;

    [BsonElement("roles")]
    public List<string> Roles { get; set; } = new(); // Add roles field

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// JWT Configuration
public class JwtSettings
{
    public string SecretKey { get; set; } = string.Empty;
    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public int ExpirationMinutes { get; set; } = 60;
}

// Standard roles for the CRM system
public static class UserRoles
{
    public const string Admin = "Admin";
    public const string SalesManager = "SalesManager";
    public const string SalesRep = "SalesRep";

    public static readonly List<string> AllRoles = new()
    {
        Admin,
        SalesManager,
        SalesRep
    };

    public static bool IsValidRole(string role)
    {
        return AllRoles.Contains(role);
    }
}
