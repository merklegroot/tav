using System.Text;
using Tav.Models;

namespace Tav;

/// <summary>
/// Neighborhood map in the main view's bottom-right column.
/// Rooms are single marks. A <c>─</c> or <c>│</c> sits between two rooms only when an exit joins them.
/// That extra cell means the column fits three rooms north to south, centered on the player, rather than the whole keep.
/// Coordinates are fixed from the initial room. The settled window recenters on you; while you walk, the marker sits on the hall and the window scrolls with that position.
/// </summary>
public static class MiniMap
{
    /// <summary>Room rows in the window. Pipes between them, plus a one-cell frame, are the text rows.</summary>
    private const int VisibleRoomRows = 3;

    /// <summary>Cells of east–west corridor between two neighboring rooms.</summary>
    private const int HallX = 1;

    /// <summary>Cells of north–south corridor between two neighboring rooms.</summary>
    private const int HallY = 1;

    private const int StrideX = HallX + 1;
    private const int StrideY = HallY + 1;

    private const char RoomMark = 'o';
    private const char HereMark = '☺';
    private const char EastWestExit = '─';
    private const char NorthSouthExit = '│';

    public static int RowCount(IReadOnlyList<Room> rooms)
    {
        Plot? plot = Place(rooms);
        if (plot is null)
            return 0;

        int roomRows = plot.MaxY - plot.MinY + 1;
        int shown = Math.Min(VisibleRoomRows, roomRows);
        if (shown <= 0)
            return 0;

        return shown * StrideY - HallY + 2;
    }

    public static string[] Build(ITerminal t, IReadOnlyList<Room> rooms, Room current, int outerWidth)
    {
        Plot? plot = Place(rooms, current.Level);
        if (plot is null || outerWidth <= 0)
            return [];

        int innerWidth = InnerWidth(outerWidth);
        (int originTx, int originTy, int viewW, int viewH) = Window(plot, current, innerWidth);
        (originTx, viewW) = IncludeEdgeStairs(plot, originTx, originTy, viewW, viewH);
        return Frame(
            t,
            Render(t, plot, originTx, originTy, viewW, viewH, innerWidth, current, linkTx: -1, linkTy: -1, linkRoom: null),
            outerWidth);
    }

    /// <summary>
    /// Mini-map while walking from <paramref name="from"/> to <paramref name="to"/>.
    /// Progress 0 matches <see cref="Build"/> for the room you leave, and 1 matches the room you enter.
    /// Until then the smiley sits on the hall between them, and the window tracks that spot.
    /// <see cref="MiniMapTravel.OffsetRows"/> is the sub-cell shift of <see cref="MiniMapTravel.Lines"/>.
    /// <see cref="MiniMapTravel.OverflowInner"/> is the next map row, drawn under the frame so the shift can reveal it.
    /// </summary>
    public static MiniMapTravel BuildTravel(
        ITerminal t,
        IReadOnlyList<Room> rooms,
        Room from,
        Room to,
        double progress,
        int outerWidth)
    {
        Plot? plot = Place(rooms, from.Level);
        if (plot is null || outerWidth <= 0)
            return new MiniMapTravel { Lines = [] };

        if (progress <= 0)
            return new MiniMapTravel { Lines = Build(t, rooms, from, outerWidth) };
        if (progress >= 1)
            return new MiniMapTravel { Lines = Build(t, rooms, to, outerWidth) };
        if (from.Level != to.Level)
        {
            return new MiniMapTravel
            {
                Lines = Build(t, rooms, from, outerWidth),
                FadeLines = Build(t, rooms, to, outerWidth),
                Fade = Math.Clamp(progress, 0, 1),
                FadeShrinks = to.Level > from.Level,
            };
        }

        (int fromX, int fromY) = Find(plot, from);
        (int toX, int toY) = Find(plot, to);
        int innerWidth = InnerWidth(outerWidth);
        (int fromTx, int fromTy, int viewW, int viewH) = Window(plot, from, innerWidth);
        (int toTx, int toTy, _, _) = Window(plot, to, innerWidth);
        (int originTx, double fracX) = Track(fromTx, toTx, progress);
        (int originTy, double fracY) = Track(fromTy, toTy, progress);
        int linkTx = HallText(fromX, toX, plot.MinX, progress, StrideX, HallX);
        int linkTy = HallText(fromY, toY, plot.MinY, progress, StrideY, HallY);
        (originTx, fracX) = KeepLinkInView(originTx, fracX, linkTx, viewW);
        (originTy, fracY) = KeepLinkInView(originTy, fracY, linkTy, viewH);
        (originTx, viewW) = IncludeEdgeStairs(plot, originTx, originTy, viewW, viewH);
        string[] inner = Render(
            t, plot, originTx, originTy, viewW, viewH, innerWidth, emphasizeRoom: null, linkTx, linkTy, linkRoom: from);
        string overflow = "";
        if (fracY > 0)
            overflow = RenderRow(t, plot, originTx, originTy + viewH, viewW, innerWidth, linkTx, linkTy, from);

        return new MiniMapTravel
        {
            Lines = Frame(t, inner, outerWidth),
            OffsetRows = fracY,
            OffsetColumns = fracX,
            OverflowInner = overflow,
        };
    }

