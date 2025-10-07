using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace CrmApp.Models;

// --- User ---
[BsonIgnoreExtraElements]
public class User
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = string.Empty;

    [BsonElement("name")]
    public string Name { get; set; } = string.Empty;

    [BsonElement("userInfo")]
    public UserInfo UserInfo { get; set; } = new();
}

public class UserInfo
{
    [BsonElement("address")]
    public string Address { get; set; } = string.Empty;
    
    [BsonElement("company")]
    public string Company { get; set; } = string.Empty;
}

// --- Contact ---
[BsonIgnoreExtraElements]
public class Contact
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = string.Empty;

    [BsonElement("owner_id")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string OwnerId { get; set; } = string.Empty;

    [BsonElement("firstName")]
    public string FirstName { get; set; } = string.Empty;

    [BsonElement("lastName")]
    public string LastName { get; set; } = string.Empty;

    [BsonElement("email")]
    public string Email { get; set; } = string.Empty;

    [BsonElement("phone")]
    public string Phone { get; set; } = string.Empty;

    [BsonElement("company")]
    public string Company { get; set; } = string.Empty;

    [BsonElement("jobTitle")]
    public string JobTitle { get; set; } = string.Empty;

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// --- Deal Stage Enum (Simplified - Custom serializer handles the mapping) ---
public enum DealStage
{
    LeadIdentified,
    MeetingScheduled,
    DemoCompleted,
    ProposalSent,
    FollowUp,
    ContractSent,
    ClosedWon,
    ClosedLost
}

// --- Deal ---
[BsonIgnoreExtraElements]
public class Deal
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = string.Empty;

    [BsonElement("owner_id")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string OwnerId { get; set; } = string.Empty;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("description")]
    public string Description { get; set; } = string.Empty;

    [BsonElement("deal_amount")]
    public double DealAmount { get; set; }

    [BsonElement("stage")]
    public DealStage Stage { get; set; } = DealStage.LeadIdentified;

    [BsonElement("probability")]
    public double Probability { get; set; }

    [BsonElement("expectedCloseDate")]
    public DateTime? ExpectedCloseDate { get; set; }

    [BsonElement("actualCloseDate")]
    public DateTime? ActualCloseDate { get; set; }

    [BsonElement("contacts")]
    [BsonRepresentation(BsonType.ObjectId)]
    public List<string> Contacts { get; set; } = new();

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// --- Note ---
[BsonIgnoreExtraElements]
public class Note
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = string.Empty;

    [BsonElement("owner_id")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string OwnerId { get; set; } = string.Empty;

    [BsonElement("deal")]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? DealId { get; set; }

    [BsonElement("contacts")]
    [BsonRepresentation(BsonType.ObjectId)]
    public List<string> ContactIds { get; set; } = new();

    [BsonElement("meetingDate")]
    public DateTime MeetingDate { get; set; } = DateTime.UtcNow;

    [BsonElement("title")]
    public string Title { get; set; } = string.Empty;

    [BsonElement("noteContent")]
    public string NoteContent { get; set; } = string.Empty;

    [BsonElement("contentVector")]
    public List<double> ContentVector { get; set; } = new();

    [BsonElement("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [BsonElement("updatedAt")]
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// Projection model for vector search results
public class NoteSearchResult : Note
{
    [BsonElement("score")]
    public double Score { get; set; }
}
