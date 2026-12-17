using Tav.Store;

namespace Tav;

/// <summary>Weapon, helmet, and body armor chosen from what the player is carrying.</summary>
public class AutoEquipLoadout
{
    public string? WeaponId { get; init; }
    public string? HelmetId { get; init; }
    public string? BodyArmorId { get; init; }
}

/// <summary>
/// Picks the strongest piece in each slot. A weapon wins on attack bonus.
/// A helmet wins on armor, then attack bonus. Body armor wins on armor.
/// A worn piece stays when nothing carried is strictly better.
/// </summary>
public static class AutoEquip
{
    public static AutoEquipLoadout Choose(
        IReadOnlyList<string> inventory,
        AutoEquipLoadout worn,
        Func<string, ManipulativeDefinition?> lookup)
    {
        return new AutoEquipLoadout
        {
            WeaponId = Best(inventory, worn.WeaponId, lookup, IsWeapon, BetterWeapon),
            HelmetId = Best(inventory, worn.HelmetId, lookup, IsHelmet, BetterHelmet),
            BodyArmorId = Best(inventory, worn.BodyArmorId, lookup, IsBodyArmor, BetterBodyArmor),
        };
    }

    /// <summary>Wears the best piece in each slot from <paramref name="state"/>'s inventory.</summary>
    public static void Wear(GameState state, Func<string, ManipulativeDefinition?> lookup)
    {
        AutoEquipLoadout chosen = Choose(
            state.Inventory,
            new AutoEquipLoadout
            {
                WeaponId = state.EquippedWeaponId,
                HelmetId = state.EquippedHelmetId,
                BodyArmorId = state.EquippedBodyArmorId,
            },
            lookup);
        state.EquippedWeaponId = chosen.WeaponId;
        state.EquippedHelmetId = chosen.HelmetId;
        state.EquippedBodyArmorId = chosen.BodyArmorId;
    }

    private static bool IsWeapon(ManipulativeDefinition def) => def.IsEquippableWeapon;

    private static bool IsHelmet(ManipulativeDefinition def) => def.IsEquippableHelmet;

    private static bool IsBodyArmor(ManipulativeDefinition def) => def.IsEquippableBodyArmor;

    private static bool BetterWeapon(ManipulativeDefinition candidate, ManipulativeDefinition current) =>
        Attack(candidate) > Attack(current);

    private static bool BetterHelmet(ManipulativeDefinition candidate, ManipulativeDefinition current)
    {
        int armor = Armor(candidate);
        int wornArmor = Armor(current);
        if (armor != wornArmor)
            return armor > wornArmor;

        return Attack(candidate) > Attack(current);
    }

    private static bool BetterBodyArmor(ManipulativeDefinition candidate, ManipulativeDefinition current) =>
        Armor(candidate) > Armor(current);

    private static int Attack(ManipulativeDefinition def) => def.AttackBonus ?? 0;

    private static int Armor(ManipulativeDefinition def) => def.Armor ?? 0;

    private static string? Best(
        IReadOnlyList<string> inventory,
        string? wornId,
        Func<string, ManipulativeDefinition?> lookup,
        Func<ManipulativeDefinition, bool> fitsSlot,
        Func<ManipulativeDefinition, ManipulativeDefinition, bool> better)
    {
        string? bestId = wornId;
        ManipulativeDefinition? best = wornId is null ? null : lookup(wornId);
        if (best is not null && !fitsSlot(best))
        {
            best = null;
            bestId = null;
        }

        for (int i = 0; i < inventory.Count; i++)
        {
            ManipulativeDefinition? def = lookup(inventory[i]);
            if (def is null || !fitsSlot(def))
                continue;
            if (best is not null && !better(def, best))
                continue;

            best = def;
            bestId = def.Id;
        }

        return bestId;
    }
}
