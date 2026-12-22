using Tav;
using Xunit;

namespace Tav.Tests;

public class EncounterDifficultyTests
{
    [Fact]
    public void Of_rises_from_the_road_to_the_throne()
    {
        var rooms = new RoomStore().LoadAll().ToDictionary(r => r.Id);

        Assert.Equal(0, EncounterDifficulty.Of(rooms["inn"]));
        Assert.Equal(0, EncounterDifficulty.Of(rooms["shop"]));
        Assert.Equal(2, EncounterDifficulty.Of(rooms["castle_entrance"]));
        Assert.Equal(2, EncounterDifficulty.Of(rooms["gatehouse"]));
        Assert.False(rooms.ContainsKey("cobble_approach"));
        Assert.Equal(2, EncounterDifficulty.Of(rooms["courtyard"]));
        Assert.Equal(3, EncounterDifficulty.Of(rooms["great_hall"]));
        Assert.Equal(3, EncounterDifficulty.Of(rooms["armory_lane"]));
        Assert.Equal(3, EncounterDifficulty.Of(rooms["servants_passage"]));
        Assert.Equal(4, EncounterDifficulty.Of(rooms["kitchen"]));
        Assert.Equal(3, EncounterDifficulty.Of(rooms["cellar"]));
        Assert.Equal(2, EncounterDifficulty.Of(rooms["wine_vault"]));
        Assert.Equal(2, EncounterDifficulty.Of(rooms["cooperage"]));
        Assert.Equal(3, EncounterDifficulty.Of(rooms["salt_stores"]));
        Assert.Equal(3, EncounterDifficulty.Of(rooms["cistern"]));
        Assert.Equal(4, EncounterDifficulty.Of(rooms["smoke_locker"]));
        Assert.Equal(4, EncounterDifficulty.Of(rooms["ossuary"]));
        Assert.Equal(4, EncounterDifficulty.Of(rooms["black_sluice"]));
        Assert.Equal(4, EncounterDifficulty.Of(rooms["collapsed_cell"]));
        Assert.Equal(5, EncounterDifficulty.Of(rooms["throne_room"]));
        Assert.False(rooms.ContainsKey("royal_chapel"));
        Assert.False(rooms["throne_room"].Exits!.ContainsKey("w"));
        Assert.Contains("ashen_baron", rooms["throne_room"].EncounterMonsterIds!);
        Assert.Equal("Baron's Hall", rooms["throne_room"].Name);

        Assert.Contains("skeleton", rooms["cellar"].EncounterMonsterIds!);
        Assert.Contains("skeleton", rooms["ossuary"].EncounterMonsterIds!);
        Assert.Contains("skeleton", rooms["smoke_locker"].EncounterMonsterIds!);
        Assert.Contains("skeleton", rooms["black_sluice"].EncounterMonsterIds!);
        Assert.DoesNotContain("skeleton", rooms["castle_entrance"].EncounterMonsterIds!);
        Assert.Contains("bone_gnawer", rooms["cistern"].EncounterMonsterIds!);
        Assert.Contains("leech", rooms["cistern"].EncounterMonsterIds!);
        Assert.Contains("leech", rooms["black_sluice"].EncounterMonsterIds!);
        Assert.DoesNotContain("leech", rooms["castle_entrance"].EncounterMonsterIds!);
    }
}
