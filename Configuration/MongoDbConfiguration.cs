using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Bson;
using CrmApp.Models;

namespace CrmApp.Configuration;

public static class MongoDbConfiguration
{
    private static bool _isConfigured = false;

    public static void Configure()
    {
        if (_isConfigured) return;

        // Register custom serializer for DealStage enum
        BsonSerializer.RegisterSerializer(typeof(DealStage), new DealStageSerializer());
        
        _isConfigured = true;
    }
}

public class DealStageSerializer : SerializerBase<DealStage>
{
    private static readonly Dictionary<string, DealStage> StringToEnumMap = new()
    {
        ["Lead Identified"] = DealStage.LeadIdentified,
        ["Meeting Scheduled"] = DealStage.MeetingScheduled,
        ["Demo Completed"] = DealStage.DemoCompleted,
        ["Proposal Sent"] = DealStage.ProposalSent,
        ["Follow-Up"] = DealStage.FollowUp,
        ["Contract Sent"] = DealStage.ContractSent,
        ["Closed Won"] = DealStage.ClosedWon,
        ["Closed Lost"] = DealStage.ClosedLost
    };

    private static readonly Dictionary<DealStage, string> EnumToStringMap = StringToEnumMap
        .ToDictionary(kvp => kvp.Value, kvp => kvp.Key);

    public override DealStage Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
    {
        var reader = context.Reader;
        var value = reader.ReadString();
        
        if (StringToEnumMap.TryGetValue(value, out var enumValue))
        {
            return enumValue;
        }
        
        // Fallback: try direct enum parsing (for any values that might be stored as enum names)
        if (Enum.TryParse<DealStage>(value, true, out var directValue))
        {
            return directValue;
        }
        
        throw new FormatException($"Unable to parse '{value}' as DealStage");
    }

    public override void Serialize(BsonSerializationContext context, BsonSerializationArgs args, DealStage value)
    {
        var writer = context.Writer;
        
        if (EnumToStringMap.TryGetValue(value, out var stringValue))
        {
            writer.WriteString(stringValue);
        }
        else
        {
            writer.WriteString(value.ToString());
        }
    }
}
