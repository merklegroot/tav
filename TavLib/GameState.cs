using Tav.Models;

namespace Tav;

public record GameState
{
    /// <summary>Spawn room from room data (<c>isInitialRoom: true</c>); used after combat defeat to move the player back.</summary>
    public Room InitialRoom { get; init; }

    public Room CurrentRoom { get; set; }
    public bool ShouldExit { get; set; }

    /// <summary>Set when the Ashen Baron falls — the winning condition.</summary>
    public bool GameWon { get; set; }

    /// <summary>True until the victory screen is answered with continue or quit.</summary>
    public bool VictoryPending { get; set; }

    /// <summary>Set when the warden's key has been used on the great hall's north doors.</summary>
    public bool ThroneRoomOpen { get; set; }

    /// <summary>One-shot line under the room description. Cleared after it has been shown.</summary>
    public string? EntranceNotice { get; set; }

    /// <summary>When false, walking into a room does not roll a random fight. (F)ight still starts one.</summary>
    public bool EncountersEnabled { get; set; } = true;
    public int HitPoints { get; set; }
    public int MaxHitPoints { get; set; }
    public int Strength { get; set; }
    public int Dexterity { get; set; }
    public int Gold { get; set; }

    /// <summary>Total lifetime experience; level is derived via <see cref="PlayerLeveling"/>.</summary>
    public int Experience { get; set; }

    public List<string> Inventory { get; } = [];

    /// <summary>Canonical manipulative id for the wielded weapon, or null.</summary>
    public string? EquippedWeaponId { get; set; }

    /// <summary>Canonical manipulative id for the worn helmet (helmet, crown, …), or null.</summary>
    public string? EquippedHelmetId { get; set; }

    /// <summary>Canonical manipulative id for worn body armor (chain mail, …), or null.</summary>
    public string? EquippedBodyArmorId { get; set; }

    /// <summary>Item stacks on the floor, keyed by lowercase room id.</summary>
    public Dictionary<string, List<GroundItemStack>> GroundItemsByRoomId { get; } =
        new(StringComparer.OrdinalIgnoreCase);

    public GameState(Room start, IReadOnlyList<string> startingInventory)
    {
        InitialRoom = start;
        CurrentRoom = start;
        MaxHitPoints = 20;
        HitPoints = MaxHitPoints;
        Strength = 12;
        Dexterity = 14;
        foreach (string id in startingInventory)
            Inventory.Add(id);
    }
}
