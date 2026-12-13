using Tav.Models;

namespace Tav;

/// <summary>Room threat is the hardest monster that can spawn there. No encounters means safe (0).</summary>
public static class EncounterDifficulty
{
    private static readonly Lazy<Dictionary<string, int>> Ratings = new(Load);

    public static int Of(Room room)
    {
        if (room.EncounterMonsterIds is not { Count: > 0 })
            return 0;

        int max = 0;
        Dictionary<string, int> ratings = Ratings.Value;
        foreach (string id in room.EncounterMonsterIds)
        {
            if (ratings.TryGetValue(id, out int rating))
                max = Math.Max(max, rating);
        }

        return max;
    }

    private static Dictionary<string, int> Load()
    {
        List<Monster> monsters = EmbeddedJsonResource.DeserializeList<Monster>(
            "monsters.json",
            "res/monsters.json");
        var ratings = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (Monster monster in monsters)
            ratings[monster.Id] = monster.DifficultyRating;
        return ratings;
    }
}
