using Tav;
using Tav.Store;
using Xunit;

namespace Tav.Tests;

public class GameSaveTests
{
    [Fact]
    public void A_save_round_trip_restores_the_run()
    {
        string path = Path.Combine(Path.GetTempPath(), "tav-save-test-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var rooms = new RoomStore();
            var items = new ManipulativeStore();
            GameState fresh = GameSave.CreateFresh(rooms, items);
            fresh.CurrentRoom = rooms.LoadAll().Single(room => room.Id == "cellar");
            fresh.HitPoints = 7;
            fresh.Gold = 12;
            fresh.Experience = 80;
            fresh.ThroneRoomOpen = true;
            fresh.Inventory.Add("torch");

            var save = new GameSave(rooms, items, path);
            save.Write(fresh);

            GameState loaded = GameSave.CreateFresh(rooms, items);
            Assert.True(save.TryRead(loaded));
            Assert.Equal("cellar", loaded.CurrentRoom.Id);
            Assert.Equal(7, loaded.HitPoints);
            Assert.Equal(12, loaded.Gold);
            Assert.Equal(80, loaded.Experience);
            Assert.True(loaded.ThroneRoomOpen);
            Assert.Contains("torch", loaded.Inventory);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
