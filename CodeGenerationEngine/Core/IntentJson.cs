using System.Text.Json;
using System.Text.Json.Serialization;
using CodeGenerationEngine.Models;

namespace CodeGenerationEngine.Core;

/// <summary>
/// How intents.json and learned.json write an <see cref="IntentType"/>: by name. Both once wrote
/// the number, and intents were later inserted in the middle of the enum, so an old number now
/// names a different intent. A number in either file is therefore never read as an intent.
/// </summary>
internal static class IntentJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<IntentType>(allowIntegerValues: false) }
    };

    /// <summary>What the "Intent" property of one stored row holds.</summary>
    public enum Stored
    {
        /// <summary>A name the enum still declares.</summary>
        Name,

        /// <summary>A number: written by an older build whose enum order is unknown.</summary>
        Number,

        /// <summary>Missing, or a name the enum no longer declares.</summary>
        Unusable
    }

    public static Stored Classify(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("Intent", out var intent))
            return Stored.Unusable;

        if (intent.ValueKind == JsonValueKind.Number)
            return Stored.Number;

        // Enum.TryParse would also take "5" or "A, B"; only a declared name is a name.
        return intent.ValueKind == JsonValueKind.String
               && Enum.GetNames<IntentType>().Contains(intent.GetString(), StringComparer.Ordinal)
            ? Stored.Name
            : Stored.Unusable;
    }
}