    private static int InnerWidth(int outerWidth) => Math.Max(1, outerWidth - 2);

    private static string[] Frame(ITerminal t, string[] inner, int outerWidth)
    {
        int innerWidth = InnerWidth(outerWidth);
        string rule = new string('─', innerWidth);
        var framed = new string[inner.Length + 2];
        framed[0] = t.PortraitFrame("┌" + rule + "┐");
        for (int i = 0; i < inner.Length; i++)
            framed[i + 1] = t.PortraitFrame("│") + inner[i] + t.PortraitFrame("│");
        framed[^1] = t.PortraitFrame("└" + rule + "┘");
        return framed;
    }

    /// <summary>If the walker has fallen outside the window, pin the window so that cell stays on screen.</summary>
    private static (int origin, double fraction) KeepLinkInView(int origin, double fraction, int link, int view)
    {
        if (view <= 0 || link < 0)
            return (origin, fraction);
        if (link < origin)
            return (link, 0);
        if (link >= origin + view)
            return (link - view + 1, 0);
        return (origin, fraction);
    }

    /// <summary>Camera top for this step. The fraction is how far the next row has slid into view.</summary>
    private static (int origin, double fraction) Track(int from, int to, double progress)
    {
        double cam = from + (to - from) * progress;
        int origin = (int)Math.Floor(cam + 1e-9);
        double fraction = cam - origin;
        if (fraction < 0.001)
            return (origin, 0);
        if (fraction > 0.999)
            return (origin + 1, 0);
        return (origin, fraction);
    }

    private static string RenderRow(
        ITerminal t,
        Plot plot,
        int originTx,
        int ty,
        int viewW,
        int innerWidth,
        int linkTx,
        int linkTy,
        Room linkRoom)
    {
        var row = new StringBuilder();
        for (int i = 0; i < viewW; i++)
            row.Append(Cell(t, plot, originTx + i, ty, emphasizeRoom: null, linkTx, linkTy, linkRoom));

        return AdventureLayout.CenterVisual(t, row.ToString(), innerWidth);
    }

    private static (int originTx, int originTy, int viewW, int viewH) Window(Plot plot, Room room, int outerWidth)
    {
        (int curX, int curY) = Find(plot, room);
        int roomRows = plot.MaxY - plot.MinY + 1;
        int roomCols = plot.MaxX - plot.MinX + 1;
        int visRows = Math.Min(VisibleRoomRows, roomRows);
        int visCols = Math.Min(Math.Max(1, (outerWidth + HallX) / StrideX), roomCols);
        int row0 = Clamp(curY - plot.MinY - visRows / 2, 0, roomRows - visRows);
        int col0 = Clamp(curX - plot.MinX - visCols / 2, 0, roomCols - visCols);
        return (col0 * StrideX, row0 * StrideY, visCols * StrideX - HallX, visRows * StrideY - HallY);
    }

    private static string[] Render(
        ITerminal t,
        Plot plot,
        int originTx,
        int originTy,
        int viewW,
        int viewH,
        int outerWidth,
        Room? emphasizeRoom,
        int linkTx,
        int linkTy,
        Room? linkRoom)
    {
        var lines = new string[Math.Max(0, viewH)];
        for (int line = 0; line < lines.Length; line++)
        {
            var row = new StringBuilder();
            int ty = originTy + line;
            for (int i = 0; i < viewW; i++)
                row.Append(Cell(t, plot, originTx + i, ty, emphasizeRoom, linkTx, linkTy, linkRoom));

            lines[line] = AdventureLayout.CenterVisual(t, row.ToString(), outerWidth);
        }

        return lines;
    }

