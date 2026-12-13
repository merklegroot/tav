using Tav;
using Tav.Models;
using Xunit;

namespace Tav.Tests;

public class ThroneDoorTests
{
    [Fact]
    public void TryOpen_in_the_wrong_room_keeps_the_key_and_the_door()
    {
        GameState state = NewState("collapsed_cell");
        state.Inventory.Add(KnownManipulativeIds.WardensKey);

        Assert.Equal(ThroneDoorAttempt.WrongPlace, ThroneDoor.TryOpen(state));
        Assert.False(state.ThroneRoomOpen);
        Assert.Contains(KnownManipulativeIds.WardensKey, state.Inventory);
    }

    [Fact]
    public void TryOpen_in_the_great_hall_uses_up_the_key()
    {
        GameState state = NewState(ThroneDoor.GreatHallId);
        state.Inventory.Add(KnownManipulativeIds.WardensKey);
        Room throne = Room(ThroneDoor.ThroneRoomId);

        Assert.True(ThroneDoor.IsSealed(state, throne));
        Assert.Equal(ThroneDoorAttempt.Opened, ThroneDoor.TryOpen(state));
        Assert.True(state.ThroneRoomOpen);
        Assert.DoesNotContain(KnownManipulativeIds.WardensKey, state.Inventory);
        Assert.False(ThroneDoor.IsSealed(state, throne));
        Assert.Equal(ThroneDoorAttempt.AlreadyOpen, ThroneDoor.TryOpen(state));
    }

    [Fact]
    public void TryOpen_without_the_key_leaves_the_hall_sealed()
    {
        GameState state = NewState(ThroneDoor.GreatHallId);

        Assert.Equal(ThroneDoorAttempt.MissingKey, ThroneDoor.TryOpen(state));
        Assert.True(ThroneDoor.IsSealed(state, Room(ThroneDoor.ThroneRoomId)));
    }

    [Fact]
    public void Crown_seats_only_in_the_throne_room()
    {
        GameState state = NewState(ThroneDoor.GreatHallId);
        state.EquippedHelmetId = KnownManipulativeIds.Crown;
        Assert.False(ThroneDoor.CrownSeats(state));

        state.CurrentRoom = Room(ThroneDoor.ThroneRoomId);
        Assert.True(ThroneDoor.CrownSeats(state));
    }

    private static GameState NewState(string roomId) =>
        new(Room(roomId), []);

    private static Room Room(string id) =>
        new()
        {
            Id = id,
            Name = id,
            Description = "Test room.",
        };
}
