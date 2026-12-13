using System.Text;
using Tav.Models;

namespace Tav;

/// <summary>
/// Neighborhood map in the main view's bottom-right column.
/// Rooms are single marks. A <c>─</c> or <c>│</c> sits between two rooms only when an exit joins them.
/// That extra cell means the column fits three rooms north to south, centered on the player, rather than the whole castle.
/// Coordinates are fixed from the initial room, so the shape does not slide as you walk; the window does.
/// </summary>
public static class MiniMap
{
    /// <summary>Room rows in the window. With a pipe row between each, this is five text rows.</summary>
    private const int VisibleRoomRows = 3;

    private const char RoomMark = 'o';
    private const char EastWestExit = '─';
    private const char NorthSouthExit = '│';

    public static int RowCount(IReadOnlyList<Room> rooms)
    {
        Plot? plot = Place(rooms);
        if (plot is null)
            return 0;

        int roomRows = plot.MaxY - plot.MinY + 1;
        int shown = Math.Min(VisibleRoomRows, roomRows);
        return shown * 2 - 1;
    }

    public static string[] Build(ITerminal t, IReadOnlyList<Room> rooms, Room current, int outerWidth)
    {
        Plot? plot = Place(rooms);
        if (plot is null || outerWidth <= 0)
            return [];

        (int curX, int curY) = Find(plot, current);
        int roomRows = plot.MaxY - plot.MinY + 1;
        int roomCols = plot.MaxX - plot.MinX + 1;
        int visRows = Math.Min(VisibleRoomRows, roomRows);
        int visCols = Math.Min(Math.Max(1, (outerWidth + 1) / 2), roomCols);
        int row0 = Clamp(curY - plot.MinY - visRows / 2, 0, roomRows - visRows);
        int col0 = Clamp(curX - plot.MinX - visCols / 2, 0, roomCols - visCols);

        int lineCount = visRows * 2 - 1;
        var lines = new string[lineCount];
        for (int line = 0; line < lineCount; line++)
        {
            bool connectorRow = line % 2 == 1;
            int roomIndex = line / 2;
            var row = new StringBuilder();
            for (int c = 0; c < visCols; c++)
            {
                int x = plot.MinX + col0 + c;
                int y = plot.MinY + row0 + roomIndex;
                if (connectorRow)
                    AppendVertical(row, t, plot, x, y);
                else
                    AppendRoom(row, t, plot, x, y, current);

                if (c + 1 >= visCols)
                    continue;

                if (connectorRow)
                    row.Append(' ');
                else
                    AppendHorizontal(row, t, plot, x, y);
            }

            lines[line] = AdventureLayout.CenterVisual(t, row.ToString(), outerWidth);
        }

        return lines;
    }

    private static void AppendRoom(StringBuilder row, ITerminal t, Plot plot, int x, int y, Room current)
    {
        if (!plot.Cells.TryGetValue((x, y), out Room? room))
        {
            row.Append(' ');
            return;
        }

        string mark = RoomMark.ToString();
        bool here = room.Id.Equals(current.Id, StringComparison.OrdinalIgnoreCase);
        row.Append(t.RoomThreat(mark, EncounterDifficulty.Of(room), here));
    }

    private static void AppendHorizontal(StringBuilder row, ITerminal t, Plot plot, int x, int y)
    {
        if (!Linked(plot, x, y, x + 1, y, 'e', 'w'))
        {
            row.Append(' ');
            return;
        }

        row.Append(t.Muted(EastWestExit.ToString()));
    }

    private static void AppendVertical(StringBuilder row, ITerminal t, Plot plot, int x, int y)
    {
        if (!Linked(plot, x, y, x, y + 1, 's', 'n'))
        {
            row.Append(' ');
            return;
        }

        row.Append(t.Muted(NorthSouthExit.ToString()));
    }

    /// <summary>True when the room at <paramref name="x0"/>,<paramref name="y0"/> exits <paramref name="forward"/> into its neighbor, or the neighbor exits <paramref name="back"/>.</summary>
    private static bool Linked(Plot plot, int x0, int y0, int x1, int y1, char forward, char back)
    {
        plot.Cells.TryGetValue((x0, y0), out Room? from);
        plot.Cells.TryGetValue((x1, y1), out Room? to);
        if (from is null || to is null)
            return false;

        return Leads(from, forward, to) || Leads(to, back, from);
    }

    private static bool Leads(Room room, char dir, Room dest)
    {
        if (room.Exits is null || !room.Exits.TryGetValue(dir.ToString(), out string? id))
            return false;

        return id.Equals(dest.Id, StringComparison.OrdinalIgnoreCase);
    }

    private static (int x, int y) Find(Plot plot, Room current)
    {
        foreach (KeyValuePair<(int x, int y), Room> pair in plot.Cells)
        {
            if (pair.Value.Id.Equals(current.Id, StringComparison.OrdinalIgnoreCase))
                return pair.Key;
        }

        return (plot.MinX, plot.MinY);
    }

    private static int Clamp(int value, int min, int max)
    {
        if (value < min)
            return min;
        if (value > max)
            return max;
        return value;
    }

    private static Plot? Place(IReadOnlyList<Room> rooms)
    {
        if (rooms.Count == 0)
            return null;

        Room origin = rooms[0];
        for (int i = 0; i < rooms.Count; i++)
        {
            if (!rooms[i].IsInitialRoom)
                continue;
            origin = rooms[i];
            break;
        }

        var byId = new Dictionary<string, Room>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rooms.Count; i++)
            byId[rooms[i].Id] = rooms[i];

        var cells = new Dictionary<(int x, int y), Room>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(Room room, int x, int y)>();
        queue.Enqueue((origin, 0, 0));
        seen.Add(origin.Id);

        while (queue.Count > 0)
        {
            (Room room, int x, int y) = queue.Dequeue();
            cells.TryAdd((x, y), room);
            if (room.Exits is null)
                continue;

            foreach (KeyValuePair<string, string> exit in room.Exits)
            {
                if (string.IsNullOrWhiteSpace(exit.Key) || string.IsNullOrWhiteSpace(exit.Value))
                    continue;

                char dir = char.ToLowerInvariant(exit.Key.Trim()[0]);
                int dx = dir switch
                {
                    'e' => 1,
                    'w' => -1,
                    _ => 0,
                };
                int dy = dir switch
                {
                    'n' => -1,
                    's' => 1,
                    _ => 0,
                };
                if (dx == 0 && dy == 0)
                    continue;
                if (!byId.TryGetValue(exit.Value, out Room? dest))
                    continue;
                if (seen.Add(dest.Id))
                    queue.Enqueue((dest, x + dx, y + dy));
            }
        }

        if (cells.Count == 0)
            return null;

        int minX = int.MaxValue;
        int maxX = int.MinValue;
        int minY = int.MaxValue;
        int maxY = int.MinValue;
        foreach ((int x, int y) in cells.Keys)
        {
            if (x < minX)
                minX = x;
            if (x > maxX)
                maxX = x;
            if (y < minY)
                minY = y;
            if (y > maxY)
                maxY = y;
        }

        return new Plot
        {
            Cells = cells,
            MinX = minX,
            MaxX = maxX,
            MinY = minY,
            MaxY = maxY,
        };
    }

    private sealed class Plot
    {
        public required Dictionary<(int x, int y), Room> Cells { get; init; }
        public int MinX { get; init; }
        public int MaxX { get; init; }
        public int MinY { get; init; }
        public int MaxY { get; init; }
    }
}