    private static string Cell(
        ITerminal t,
        Plot plot,
        int tx,
        int ty,
        Room? emphasizeRoom,
        int linkTx,
        int linkTy,
        Room? linkRoom)
    {
        int textCols = (plot.MaxX - plot.MinX) * StrideX + 1;
        int textRows = (plot.MaxY - plot.MinY) * StrideY + 1;
        bool onLink = linkRoom is not null && tx == linkTx && ty == linkTy;
        if (ty < 0 || ty >= textRows || tx < -1 || tx > textCols)
            return " ";
        if (tx < 0 || tx == textCols)
            return EdgeStair(t, plot, tx, ty, onLink, linkRoom);

        bool roomCol = Mod(tx, StrideX) == 0;
        bool roomRow = Mod(ty, StrideY) == 0;
        if (!roomCol && !roomRow)
            return " ";

        int x = plot.MinX + FloorDiv(tx, StrideX);
        int y = plot.MinY + FloorDiv(ty, StrideY);
        if (roomCol && roomRow)
            return RoomCell(t, plot, x, y, emphasizeRoom);

        if (roomRow)
        {
            if (Linked(plot, x, y, x + 1, y, 'e', 'w'))
                return LinkCell(t, plot, x, y, x + 1, y, EastWestExit, 'e', 'w', onLink, linkRoom, Mod(tx, StrideX), HallX);

            if (Mod(tx, StrideX) == 1)
                return StairCell(t, plot, x, y, x + 1, onLink, linkRoom);

            return " ";
        }

        return LinkCell(t, plot, x, y, x, y + 1, NorthSouthExit, 's', 'n', onLink, linkRoom, Mod(ty, StrideY), HallY);
    }

    /// <summary>The hall cell just past the rooms on this floor, when that side is a stair.</summary>
    private static string EdgeStair(
        ITerminal t,
        Plot plot,
        int tx,
        int ty,
        bool onLink,
        Room? linkRoom)
    {
        if (Mod(ty, StrideY) != 0)
            return " ";

        int y = plot.MinY + FloorDiv(ty, StrideY);
        if (tx < 0)
        {
            if (!plot.Cells.TryGetValue((plot.MinX, y), out Room? room))
                return " ";
            if (AdventureLayout.ExitStairDelta(room, 'w', plot.Rooms) == 0)
                return " ";
            return StairMark(t, room, onLink, linkRoom);
        }

        if (!plot.Cells.TryGetValue((plot.MaxX, y), out Room? eastMost))
            return " ";
        if (AdventureLayout.ExitStairDelta(eastMost, 'e', plot.Rooms) == 0)
            return " ";
        return StairMark(t, eastMost, onLink, linkRoom);
    }

    /// <summary>A stair in the gap between two columns, when the rooms are on different floors and no hall is drawn.</summary>
    private static string StairCell(
        ITerminal t,
        Plot plot,
        int x,
        int y,
        int eastX,
        bool onLink,
        Room? linkRoom)
    {
        if (plot.Cells.TryGetValue((x, y), out Room? west)
            && AdventureLayout.ExitStairDelta(west, 'e', plot.Rooms) != 0)
            return StairMark(t, west, onLink, linkRoom);

        if (plot.Cells.TryGetValue((eastX, y), out Room? east)
            && AdventureLayout.ExitStairDelta(east, 'w', plot.Rooms) != 0)
            return StairMark(t, east, onLink, linkRoom);

        return " ";
    }

    private static string StairMark(ITerminal t, Room room, bool onLink, Room? linkRoom)
    {
        if (onLink && linkRoom is not null)
            return t.RoomHere(HereMark.ToString());

        string glyph = t.UseAnsi ? AdventureLayout.StairMiniMark + ">" : ">";
        return t.RoomThreat(glyph, EncounterDifficulty.Of(room), emphasize: false);
    }

    /// <summary>Pulls a stair that hangs off the window into the frame. Same-floor halls are already inside the room bounds.</summary>
    private static (int originTx, int viewW) IncludeEdgeStairs(
        Plot plot,
        int originTx,
        int originTy,
        int viewW,
        int viewH)
    {
        bool growLeft = false;
        bool growRight = false;
        int lastTx = originTx + viewW - 1;
        for (int ty = originTy; ty < originTy + viewH; ty++)
        {
            if (ty < 0 || Mod(ty, StrideY) != 0)
                continue;

            int y = plot.MinY + FloorDiv(ty, StrideY);
            if (Mod(originTx, StrideX) == 0)
            {
                int x = plot.MinX + FloorDiv(originTx, StrideX);
                if (plot.Cells.TryGetValue((x, y), out Room? west)
                    && AdventureLayout.ExitStairDelta(west, 'w', plot.Rooms) != 0)
                    growLeft = true;
            }

            if (Mod(lastTx, StrideX) == 0)
            {
                int x = plot.MinX + FloorDiv(lastTx, StrideX);
                if (plot.Cells.TryGetValue((x, y), out Room? east)
                    && AdventureLayout.ExitStairDelta(east, 'e', plot.Rooms) != 0)
                    growRight = true;
            }
        }

        if (growLeft)
        {
            originTx -= 1;
            viewW += 1;
        }

        if (growRight)
            viewW += 1;

        return (originTx, viewW);
    }

