using Tav.Models;
using Tav.Store;
using Xunit;

namespace Tav.Tests;

public class AutoEquipTests
{
    [Fact]
    public void Chooses_the_stronger_piece_in_each_slot()
    {
        var knife = Piece("knife", "Knife", weapon: true, attack: 1);
        var axe = Piece("axe", "Axe", weapon: true, attack: 3);
        var crown = Piece("crown", "Crown", helmet: true, armor: 1, attack: 1);
        var helmet = Piece("helmet", "Helmet", helmet: true, armor: 2);
        var mail = Piece("chain_mail", "Chain mail", body: true, armor: 3);
        var apple = Piece("apple", "Apple");
        var lookup = Lookup(knife, axe, crown, helmet, mail, apple);

        AutoEquipLoadout chosen = AutoEquip.Choose(
            ["apple", "knife", "crown", "axe", "helmet", "chain_mail"],
            new AutoEquipLoadout { WeaponId = "knife", HelmetId = "crown" },
            lookup);

        Assert.Equal("axe", chosen.WeaponId);
        Assert.Equal("helmet", chosen.HelmetId);
        Assert.Equal("chain_mail", chosen.BodyArmorId);
    }

    [Fact]
    public void Keeps_worn_gear_when_nothing_carried_is_better()
    {
        var axe = Piece("axe", "Axe", weapon: true, attack: 3);
        var knife = Piece("knife", "Knife", weapon: true, attack: 1);
        var helmet = Piece("helmet", "Helmet", helmet: true, armor: 2);
        var crown = Piece("crown", "Crown", helmet: true, armor: 1, attack: 1);
        var lookup = Lookup(axe, knife, helmet, crown);

        AutoEquipLoadout worn = new()
        {
            WeaponId = "axe",
            HelmetId = "helmet",
            BodyArmorId = "chain_mail",
        };
        AutoEquipLoadout chosen = AutoEquip.Choose(
            ["knife", "crown", "axe", "helmet"],
            worn,
            lookup);

        Assert.Equal("axe", chosen.WeaponId);
        Assert.Equal("helmet", chosen.HelmetId);
        Assert.Equal("chain_mail", chosen.BodyArmorId);
    }

    [Fact]
    public void A_new_game_starts_wearing_the_best_carried_gear()
    {
        var initial = EmbeddedJsonResource.DeserializeObject<InitialStatePayload>(
            "initial_state.json",
            "res/initial_state.json");
        Room start = new RoomStore().LoadAll().Single(r => r.IsInitialRoom);
        var state = new GameState(start, initial.Inventory);
        AutoEquip.Wear(state, new ManipulativeStore().Get);

        Assert.Equal("axe", state.EquippedWeaponId);
        Assert.Equal("helmet", state.EquippedHelmetId);
        Assert.Equal("chain_mail", state.EquippedBodyArmorId);
    }

    [Fact]
    public void Helmet_attack_breaks_an_armor_tie()
    {
        var plain = Piece("plain", "Plain", helmet: true, armor: 2);
        var spiked = Piece("spiked", "Spiked", helmet: true, armor: 2, attack: 1);
        var lookup = Lookup(plain, spiked);

        AutoEquipLoadout chosen = AutoEquip.Choose(
            ["plain", "spiked"],
            new AutoEquipLoadout { HelmetId = "plain" },
            lookup);

        Assert.Equal("spiked", chosen.HelmetId);
    }

    private static ManipulativeDefinition Piece(
        string id,
        string name,
        bool weapon = false,
        bool helmet = false,
        bool body = false,
        int armor = 0,
        int attack = 0)
    {
        return new ManipulativeDefinition
        {
            Id = id,
            Name = name,
            IsEquippableWeapon = weapon,
            IsEquippableHelmet = helmet,
            IsEquippableBodyArmor = body,
            Armor = armor,
            AttackBonus = attack,
        };
    }

    private static Func<string, ManipulativeDefinition?> Lookup(params ManipulativeDefinition[] defs)
    {
        var byId = defs.ToDictionary(d => d.Id, StringComparer.OrdinalIgnoreCase);
        return id => byId.TryGetValue(id, out ManipulativeDefinition? def) ? def : null;
    }
}
