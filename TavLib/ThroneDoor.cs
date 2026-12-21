using Tav.Models;

namespace Tav;

/// <summary>
/// The great hall's north doors stay barred until the warden's key from the collapsed cell is used there.
/// The baron's hall holds the Ashen Baron; defeating him wins the game.
/// </summary>
public static class ThroneDoor
{
    public const string GreatHallId = "great_hall";
    public const string ThroneRoomId = "throne_room";
    public const string AshBaronId = "ashen_baron";

    /// <summary>One-cell padlock. Anonymous Pro has no lock glyph, so the pixel host draws it.</summary>
    public const char MapMark = '\u26BF';

    private const string OpenGreatHallDescription =
        "Timbers soar overhead, hung with faded banners. Long hearths stand cold; your footsteps echo as if the place were still waiting for a feast that never came. The north doors stand open, the warden's key still seated in the lock.";

    public static string RoomDescription(GameState state)
    {
        if (state.ThroneRoomOpen && IsGreatHall(state.CurrentRoom))
            return OpenGreatHallDescription;

        return state.CurrentRoom.Description;
    }

    public static bool IsGreatHall(Room room) =>
        IdsMatch(room.Id, GreatHallId);

    public static bool IsSealed(GameState state, Room destination) =>
        !state.ThroneRoomOpen && IdsMatch(destination.Id, ThroneRoomId);

    /// <summary>The great hall's north door and the throne room's south door are the same barred gate.</summary>
    public static bool Blocks(Room room, char direction, bool throneRoomOpen)
    {
        if (throneRoomOpen)
            return false;

        char d = char.ToLowerInvariant(direction);
        if (d == 'n' && IsGreatHall(room))
            return true;

        return d == 's' && IdsMatch(room.Id, ThroneRoomId);
    }

    public static bool HoldsKey(GameState state) =>
        IndexOfKey(state) >= 0;

    public static bool IsThroneRoom(Room room) =>
        IdsMatch(room.Id, ThroneRoomId);

    public static bool IsAshBaron(Monster monster) =>
        IdsMatch(monster.Id, AshBaronId);

    public static ThroneDoorAttempt TryOpen(GameState state)
    {
        if (!IsGreatHall(state.CurrentRoom))
            return ThroneDoorAttempt.WrongPlace;

        if (state.ThroneRoomOpen)
            return ThroneDoorAttempt.AlreadyOpen;

        int index = IndexOfKey(state);
        if (index < 0)
            return ThroneDoorAttempt.MissingKey;

        state.Inventory.RemoveAt(index);
        state.ThroneRoomOpen = true;
        return ThroneDoorAttempt.Opened;
    }

    private static int IndexOfKey(GameState state)
    {
        for (int i = 0; i < state.Inventory.Count; i++)
        {
            if (IdsMatch(state.Inventory[i], KnownManipulativeIds.WardensKey))
                return i;
        }

        return -1;
    }

    private static bool IdsMatch(string? left, string right) =>
        left is not null && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

public enum ThroneDoorAttempt
{
    Opened,
    AlreadyOpen,
    MissingKey,
    WrongPlace,
}
