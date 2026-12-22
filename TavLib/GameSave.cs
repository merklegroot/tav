using System.Text.Json;
using Tav.Models;
using Tav.Store;

namespace Tav;

public interface IGameSave
{
    bool Exists { get; }

    void Write(GameState state);

    bool TryRead(GameState state);
}

/// <summary>One save slot on disk. Continue restores it; a new game replaces it on the next write.</summary>
public class GameSave : IGameSave
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly IRoomStore _rooms;
    private readonly IManipulativeStore _manipulatives;

    public GameSave(IRoomStore rooms, IManipulativeStore manipulatives)
        : this(rooms, manipulatives, DefaultPath())
    {
    }

    public GameSave(IRoomStore rooms, IManipulativeStore manipulatives, string path)
    {
        _rooms = rooms;
        _manipulatives = manipulatives;
        _path = path;
    }

    public bool Exists => File.Exists(_path);

    public void Write(GameState state)
    {
        string? directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var data = new GameSaveData
        {
            CurrentRoomId = state.CurrentRoom.Id,
            GameWon = state.GameWon,
            VictoryPending = state.VictoryPending,
            ThroneRoomOpen = state.ThroneRoomOpen,
            EncountersEnabled = state.EncountersEnabled,
            HitPoints = state.HitPoints,
            MaxHitPoints = state.MaxHitPoints,
            Strength = state.Strength,
            Dexterity = state.Dexterity,
            Gold = state.Gold,
            Experience = state.Experience,
            Inventory = [.. state.Inventory],
            EquippedWeaponId = state.EquippedWeaponId,
            EquippedHelmetId = state.EquippedHelmetId,
            EquippedBodyArmorId = state.EquippedBodyArmorId,
            GroundItemsByRoomId = state.GroundItemsByRoomId.ToDictionary(
                pair => pair.Key,
                pair => pair.Value
                    .Select(stack => new GroundItemStack { Id = stack.Id, Quantity = stack.Quantity })
                    .ToList(),
                StringComparer.OrdinalIgnoreCase),
        };

        File.WriteAllText(_path, JsonSerializer.Serialize(data, JsonOptions));
    }

    public bool TryRead(GameState state)
    {
        if (!File.Exists(_path))
            return false;

        GameSaveData? data;
        try
        {
            data = JsonSerializer.Deserialize<GameSaveData>(File.ReadAllText(_path), JsonOptions);
        }
        catch (JsonException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }

        if (data is null || string.IsNullOrWhiteSpace(data.CurrentRoomId))
            return false;

        List<Room> rooms = _rooms.LoadAll();
        string currentRoomId = RemapRoomId(data.CurrentRoomId);
        Room? current = rooms.FirstOrDefault(room =>
            string.Equals(room.Id, currentRoomId, StringComparison.OrdinalIgnoreCase));
        if (current is null)
            return false;

        state.CurrentRoom = current;
        state.GameWon = data.GameWon;
        state.VictoryPending = data.VictoryPending;
        state.ThroneRoomOpen = data.ThroneRoomOpen;
        state.EncountersEnabled = data.EncountersEnabled;
        state.MaxHitPoints = Math.Max(1, data.MaxHitPoints);
        state.HitPoints = Math.Clamp(data.HitPoints, 1, state.MaxHitPoints);
        state.Strength = data.Strength;
        state.Dexterity = data.Dexterity;
        state.Gold = Math.Max(0, data.Gold);
        state.Experience = Math.Max(0, data.Experience);
        state.EquippedWeaponId = data.EquippedWeaponId;
        state.EquippedHelmetId = data.EquippedHelmetId;
        state.EquippedBodyArmorId = data.EquippedBodyArmorId;
        state.EntranceNotice = null;
        state.ShouldExit = false;
        state.Inventory.Clear();
        foreach (string id in data.Inventory ?? [])
            state.Inventory.Add(id);

        state.GroundItemsByRoomId.Clear();
        if (data.GroundItemsByRoomId is not null)
        {
            foreach (var pair in data.GroundItemsByRoomId)
            {
                state.GroundItemsByRoomId[RemapRoomId(pair.Key)] = pair.Value
                    .Select(stack => new GroundItemStack { Id = stack.Id, Quantity = stack.Quantity })
                    .ToList();
            }
        }

        return true;
    }

    static string RemapRoomId(string roomId)
    {
        if (string.Equals(roomId, "cobble_approach", StringComparison.OrdinalIgnoreCase))
            return "gatehouse";

        return roomId;
    }

    public static GameState CreateFresh(IRoomStore rooms, IManipulativeStore manipulatives)
    {
        List<Room> all = rooms.LoadAll();
        List<Room> initialRooms = all.Where(room => room.IsInitialRoom).ToList();
        if (initialRooms.Count != 1)
        {
            throw new InvalidOperationException(
                initialRooms.Count == 0
                    ? "Room data must set isInitialRoom: true on exactly one room."
                    : "Only one room may have isInitialRoom: true.");
        }

        InitialStatePayload initial = EmbeddedJsonResource.DeserializeObject<InitialStatePayload>(
            "initial_state.json",
            "res/initial_state.json");
        var state = new GameState(initialRooms[0], initial.Inventory ?? []);
        AutoEquip.Wear(state, manipulatives.Get);
        SeedGroundItems(state, all);
        return state;
    }

    public static void StartNew(GameState state, IRoomStore rooms, IManipulativeStore manipulatives)
    {
        GameState fresh = CreateFresh(rooms, manipulatives);
        CopyInto(state, fresh);
    }

    public static void CopyInto(GameState target, GameState source)
    {
        target.CurrentRoom = source.CurrentRoom;
        target.ShouldExit = false;
        target.GameWon = source.GameWon;
        target.VictoryPending = source.VictoryPending;
        target.ThroneRoomOpen = source.ThroneRoomOpen;
        target.EntranceNotice = null;
        target.EncountersEnabled = source.EncountersEnabled;
        target.HitPoints = source.HitPoints;
        target.MaxHitPoints = source.MaxHitPoints;
        target.Strength = source.Strength;
        target.Dexterity = source.Dexterity;
        target.Gold = source.Gold;
        target.Experience = source.Experience;
        target.EquippedWeaponId = source.EquippedWeaponId;
        target.EquippedHelmetId = source.EquippedHelmetId;
        target.EquippedBodyArmorId = source.EquippedBodyArmorId;
        target.Inventory.Clear();
        target.Inventory.AddRange(source.Inventory);
        target.GroundItemsByRoomId.Clear();
        foreach (var pair in source.GroundItemsByRoomId)
        {
            target.GroundItemsByRoomId[pair.Key] = pair.Value
                .Select(stack => new GroundItemStack { Id = stack.Id, Quantity = stack.Quantity })
                .ToList();
        }
    }

    private static void SeedGroundItems(GameState state, IReadOnlyList<Room> rooms)
    {
        foreach (Room room in rooms)
        {
            if (room.GroundItems is not { Count: > 0 })
                continue;

            state.GroundItemsByRoomId[room.Id.ToLowerInvariant()] = room.GroundItems
                .Select(stack => new GroundItemStack { Id = stack.Id, Quantity = stack.Quantity })
                .ToList();
        }
    }

    private static string DefaultPath()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string path = Path.Combine(root, "AshenKeep", "save.json");
        if (File.Exists(path))
            return path;

        string previous = Path.Combine(root, "Tav", "save.json");
        if (!File.Exists(previous))
            return path;

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(previous, path);
        return path;
    }
}

public class GameSaveData
{
    public string CurrentRoomId { get; set; } = "";
    public bool GameWon { get; set; }
    public bool VictoryPending { get; set; }
    public bool ThroneRoomOpen { get; set; }
    public bool EncountersEnabled { get; set; } = true;
    public int HitPoints { get; set; }
    public int MaxHitPoints { get; set; }
    public int Strength { get; set; }
    public int Dexterity { get; set; }
    public int Gold { get; set; }
    public int Experience { get; set; }
    public List<string>? Inventory { get; set; }
    public string? EquippedWeaponId { get; set; }
    public string? EquippedHelmetId { get; set; }
    public string? EquippedBodyArmorId { get; set; }
    public Dictionary<string, List<GroundItemStack>>? GroundItemsByRoomId { get; set; }
}