    /// <summary>Text cell of the room, or of the hall cell the walker is on while <paramref name="progress"/> is between the rooms.</summary>
    private static int HallText(int from, int to, int min, double progress, int stride, int hallLength)
    {
        int fromText = (from - min) * stride;
        if (from == to)
            return fromText;

        int step = (int)Math.Ceiling(progress * hallLength - 1e-9);
        step = Math.Clamp(step, 1, hallLength);
        int sign = to > from ? 1 : -1;
        return fromText + sign * step;
    }

    private static int FloorDiv(int value, int divisor)
    {
        int quotient = value / divisor;
        if (value < 0 && value % divisor != 0)
            quotient--;
        return quotient;
    }

    private static int Mod(int value, int divisor)
    {
        int remainder = value % divisor;
        return remainder < 0 ? remainder + divisor : remainder;
    }

    private static string RoomCell(ITerminal t, Plot plot, int x, int y, Room? emphasizeRoom)
    {
        if (!plot.Cells.TryGetValue((x, y), out Room? room))
            return " ";

        bool here = emphasizeRoom is not null
            && room.Id.Equals(emphasizeRoom.Id, StringComparison.OrdinalIgnoreCase);
        int tier = EncounterDifficulty.Of(room);
        if (here)
            return t.RoomHere(HereMark.ToString());

        return t.RoomThreat(RoomMark.ToString(), tier, emphasize: false);
    }

    private static string LinkCell(
        ITerminal t,
        Plot plot,
        int x0,
        int y0,
        int x1,
        int y1,
        char glyph,
        char forward,
        char back,
        bool onLink,
        Room? linkRoom,
        int hallIndex,
        int hallLength)
    {
        if (!Linked(plot, x0, y0, x1, y1, forward, back))
            return " ";

        if (onLink && linkRoom is not null)
            return t.RoomHere(HereMark.ToString());

        plot.Cells.TryGetValue((x0, y0), out Room? fromRoom);
        plot.Cells.TryGetValue((x1, y1), out Room? toRoom);
        if (fromRoom is null || toRoom is null)
            return " ";

        if (hallLength <= 1 || hallIndex == (hallLength + 1) / 2)
            return AdventureLayout.SplitHallGlyph(t, glyph, EncounterDifficulty.Of(fromRoom), EncounterDifficulty.Of(toRoom));

        Room colored = hallIndex * 2 < hallLength + 1 ? fromRoom : toRoom;
        return t.RoomThreat(glyph.ToString(), EncounterDifficulty.Of(colored), emphasize: false);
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
        int level = 0;
        for (int i = 0; i < rooms.Count; i++)
        {
            if (!rooms[i].IsInitialRoom)
                continue;
            level = rooms[i].Level;
            break;
        }

        return Place(rooms, level);
    }

    private static Plot? Place(IReadOnlyList<Room> rooms, int level)
    {
        if (rooms.Count == 0)
            return null;

        Room? origin = null;
        for (int i = 0; i < rooms.Count; i++)
        {
            if (rooms[i].Level != level)
                continue;
            if (origin is null || rooms[i].IsInitialRoom)
                origin = rooms[i];
            if (rooms[i].IsInitialRoom)
                break;
        }

        if (origin is null)
            return null;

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
                if (dest.Level != room.Level)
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
            Rooms = rooms,
            MinX = minX,
            MaxX = maxX,
            MinY = minY,
            MaxY = maxY,
        };
    }

    private sealed class Plot
    {
        public required Dictionary<(int x, int y), Room> Cells { get; init; }
        public required IReadOnlyList<Room> Rooms { get; init; }
        public int MinX { get; init; }
        public int MaxX { get; init; }
        public int MinY { get; init; }
        public int MaxY { get; init; }
    }
}

/// <summary>One mini-map frame while the player is between rooms. <see cref="Lines"/> is the cell-aligned window; the offsets slide it the rest of the way. On a stair, <see cref="Fade"/> dissolves one floor into the next.</summary>
public class MiniMapTravel
{
    public required string[] Lines { get; init; }
    public double OffsetRows { get; init; }
    public double OffsetColumns { get; init; }
    public string OverflowInner { get; init; } = "";

    /// <summary>0 is the leaving floor. 1 is <see cref="FadeLines"/>.</summary>
    public double Fade { get; init; }
    public string[] FadeLines { get; init; } = [];

    /// <summary>The leaving floor shrinks while it fades. Going down, it grows instead.</summary>
    public bool FadeShrinks { get; init; }
}
