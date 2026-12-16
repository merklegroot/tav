using System.Text.Json.Serialization;

namespace Tav.Models;

public record Room
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public Dictionary<string, string>? Exits { get; init; }

    [JsonConverter(typeof(GroundItemsJsonConverter))]
    public List<GroundItemStack>? GroundItems { get; init; }

    /// <summary>Monster ids that can spawn when the player fights in this room; pick one at random each encounter.</summary>
    public List<string>? EncounterMonsterIds { get; init; }

    /// <summary>When true, the main menu offers rest here (e.g. an inn) that refills HP to max.</summary>
    public bool AllowSleep { get; init; }

    /// <summary>When true, the main menu opens buy/sell trade here.</summary>
    public bool AllowShop { get; init; }

    public bool IsInitialRoom { get; init; }

    /// <summary>Floor of this room. Zero is the ground floor. A lower number is further down.</summary>
    public int Level { get; init; }
}
