using System.Text;
using Tav.Models;

namespace Tav;

/// <summary>Fixed column geometry and adventure/map panel composition. Draws into a <see cref="ScreenBuffer"/> at explicit coordinates.</summary>
public static class AdventureLayout
{
    public const int Gap = 2;
    public const int LeftColumnWidth = 46;
    // Room panel: 16 chars wide. The box is 4 rows so the name fills it.
    public const int MapPanelOuterWidth = 16;

    /// <summary>The drawn room is the main adventure view and uses the wide column.</summary>
    public const int MainRoomOuterWidth = LeftColumnWidth;

    /// <summary>Monster/item portrait frame: two columns wider than the room/map panel.</summary>
    public const int PortraitCardOuterWidth = MapPanelOuterWidth + 2;

    /// <summary>Interior width between thin vertical portrait borders.</summary>
    public const int PortraitCardInnerWidth = PortraitCardOuterWidth - 2;

    /// <summary>Fixed inner row count for portrait cards (tall cells + room for 7-line art); one line taller than the prior 11-row card.</summary>
    public const int PortraitCardInnerLineCount = 12;

    /// <summary>Columns between bestiary portrait cards along the bottom of the list.</summary>
    public const int BestiaryCardGap = 2;

    /// <summary>
    /// Debug bestiary cards are a picture of the fight portrait at this scale.
    /// The list keeps the smaller cell box; the host scales the full card into it.
    /// </summary>
    public const double BestiaryCardScale = 0.5;

    public static int BestiaryCardColumns { get; } =
        Math.Max(1, (int)Math.Round(PortraitCardOuterWidth * BestiaryCardScale));

    public static int BestiaryCardRows { get; } =
        Math.Max(1, (int)Math.Round((PortraitCardInnerLineCount + 2) * BestiaryCardScale));

    public const int ScreenWidth = LeftColumnWidth + Gap + PortraitCardOuterWidth;

    /// <summary>Rows the pixel host sizes its font for. Longer screens keep this size; room descriptions are cut instead.</summary>
    public const int ScreenRows = 22;

    /// <summary>Screen row where the adventure body starts.</summary>
    public const int AdventureBodyStartRow = 1;

    /// <summary>Body rows under the title line and trailing blank, inside <see cref="ScreenRows"/>.</summary>
    public const int MainViewBodyRows = ScreenRows - 3;

    /// <summary>Segment count for HP bars in the title row and monster portrait.</summary>
    public const int HealthBarWidth = 12;

    /// <summary>First column of the right panel in wide layout (room card, portrait).</summary>
    public const int RightPanelStartX = LeftColumnWidth + Gap;

    /// <summary>Adventure right column fills the rest of the title-bar width.</summary>
    public const int AdventureRightColumnWidth = ScreenWidth - RightPanelStartX;

    /// <summary>Mini-map stays 16 wide; this indent lines the menu and map up with the title bar.</summary>
    public const int AdventureRightColumnIndent = AdventureRightColumnWidth - MapPanelOuterWidth;

    /// <summary>Blank buffer rows under the room viewport. The half-row halls already open that gap.</summary>
    public const int MainViewRightPanelTopOffset = 0;

    /// <summary>
    /// Blank rows above the room diagram. The status line runs across this column, and without
    /// the gap the north wall sits on those glyphs. The mini-map uses the row this frees at the bottom.
    /// </summary>
    public const int MainViewRightColumnLeadRows = 1;

    public static bool CanUseWideLayout(IConsoleWrapper console, int minWidth)
    {
        if (console.IsOutputRedirected)
            return false;
        try
        {
            return console.WindowWidth >= minWidth + 1;
        }
        catch
        {
            return false;
        }
    }

    public static string PadRightVisual(ITerminal t, string s, int totalWidth)
    {
        int v = t.VisibleLength(s);
        if (v > totalWidth)
            return t.TruncateVisible(s, totalWidth);
        if (v == totalWidth)
            return s;
        return s + new string(' ', totalWidth - v);
    }

    public static string CenterVisual(ITerminal t, string content, int totalWidth)
    {
        int v = t.VisibleLength(content);
        if (v >= totalWidth)
            return PadRightVisual(t, content, totalWidth);

        int pad = totalWidth - v;
        int left = pad / 2;
        int right = pad - left;
        return new string(' ', left) + content + new string(' ', right);
    }

    /// <summary>Like <see cref="CenterVisual"/> but puts odd remainder padding on the left (portrait sprites).</summary>
    private static string CenterVisualBiasOddLeft(ITerminal t, string content, int totalWidth)
    {
        int v = t.VisibleLength(content);
        if (v >= totalWidth)
            return PadRightVisual(t, content, totalWidth);

        int pad = totalWidth - v;
        int right = pad / 2;
        int left = pad - right;
        return new string(' ', left) + content + new string(' ', right);
    }

    public static string Truncate(string s, int maxChars)
    {
        if (s.Length <= maxChars)
            return s;
        if (maxChars <= 1)
            return s[..1];
        return s[..(maxChars - 1)] + "…";
    }

    public static List<string> WrapText(string text, int width)
    {
        var lines = new List<string>();
        if (width <= 0)
        {
            lines.Add(text);
            return lines;
        }

        foreach (var rawLine in text.Split('\n'))
        {
            var words = rawLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var current = new StringBuilder();
            foreach (var word in words)
            {
                if (current.Length == 0)
                {
                    current.Append(word);
                    continue;
                }

                if (current.Length + 1 + word.Length <= width)
                {
                    current.Append(' ').Append(word);
                    continue;
                }

                lines.Add(current.ToString());
                current.Clear().Append(word);
            }

            if (current.Length > 0)
            {
                lines.Add(current.ToString());
                continue;
            }

            if (words.Length == 0)
                lines.Add("");
        }

        if (lines.Count == 0)
            lines.Add("");
        return lines;
    }

    /// <summary>Screen title on the left; health bar (HP inside it), gold, level, XP, and armor on the same top line.</summary>
    public static string BuildTitleBarFirstRow(
        ITerminal t,
        string screenTitle,
        GameState state,
        int screenWidth,
        int equippedArmorRating)
    {
        return ComposeTitleBar(t, t.Title(screenTitle), state, screenWidth, equippedArmorRating);
    }

    /// <summary>Room name on the left of the adventure view, in that room's threat color, with the floor beside it.</summary>
    public static string BuildAdventureTitleRow(
        ITerminal t,
        GameState state,
        int screenWidth,
        int equippedArmorRating)
    {
        string floor = FloorLine(t, state.CurrentRoom.Level);
        string right = BuildHealthBar(t, state.HitPoints, state.MaxHitPoints)
                       + " "
                       + BuildTitleBarStatsContent(t, state, equippedArmorRating);
        int floorV = t.VisibleLength(floor);
        int rightV = t.VisibleLength(right);
        int sep = 2;
        int gap = 2;
        if (state.CurrentRoom.Name.Length + sep + floorV + gap + rightV > screenWidth)
        {
            sep = 1;
            gap = 1;
        }

        int nameMax = Math.Max(1, screenWidth - sep - floorV - gap - rightV);
        string name = Truncate(state.CurrentRoom.Name, nameMax);
        string left = t.RoomThreat(name, EncounterDifficulty.Of(state.CurrentRoom), emphasize: true)
                      + new string(' ', sep)
                      + floor;
        int extra = screenWidth - t.VisibleLength(left) - rightV;
        if (extra > gap)
            gap = extra;
        return left + new string(' ', Math.Max(1, gap)) + right;
    }

    private static string ComposeTitleBar(
        ITerminal t,
        string left,
        GameState state,
        int screenWidth,
        int equippedArmorRating)
    {
        string right = BuildHealthBar(t, state.HitPoints, state.MaxHitPoints)
                       + " "
                       + BuildTitleBarStatsContent(t, state, equippedArmorRating);
        int leftV = t.VisibleLength(left);
        int rightV = t.VisibleLength(right);
        int width = Math.Max(screenWidth, leftV + 2 + rightV);
        int pad = Math.Max(2, width - leftV - rightV);
        return PadRightVisual(t, left + new string(' ', pad) + right, width);
    }

    /// <summary>Blank spacer under the title line (stats now live on the first row).</summary>
    public static string BuildTitleBarSecondRow(
        ITerminal t,
        GameState state,
        int screenWidth,
        int equippedArmorRating)
    {
        string first = BuildTitleBarFirstRow(t, "", state, screenWidth, equippedArmorRating);
        return new string(' ', t.VisibleLength(first));
    }

    private static string BuildTitleBarStatsContent(ITerminal t, GameState state, int equippedArmorRating)
    {
        string stats = t.Muted("Gold: ")
                       + t.Gold(state.Gold.ToString())
                       + PlayerLeveling.BuildXpTitleFragment(t, state);
        if (equippedArmorRating > 0)
            stats += t.Muted("  Armor ") + t.Accent(equippedArmorRating.ToString());
        return stats;
    }

    /// <summary>Cells of a health bar paint a block behind the glyph, so the HP text sits in the bar.</summary>
    public const string HealthBarMark = "\x1b[220m";

    /// <summary>
    /// The monster-card bar sits against the top edge of the frame instead of in the middle of its text row.
    /// </summary>
    public const string HealthBarPinMark = "\x1b[225m";

    public static string BuildHealthBar(ITerminal t, int currentHp, int maxHp, int barWidth = HealthBarWidth, bool pinToCardTop = false)
    {
        if (maxHp <= 0)
            return "";

        int shown = Math.Max(0, currentHp);
        string label = $"HP: {shown}/{maxHp}";
        int width = Math.Max(barWidth, label.Length);
        int filled = (int)Math.Round((double)shown / maxHp * width);
        filled = Math.Clamp(filled, 0, width);
        int labelAt = (width - label.Length) / 2;
        var cells = new char[width];
        for (int i = 0; i < width; i++)
            cells[i] = i >= labelAt && i < labelAt + label.Length ? label[i - labelAt] : '█';

        if (!t.UseAnsi)
            return new string(cells);

        double ratio = (double)shown / maxHp;
        string fillOpen = ratio <= 0.25 ? "\x1b[91m" : ratio <= 0.5 ? "\x1b[93m" : "\x1b[92m";
        string emptyOpen = "\x1b[2m\x1b[37m";
        var bar = new StringBuilder();
        bool? filling = null;
        for (int i = 0; i < width; i++)
        {
            bool fill = i < filled;
            if (filling != fill)
            {
                if (filling is not null)
                    bar.Append(t.Reset);
                if (pinToCardTop)
                    bar.Append(HealthBarPinMark);
                bar.Append(HealthBarMark);
                bar.Append(fill ? fillOpen : emptyOpen);
                filling = fill;
            }

            bar.Append(cells[i]);
        }

        bar.Append(t.Reset);
        return bar.ToString();
    }

    /// <summary>Which floor the player is standing on. Zero is the ground floor.</summary>
    public static string FloorLine(ITerminal t, int level)
    {
        string where = level == 0 ? "Ground" : level.ToString();
        return t.Muted("Floor: ") + t.Accent(where);
    }

    public static List<string> BuildLeftColumnLines(ITerminal t, GameState state, int leftColWidth)
    {
        var leftLines = new List<string> { "" };
        leftLines.AddRange(WrapText(ThroneDoor.RoomDescription(state), leftColWidth).Select(t.Muted));
        if (!string.IsNullOrEmpty(state.EntranceNotice))
        {
            leftLines.Add("");
            leftLines.AddRange(WrapText(state.EntranceNotice, leftColWidth).Select(t.Warn));
        }

        return leftLines;
    }

    public static bool IsGroundMenuLine(MenuItem item) =>
        item.Key == 'g' && item.Text.StartsWith("(G)round", StringComparison.Ordinal);

    /// <summary>Ground, rest, and trade belong to the current room. The other actions stay on every room.</summary>
    public static bool IsRoomSpecificMenuItem(MenuItem item) =>
        IsGroundMenuLine(item) || item.Key is 'r' or 't';

    public static string FormatMenuLine(ITerminal t, string text, char key, int maxWidth)
    {
        if (!t.UseAnsi)
            return Truncate(text, maxWidth);

        char ku = char.ToUpperInvariant(key);
        string needle = $"({ku})";
        int i = text.IndexOf(needle, StringComparison.Ordinal);
        if (i < 0)
            return Truncate(text, maxWidth);

        string before = t.Muted(text[..i]);
        string hotkey = t.MenuParenKey(ku);
        string after = t.Muted(text[(i + needle.Length)..]);
        return t.TruncateVisible(before + hotkey + after, maxWidth);
    }

    /// <summary>Menu text that does not fit the column continues on the next lines instead of being cut.</summary>
    private static void AddMenuItem(ITerminal t, List<string> lines, MenuItem item, int maxWidth)
    {
        List<string> wrapped = WrapText(item.Text, Math.Max(1, maxWidth));
        if (wrapped.Count == 0)
            wrapped.Add(item.Text);

        lines.Add(FormatMenuLine(t, wrapped[0], item.Key, maxWidth));
        for (int i = 1; i < wrapped.Count; i++)
            lines.Add(t.Muted(Truncate(wrapped[i], maxWidth)));
    }

    public static List<string> BuildMainViewLeftPanelLines(
        ITerminal t,
        GameState state,
        IReadOnlyList<MenuItem> menuItems,
        int leftColWidth,
        int noticeBrightnessMilli = 1000)
    {
        var tail = new List<string>();
        if (!string.IsNullOrEmpty(state.EntranceNotice))
        {
            tail.Add("");
            tail.AddRange(WrapText(state.EntranceNotice, leftColWidth).Select(line => t.Warn(line, noticeBrightnessMilli)));
        }

        AppendSpecificMenu(t, tail, menuItems, leftColWidth);
        return tail;
    }

    /// <summary>Actions that appear in every room, packed onto the rows under the drawing.</summary>
    public static List<string> BuildMainViewCommonMenuLines(
        ITerminal t,
        IReadOnlyList<MenuItem> menuItems,
        int width)
    {
        var lines = new List<string>();
        string current = "";
        foreach (MenuItem item in menuItems)
        {
            if (IsRoomSpecificMenuItem(item))
                continue;

            string piece = FormatMenuLine(t, item.Text, item.Key, width);
            if (current.Length == 0)
            {
                current = piece;
                continue;
            }

            string joined = current + "  " + piece;
            if (t.VisibleLength(joined) <= width)
            {
                current = joined;
                continue;
            }

            lines.Add(current);
            current = piece;
        }

        if (current.Length > 0)
            lines.Add(current);

        while (lines.Count < MainViewCommonMenuRows)
            lines.Add("");

        if (lines.Count > MainViewCommonMenuRows)
            return lines.Take(MainViewCommonMenuRows).ToList();

        return lines;
    }

    private static void AppendSpecificMenu(
        ITerminal t,
        List<string> lines,
        IReadOnlyList<MenuItem> menuItems,
        int leftColWidth)
    {
        foreach (MenuItem item in menuItems)
        {
            if (!IsRoomSpecificMenuItem(item))
                continue;

            AddMenuItem(t, lines, item, leftColWidth);
            if (IsGroundMenuLine(item) || item.BlankLineAfter)
                lines.Add("");
        }
    }

    /// <summary>Two soft dips for the locked-door notice. Full strength at the start, the middle, and the end.</summary>
    public static int LockedDoorNoticeBrightness(double progress)
    {
        double t = Math.Clamp(progress, 0, 1);
        double dip = Math.Sin(2 * Math.PI * t);
        return (int)Math.Round(1000 * (1 - 0.45 * dip * dip));
    }

    /// <summary>Keeps the first <paramref name="maxLines"/> wrapped lines. A cut block ends with an ellipsis.</summary>
    private static List<string> LimitLines(List<string> lines, int maxLines, int width)
    {
        if (maxLines <= 0)
            return [];
        if (lines.Count <= maxLines)
            return lines;

        var kept = lines.GetRange(0, maxLines);
        kept[^1] = WithEllipsis(kept[^1], width);
        return kept;
    }

    private static string WithEllipsis(string line, int width)
    {
        const string ellipsis = "…";
        if (width <= ellipsis.Length)
            return ellipsis;

        string trimmed = line.TrimEnd();
        int room = width - ellipsis.Length;
        if (trimmed.Length > room)
            trimmed = trimmed[..room].TrimEnd();
        if (trimmed.Length == 0)
            return ellipsis;

        return trimmed + ellipsis;
    }

    private static bool HasExit(Room room, char dir) =>
        room.Exits?.ContainsKey(dir.ToString()) == true;

    /// <summary>Horizontal wall; optional centered doorway — north uses <c>┘ └</c>, south <c>┐ ┌</c>.</summary>
    private static string BuildHorizontalWall(
        ITerminal t,
        char leftCorner,
        char rightCorner,
        int innerWidth,
        bool hasNorthSouthDoor,
        bool locked = false,
        bool uniformHalls = false)
    {
        string wall;
        if (!hasNorthSouthDoor || innerWidth < 3)
            wall = leftCorner + new string('─', innerWidth) + rightCorner;
        else
        {
            int dashTotal = innerWidth - 3;
            int leftDashes = dashTotal / 2;
            int rightDashes = dashTotal - leftDashes;
            bool northDoor = leftCorner == '┌' && rightCorner == '┐';
            string opening = locked ? LockMark(t) : " ";
            string gap = northDoor ? $"┘{opening}└" : $"┐{opening}┌";
            wall = leftCorner
                   + new string('─', leftDashes)
                   + gap
                   + new string('─', rightDashes)
                   + rightCorner;
        }

        // The whole wall sits on the outer edge, so the corridor beyond it is one column long.
        if (!uniformHalls || !t.UseAnsi)
            return wall;

        int joint = leftCorner == '┌' ? 1 : 2;
        return $"\x1b[219;{joint}m" + wall;
    }

    /// <summary>
    /// Asks the pixel host to place this door joint so every hallway matches.
    /// 1 top edge, 2 bottom edge, 3 side jamb above the opening, 4 side jamb below it.
    /// </summary>
    private static string HallJoint(ITerminal t, char ch, int joint)
    {
        if (!t.UseAnsi || joint == 0)
            return ch.ToString();

        return $"\x1b[219;{joint}m{ch}";
    }

    /// <summary>
    /// One padlock, shifted up half a row so it sits in the doorway shared with the wall above.
    /// The other side of the door stays a gap, so the same door is not drawn twice.
    /// </summary>
    private static string LockMark(ITerminal t)
    {
        string mark = ThroneDoor.MapMark.ToString();
        if (!t.UseAnsi)
            return mark;

        return $"\x1b[210;0;1;-500;1m{mark}\x1b[211m";
    }

    /// <summary>Inner rows: │ walls. An open side is two jambs, one per row, with the doorway between them. A stair replaces that mouth with steps.</summary>
    private static string BuildSideWallLine(
        ITerminal t,
        string paddedBody,
        bool openWest,
        bool openEast,
        int westStair,
        int eastStair,
        int innerRowIndex,
        int doorTop)
    {
        int doorRow = innerRowIndex - doorTop;
        int joint = doorRow == 0 ? 3 : doorRow == 1 ? 4 : 0;
        string left = westStair != 0
            ? StairSide(t, 'w', westStair, doorRow)
            : openWest
                ? doorRow switch
                {
                    0 => HallJoint(t, '┘', joint),
                    1 => HallJoint(t, '┐', joint),
                    _ => "│",
                }
                : "│";
        string right = eastStair != 0
            ? StairSide(t, 'e', eastStair, doorRow)
            : openEast
                ? doorRow switch
                {
                    0 => HallJoint(t, '└', joint),
                    1 => HallJoint(t, '┌', joint),
                    _ => "│",
                }
                : "│";
        return left + paddedBody + right;
    }

    /// <summary>First inner row of the two-row doorway. A taller room keeps that opening in the middle of the wall.</summary>
    private static int DoorInnerTop(int innerRowCount) => Math.Max(0, (innerRowCount - 2) / 2);

    /// <summary>
    /// The step that belongs on this room's own wall. The flight descends toward the east:
    /// the high tread is the western cell, the low tread the eastern one.
    /// </summary>
    private static string StairSide(ITerminal t, char direction, int delta, int innerRow)
    {
        bool highOnDoor = StairHighOnDoor(direction, delta);
        if (highOnDoor && innerRow == 0)
            return StairGlyph(t, high: true);
        if (!highOnDoor && innerRow == 1)
            return StairGlyph(t, high: false);
        return " ";
    }

    /// <summary>True when the high tread sits in the doorway and the low tread is the column outside the room.</summary>
    private static bool StairHighOnDoor(char direction, int delta)
    {
        bool descendEast = direction == 'e' ? delta < 0 : delta > 0;
        bool doorIsWestCell = direction == 'e';
        return descendEast == doorIsWestCell;
    }

    private static string StairGlyph(ITerminal t, bool high)
    {
        if (!t.UseAnsi)
            return high ? "┐" : "└";

        return (high ? StairHighMark : StairLowMark) + (high ? "┐" : "└");
    }

    /// <summary>
    /// Pads <paramref name="label"/> to <paramref name="inner"/> columns.
    /// When ANSI is on, a marker asks the pixel host to center the ink in that box.
    /// <paramref name="dyMilli"/> shifts the ink by that many thousandths of a row.
    /// </summary>
    private static string CenteredLabel(ITerminal t, string label, int inner, int dyMilli)
    {
        if (label.Length > inner)
            label = label[..inner];

        int pad = inner - label.Length;
        int left = pad / 2;
        string text = label;
        if (t.UseAnsi)
            text = $"\x1b[210;{left};{inner};{dyMilli};{label.Length}m{label}\x1b[211m";

        return new string(' ', left) + text + new string(' ', pad - left);
    }

    /// <summary>
    /// One hall glyph. The half toward the first room uses <paramref name="fromTier"/>; the other half uses <paramref name="toTier"/>.
    /// A vertical bar splits top then bottom. A horizontal bar splits left then right.
    /// </summary>
    public static string SplitHallGlyph(ITerminal t, char glyph, int fromTier, int toTier)
    {
        if (!t.UseAnsi)
            return glyph.ToString();

        return ThreatOpen(t, fromTier) + HallSplitMark + ThreatOpen(t, toTier) + glyph + t.Reset;
    }

    private static string ThreatOpen(ITerminal t, int tier, bool emphasize = false)
    {
        string wrapped = t.RoomThreat("│", tier, emphasize);
        int at = wrapped.IndexOf('│');
        if (at <= 0)
            return "";

        return wrapped[..at];
    }

    /// <summary>
    /// North–south corridor on the full map, the same <c>│ │</c> as the room card, split by the two rooms' colors.
    /// <see cref="MapHallMark"/> asks the pixel host to run those strokes into the walls.
    /// </summary>
    public static string BuildMapNorthSouthHall(ITerminal t, Room above, Room below, int outerWidth)
    {
        string pipe = SplitHallGlyph(t, '│', EncounterDifficulty.Of(above), EncounterDifficulty.Of(below));
        string row = CenterVisual(t, pipe + " " + pipe, outerWidth);
        if (!t.UseAnsi)
            return row;

        return MapHallMark + row;
    }

    /// <summary>
    /// One row of an east–west corridor on the full map. Two dashes, the west room's color then the east room's.
    /// <paramref name="joint"/> is 3 on the upper mouth and 4 on the lower, so the stroke lines up with the door.
    /// </summary>
    public static string BuildMapSideHall(ITerminal t, Room west, Room east, int joint)
    {
        return MapHallDash(t, west, joint) + MapHallDash(t, east, joint);
    }

    private static string MapHallDash(ITerminal t, Room room, int joint)
    {
        string glyph = t.UseAnsi ? $"\x1b[219;{joint}m─" : "─";
        return t.RoomThreat(glyph, EncounterDifficulty.Of(room), emphasize: false);
    }

    /// <summary>One horizontal row of an N–S corridor between stacked room panels (full <paramref name="outerWidth"/>); walls <c>│</c> sit beside the center with one space between.</summary>
    public static string BuildHallwayConnectorRow(ITerminal t, int outerWidth)
    {
        const string core = "│ │";
        if (outerWidth <= 0)
            return "";
        if (outerWidth < core.Length)
            return Truncate(core, outerWidth);

        return CenterVisual(t, core, outerWidth);
    }

    public static string[] BuildRoomPanel(
        ITerminal t,
        Room room,
        int outerWidth,
        bool isCurrentRoom = false,
        bool throneRoomOpen = true,
        bool uniformHalls = false,
        IReadOnlyList<Room>? rooms = null,
        bool markPlayer = false,
        int panelRows = RoomPanelRows)
    {
        int inner = outerWidth - 2;
        int innerRowCount = Math.Max(2, panelRows - 2);

        bool n = HasExit(room, 'n');
        bool e = HasExit(room, 'e');
        bool s = HasExit(room, 's');
        bool w = HasExit(room, 'w');
        int westStair = rooms is null ? 0 : ExitStairDelta(room, 'w', rooms);
        int eastStair = rooms is null ? 0 : ExitStairDelta(room, 'e', rooms);
        if (westStair != 0)
            w = false;
        if (eastStair != 0)
            e = false;

        var titleLines = WrapText(room.Name, Math.Max(1, inner));
        if (titleLines.Count > 2)
        {
            titleLines = titleLines.Take(2).ToList();
            titleLines[^1] = WithEllipsis(titleLines[^1], Math.Max(1, inner));
        }

        bool showPlayer = markPlayer && inner >= 2;
        int nameCols = showPlayer ? inner - 1 : inner;
        for (int i = 0; i < titleLines.Count; i++)
            titleLines[i] = Truncate(titleLines[i], Math.Max(1, nameCols));

        string top = BuildHorizontalWall(
            t, '┌', '┐', inner, hasNorthSouthDoor: n, locked: ThroneDoor.Blocks(room, 'n', throneRoomOpen), uniformHalls: uniformHalls);
        string bottom = BuildHorizontalWall(t, '└', '┘', inner, hasNorthSouthDoor: s, uniformHalls: uniformHalls);

        var innerRows = new List<string>(capacity: innerRowCount);

        int titleCount = Math.Clamp(titleLines.Count, 1, Math.Min(2, innerRowCount));
        int titleStart;
        int dyMilli;
        if (titleCount == 1 && innerRowCount % 2 == 0)
        {
            titleStart = innerRowCount / 2 - 1;
            dyMilli = 500;
        }
        else
        {
            titleStart = (innerRowCount - titleCount) / 2;
            dyMilli = 0;
        }

        int doorTop = DoorInnerTop(innerRowCount);
        int titleLineIndex = 0;
        for (int r = 0; r < innerRowCount; r++)
        {
            bool titleRow = r >= titleStart && titleLineIndex < titleCount && r < titleStart + titleCount;
            string body = titleRow
                ? CenteredLabel(t, titleLines[titleLineIndex++], nameCols, dyMilli)
                : new string(' ', nameCols);
            if (showPlayer)
                body = (r == 0 ? "☺" : " ") + body;

            innerRows.Add(BuildSideWallLine(t, body, w, e, westStair, eastStair, r, doorTop));
        }

        var plain = new List<string>(capacity: innerRowCount + 2) { top };
        plain.AddRange(innerRows);
        plain.Add(bottom);

        int tier = EncounterDifficulty.Of(room);
        string[] lines = plain.Select(line => t.RoomThreat(line, tier, isCurrentRoom)).ToArray();
        if (!showPlayer || !t.UseAnsi)
            return lines;

        string reopen = ThreatOpen(t, tier, isCurrentRoom);
        for (int i = 0; i < lines.Length; i++)
        {
            int at = lines[i].IndexOf('☺');
            if (at < 0)
                continue;

            lines[i] = lines[i][..at] + Terminal.PlayerAmber + "☺" + reopen + lines[i][(at + 1)..];
            break;
        }

        return lines;
    }

    /// <summary>One text row of a neighboring room drawn around the main-view room card.</summary>
    public const int RoomNeighborPeekRows = 1;

    /// <summary>The wide room map shows only the near wall of each neighboring room.</summary>
    public const int MainViewNeighborPeekRows = RoomNeighborPeekRows;

    /// <summary>Corridor rows between the room card and each neighbor peek.</summary>
    public const int RoomHallRows = 1;

    /// <summary>Marks a right-column row the pixel host draws at half a line, then pulls later rows up to match.</summary>
    public const string HalfRowMark = "\x1b[214m";

    /// <summary>
    /// A full-map corridor row. The pixel host draws its hall strokes across the whole line so they meet the walls.
    /// Later rows stay put; this is not the right-column half-row pack.
    /// </summary>
    public const string MapHallMark = "\x1b[216m";

    /// <summary>Marks the mini-map's first row. The right column is drawn on the text grid; the room card keeps its packed rows.</summary>
    public const string GridSnapMark = "\x1b[215m";

    /// <summary>Draw this row half a line higher than the packed rows above it.</summary>
    public const string LiftRowMark = "\x1b[217m";

    /// <summary>Title-screen art. The pixel host draws its strokes so the gate meets the shade towers.</summary>
    public const string TitleArtMark = "\x1b[226m";

    /// <summary>Marks the room-picture row that meets the ground. Rows below it may hang past that line.</summary>
    public const string RoomGroundMark = "\x1b[227m";

    /// <summary>Marks the room-picture column that sits on the room's horizontal center. The mark's visible column is that center.</summary>
    public const string RoomCenterMark = "\x1b[228m";

    /// <summary>Marks a floor picture. The art lies on the tilted ground. Unmarked pictures stand as facades.</summary>
    public const string RoomFloorMark = "\x1b[229m";

    /// <summary>Starts the next depth layer of a room picture. Layers run from far to near.</summary>
    public const string RoomLayerMark = "\x1b[230m";

    /// <summary>
    /// The next hall glyph is two colors. The color already in effect is the end toward the first room
    /// (top of a vertical bar, left of a horizontal bar). The color that follows is the other end.
    /// </summary>
    public const string HallSplitMark = "\x1b[218m";

    /// <summary>One stair tread in this cell: the higher step, with its riser on the right.</summary>
    public const string StairHighMark = "\x1b[222m";

    /// <summary>One stair tread in this cell: the lower step, with its riser on the left.</summary>
    public const string StairLowMark = "\x1b[223m";

    /// <summary>Both treads of a stair, drawn inside one mini-map cell. The flight descends to the right.</summary>
    public const string StairMiniMark = "\x1b[224m";

    /// <summary>Room card, a hall, and a one-row peek of each neighboring room above and below.</summary>
    public const int MainViewRoomViewportRows = MainViewRoomPanelRows + (MainViewNeighborPeekRows + RoomHallRows) * 2;

    /// <summary>
    /// Main-view room card, one column narrower, with neighboring rooms drawn beyond each open hall.
    /// The current room stays bold. A neighbor keeps its own threat color.
    /// <paramref name="peekRows"/> is how many rows of that neighbor to show, from the wall that faces this room.
    /// </summary>
    public static string[] BuildMainViewRoomViewport(
        ITerminal t,
        Room room,
        IReadOnlyList<Room> allRooms,
        int outerWidth,
        bool throneRoomOpen = true,
        int peekRows = RoomNeighborPeekRows,
        int panelRows = RoomPanelRows)
    {
        if (outerWidth < 5)
            return BuildRoomPanel(
                t, room, Math.Max(1, outerWidth), isCurrentRoom: true, throneRoomOpen: throneRoomOpen, rooms: allRooms);

        if (RoomImages.Lines(room.Id).Length > 0)
            return BuildPicturedRoomViewport(t, room, outerWidth, peekRows, panelRows, throneRoomOpen);

        int cardWidth = outerWidth - 2;
        int margin = 1;
        string[] card = BuildRoomPanel(
            t, room, cardWidth, isCurrentRoom: true, throneRoomOpen: throneRoomOpen, uniformHalls: true, rooms: allRooms, panelRows: panelRows);
        Room? northRoom = SameFloorExit(room, allRooms, 'n');
        Room? southRoom = SameFloorExit(room, allRooms, 's');
        Room? westRoom = SameFloorExit(room, allRooms, 'w');
        Room? eastRoom = SameFloorExit(room, allRooms, 'e');
        string[]? north = PeekPanel(t, northRoom, cardWidth, throneRoomOpen, allRooms, panelRows);
        string[]? south = PeekPanel(t, southRoom, cardWidth, throneRoomOpen, allRooms, panelRows);
        string[]? west = PeekPanel(t, westRoom, cardWidth, throneRoomOpen, allRooms, panelRows);
        string[]? east = PeekPanel(t, eastRoom, cardWidth, throneRoomOpen, allRooms, panelRows);

        string Hall(Room? other, bool otherIsAbove)
        {
            string row;
            if (other is null)
                row = new string(' ', outerWidth);
            else
            {
                int here = EncounterDifficulty.Of(room);
                int there = EncounterDifficulty.Of(other);
                int fromTier = otherIsAbove ? there : here;
                int toTier = otherIsAbove ? here : there;
                string pipe = SplitHallGlyph(t, '│', fromTier, toTier);
                string centered = CenterVisual(t, pipe + " " + pipe, cardWidth);
                row = PadRightVisual(t, new string(' ', margin) + centered, outerWidth);
            }

            if (!t.UseAnsi)
                return row;

            return HalfRowMark + row;
        }

        int peek = Math.Max(1, peekRows);
        int top = peek + RoomHallRows;
        var lines = new string[card.Length + top + RoomHallRows + peek];
        int northFrom = north is null ? -1 : north.Length - peek;
        for (int i = 0; i < peek; i++)
        {
            int row = north is null ? -1 : northFrom + i;
            lines[i] = NorthSouthPeek(t, north, northRoom, allRooms, row, outerWidth, cardWidth, throneRoomOpen, panelRows);
        }

        lines[peek] = Hall(northRoom, otherIsAbove: true);
        for (int row = 0; row < card.Length; row++)
        {
            string westEdge = StairOrFacingEdge(t, room, allRooms, 'w', westRoom, west, row, card.Length);
            string eastEdge = StairOrFacingEdge(t, room, allRooms, 'e', eastRoom, east, row, card.Length);
            lines[top + row] = PadRightVisual(t, westEdge + card[row] + eastEdge, outerWidth);
        }

        lines[top + card.Length] = Hall(southRoom, otherIsAbove: false);
        for (int i = 0; i < peek; i++)
            lines[top + card.Length + RoomHallRows + i] = NorthSouthPeek(t, south, southRoom, allRooms, i, outerWidth, cardWidth, throneRoomOpen, panelRows);
        return lines;
    }

    /// <summary>
    /// A room with its own picture keeps the same viewport size, without walls, halls, or neighbor slivers.
    /// Each exit is an arrow on the side that door used to occupy.
    /// A locked door shows the padlock in place of the arrow.
    /// </summary>
    private static string[] BuildPicturedRoomViewport(
        ITerminal t,
        Room room,
        int outerWidth,
        int peekRows,
        int panelRows,
        bool throneRoomOpen)
    {
        int peek = Math.Max(1, peekRows);
        int rows = panelRows + (peek + RoomHallRows) * 2;
        string blank = new string(' ', Math.Max(0, outerWidth));
        var lines = new string[rows];
        for (int i = 0; i < rows; i++)
            lines[i] = blank;

        int cardTop = peek + RoomHallRows;
        int cardBottom = cardTop + Math.Max(1, panelRows) - 1;
        int mid = cardTop + Math.Max(1, panelRows) / 2;
        int center = Math.Max(0, outerWidth / 2);

        if (HasExit(room, 'n') && cardTop < rows)
            lines[cardTop] = PlaceMark(t, lines[cardTop], center, ExitGlyph(room, 'n', '↑', throneRoomOpen));
        if (HasExit(room, 's') && cardBottom >= 0 && cardBottom < rows)
            lines[cardBottom] = PlaceMark(t, lines[cardBottom], center, ExitGlyph(room, 's', '↓', throneRoomOpen));
        if (HasExit(room, 'w') && mid < rows)
            lines[mid] = PlaceMark(t, lines[mid], 1, ExitGlyph(room, 'w', '←', throneRoomOpen));
        if (HasExit(room, 'e') && mid < rows)
            lines[mid] = PlaceMark(t, lines[mid], Math.Max(0, outerWidth - 2), ExitGlyph(room, 'e', '→', throneRoomOpen));

        return lines;
    }

    private static char ExitGlyph(Room room, char direction, char arrow, bool throneRoomOpen) =>
        ThroneDoor.Blocks(room, direction, throneRoomOpen) ? ThroneDoor.MapMark : arrow;

    private static string PlaceMark(ITerminal t, string line, int column, char glyph)
    {
        int width = t.VisibleLength(line);
        if (column < 0 || column >= width)
            return line;

        string mark = t.UseAnsi ? t.PortraitArt(glyph.ToString()) : glyph.ToString();
        var built = new StringBuilder(line.Length + mark.Length);
        int vis = 0;
        int i = 0;
        while (i < line.Length)
        {
            if (line[i] == '\x1b')
            {
                int start = i;
                i++;
                if (i < line.Length && line[i] == '[')
                {
                    i++;
                    while (i < line.Length && (line[i] < '@' || line[i] > '~'))
                        i++;
                    if (i < line.Length)
                        i++;
                }

                built.Append(line, start, i - start);
                continue;
            }

            int adv = char.IsSurrogatePair(line, i) ? 2 : 1;
            if (vis == column)
                built.Append(mark);
            else
                built.Append(line, i, adv);
            vis++;
            i += adv;
        }

        return built.ToString();
    }

    /// <summary>Columns (east/west) or rows (north/south) between the settled view of one room and the next.</summary>
    public static int RoomTravelSteps(char direction, int outerWidth, int viewportRows = 0)
    {
        if (direction is 'e' or 'w')
            return Math.Max(1, outerWidth - 2);

        int rows = viewportRows > 0
            ? viewportRows
            : RoomPanelRows + (RoomNeighborPeekRows + RoomHallRows) * 2;
        int cardRows = Math.Max(RoomPanelRows, rows - (RoomNeighborPeekRows + RoomHallRows) * 2);
        return cardRows + RoomHallRows;
    }

    /// <summary>
    /// One frame while walking from <paramref name="from"/> to <paramref name="to"/>.
    /// Step 0 is the settled leaving room. The last step is the settled arriving room.
    /// In between, the two room cards scroll as one map: a neighbor sliver is the edge of that room, not a second copy of it.
    /// </summary>
    public static string[] BuildRoomTravelFrame(
        string[] from,
        string[] to,
        char direction,
        int step,
        int outerWidth)
    {
        int steps = RoomTravelSteps(direction, outerWidth, from.Length);
        if (step <= 0)
            return from;
        if (step >= steps)
            return to;

        if (direction is 'e' or 'w')
            return SlideEastWest(from, to, direction, step, outerWidth);

        return SlideNorthSouth(from, to, direction, step);
    }

    /// <summary>
    /// Room card at fractional progress through a move. <see cref="RoomTravelMotion.Lines"/> is the cell-aligned window.
    /// The offsets slide it the rest of the way; the overflow row or column is the next cell the shift reveals.
    /// </summary>
    public static RoomTravelMotion BuildRoomTravelMotion(
        string[] from,
        string[] to,
        char direction,
        double progress,
        int outerWidth)
    {
        int steps = RoomTravelSteps(direction, outerWidth, from.Length);
        if (progress <= 0)
            return new RoomTravelMotion { Lines = from };
        if (progress >= 1)
            return new RoomTravelMotion { Lines = to };

        double traveled = progress * steps;
        if (direction is 'e' or 'w')
            return EastWestMotion(from, to, direction, traveled, steps, outerWidth);

        return NorthSouthMotion(from, to, direction, traveled, steps, outerWidth);
    }

    /// <summary>
    /// Changes floors in place. The leaving floor fades out and the arriving floor fades in. The card does not move.
    /// Going down, the leaving floor grows. Going up, it shrinks.
    /// </summary>
    public static RoomTravelMotion BuildStairTravelMotion(string[] from, string[] to, double progress, bool goingDown)
    {
        if (progress <= 0)
            return new RoomTravelMotion { Lines = from };
        if (progress >= 1)
            return new RoomTravelMotion { Lines = to };

        return new RoomTravelMotion
        {
            Lines = from,
            FadeLines = to,
            Fade = Math.Clamp(progress, 0, 1),
            FadeShrinks = !goingDown,
        };
    }

    private static RoomTravelMotion EastWestMotion(
        string[] from,
        string[] to,
        char direction,
        double traveled,
        int steps,
        int outerWidth)
    {
        bool eastward = direction == 'e';
        double slideF = eastward ? traveled : steps - traveled;
        (int slide, double fraction) = SplitCell(slideF);
        int step = eastward ? slide : steps - slide;
        string[] frame = BuildRoomTravelFrame(from, to, direction, step, outerWidth);
        // A zero offset draws the card one line at a time. Swapping that with the room image makes the map jump.
        if (fraction <= 0)
            fraction = RoomImageHold;

        string[] west = eastward ? from : to;
        string[] east = eastward ? to : from;
        int rows = Math.Min(west.Length, east.Length);
        var column = new string[rows];
        for (int i = 0; i < rows; i++)
        {
            string strip = EastWestStrip(west[i], east[i], outerWidth);
            column[i] = SliceVisible(strip, slide + outerWidth, 1);
        }

        return new RoomTravelMotion
        {
            Lines = frame,
            OffsetColumns = fraction,
            OverflowColumn = column,
        };
    }

    private static RoomTravelMotion NorthSouthMotion(
        string[] from,
        string[] to,
        char direction,
        double traveled,
        int steps,
        int outerWidth)
    {
        string[] strip = NorthSouthStrip(from, to, direction);
        // Halls are half a row tall. Equal time per row makes the map surge, then drag, which reads as a wobble.
        double posF = PixelPosition(strip, direction, traveled, steps);
        (int pos, double fraction) = SplitCell(posF);
        int step = direction == 'n' ? steps - pos : pos;
        string[] frame = BuildRoomTravelFrame(from, to, direction, step, outerWidth);
        if (fraction <= 0)
            fraction = RoomImageHold;
        int overflowAt = pos + frame.Length;
        string row = overflowAt >= 0 && overflowAt < strip.Length ? strip[overflowAt] ?? "" : "";
        return new RoomTravelMotion
        {
            Lines = frame,
            OffsetRows = fraction,
            OverflowRow = row,
        };
    }

    /// <summary>Keeps a mid-walk frame on the room image when the cell fraction is exactly zero.</summary>
    private const double RoomImageHold = 0.0001;

    /// <summary>
    /// Strip position for a walk, measured so each row takes time proportional to its height.
    /// North runs from the end of the strip back to the start.
    /// </summary>
    private static double PixelPosition(string[] strip, char direction, double traveled, int steps)
    {
        int n = Math.Min(steps, strip.Length);
        double total = 0;
        for (int i = 0; i < n; i++)
            total += RowWeight(strip[i]);

        if (n <= 0 || total <= 0)
            return direction == 'n' ? steps - traveled : traveled;

        double progress = traveled / steps;
        double target = direction == 'n' ? (1 - progress) * total : progress * total;
        double acc = 0;
        for (int i = 0; i < n; i++)
        {
            double h = RowWeight(strip[i]);
            if (acc + h >= target - 1e-9)
                return i + (h > 0 ? (target - acc) / h : 0);

            acc += h;
        }

        return n;
    }

    private static double RowWeight(string? line) =>
        line != null && line.Contains(HalfRowMark, StringComparison.Ordinal) ? 0.5 : 1;

    private static (int whole, double fraction) SplitCell(double cells)
    {
        int whole = (int)Math.Floor(cells + 1e-9);
        double fraction = cells - whole;
        if (fraction < 0.001)
            return (whole, 0);
        if (fraction > 0.999)
            return (whole + 1, 0);
        return (whole, fraction);
    }

    private static string[] SlideEastWest(
        string[] from,
        string[] to,
        char direction,
        int step,
        int outerWidth)
    {
        bool eastward = direction == 'e';
        string[] west = eastward ? from : to;
        string[] east = eastward ? to : from;
        int slide = eastward ? step : (outerWidth - 2) - step;
        int rows = Math.Min(west.Length, east.Length);
        var frame = new string[rows];
        for (int i = 0; i < rows; i++)
            frame[i] = SliceVisible(EastWestStrip(west[i], east[i], outerWidth), slide, outerWidth);

        return frame;
    }

    private static string EastWestStrip(string westRow, string eastRow, int outerWidth)
    {
        int tail = Math.Max(0, outerWidth - 2);
        return westRow + SliceVisible(eastRow, 2, tail);
    }

    private static string[] SlideNorthSouth(string[] from, string[] to, char direction, int step)
    {
        string[] strip = NorthSouthStrip(from, to, direction);
        int steps = RoomTravelSteps(direction, from.Length, from.Length);
        int pos = direction == 'n' ? steps - step : step;
        int frameRows = direction == 'n' ? to.Length : from.Length;
        var frame = new string[frameRows];
        for (int i = 0; i < frame.Length; i++)
        {
            int at = pos + i;
            frame[i] = at >= 0 && at < strip.Length ? strip[at] ?? "" : "";
        }

        return frame;
    }

    private static string[] NorthSouthStrip(string[] from, string[] to, char direction)
    {
        string[] northern = direction == 'n' ? to : from;
        string[] southern = direction == 'n' ? from : to;
        // Drop the southern room's north peek, its hall, and the part of its card already shown under the northern room.
        int peek = RoomNeighborPeekRows;
        int skip = RoomHallRows + peek * 2;
        int southCount = Math.Max(0, southern.Length - skip);
        var strip = new string[northern.Length + southCount];
        for (int i = 0; i < northern.Length; i++)
            strip[i] = northern[i];
        for (int i = 0; i < southCount; i++)
            strip[northern.Length + i] = southern[skip + i];
        return strip;
    }

    /// <summary>
    /// Visible-column window of an east/west slide. <paramref name="leftColored"/> and <paramref name="rightColored"/>
    /// keep their own colors; one border column sits between them.
    /// </summary>
    public static string ComposeEastWestSlideWindow(
        ITerminal t,
        string leftColored,
        string rightColored,
        int offset,
        int panelWidth,
        char hallChar)
    {
        int hallAt = panelWidth;
        int end = offset + panelWidth;
        var window = new StringBuilder();
        int i = offset;
        while (i < end)
        {
            if (i < hallAt)
            {
                int sliceEnd = Math.Min(end, hallAt);
                window.Append(SliceVisible(leftColored, i, sliceEnd - i));
                i = sliceEnd;
                continue;
            }

            if (i == hallAt)
            {
                window.Append(t.Border(hallChar.ToString()));
                i++;
                continue;
            }

            int rightStart = i - (hallAt + 1);
            window.Append(SliceVisible(rightColored, rightStart, end - i));
            i = end;
        }

        return window.ToString();
    }

    /// <summary>Copies <paramref name="width"/> visible columns starting at <paramref name="startCol"/>, replaying the active color.</summary>
    public static string SliceVisible(string text, int startCol, int width)
    {
        if (width <= 0 || startCol < 0 || string.IsNullOrEmpty(text))
            return "";

        int endCol = startCol + width;
        var active = new StringBuilder();
        var slice = new StringBuilder();
        bool writing = false;
        int col = 0;
        for (int i = 0; i < text.Length && col < endCol;)
        {
            if (text[i] == '\x1b' && i + 1 < text.Length && text[i + 1] == '[')
            {
                int seqStart = i;
                i += 2;
                while (i < text.Length && text[i] != 'm')
                    i++;
                if (i >= text.Length)
                    break;

                i++;
                string seq = text[seqStart..i];
                bool reset = seq is "\x1b[0m" or "\x1b[m";
                if (reset)
                    active.Clear();
                else
                    active.Append(seq);

                if (writing)
                    slice.Append(seq);
                continue;
            }

            if (col >= startCol)
            {
                if (!writing)
                {
                    if (active.Length > 0)
                        slice.Append(active);
                    writing = true;
                }

                slice.Append(text[i]);
            }

            col++;
            i++;
        }

        if (writing && active.Length > 0)
            slice.Append("\x1b[0m");

        return slice.ToString();
    }

    private static string[]? PeekPanel(
        ITerminal t,
        Room? neighbor,
        int cardWidth,
        bool throneRoomOpen,
        IReadOnlyList<Room> allRooms,
        int panelRows)
    {
        if (neighbor is null)
            return null;

        return BuildRoomPanel(
            t,
            neighbor,
            cardWidth,
            isCurrentRoom: false,
            throneRoomOpen: throneRoomOpen,
            uniformHalls: true,
            rooms: allRooms,
            panelRows: panelRows);
    }

    /// <summary>
    /// One row of the room beyond a north or south door, with that room's own east and west edges.
    /// A peek that omits those edges drops the bordering wall for a row, and the wall flickers back as the card scrolls.
    /// </summary>
    private static string NorthSouthPeek(
        ITerminal t,
        string[]? panel,
        Room? peeked,
        IReadOnlyList<Room> allRooms,
        int row,
        int outerWidth,
        int cardWidth,
        bool throneRoomOpen,
        int panelRows)
    {
        if (panel is null || peeked is null || row < 0 || row >= panel.Length)
            return new string(' ', outerWidth);

        Room? westRoom = SameFloorExit(peeked, allRooms, 'w');
        Room? eastRoom = SameFloorExit(peeked, allRooms, 'e');
        string[]? west = PeekPanel(t, westRoom, cardWidth, throneRoomOpen, allRooms, panelRows);
        string[]? east = PeekPanel(t, eastRoom, cardWidth, throneRoomOpen, allRooms, panelRows);
        string westEdge = FacingEdge(t, westRoom, west, row, takeLastColumn: true);
        string eastEdge = FacingEdge(t, eastRoom, east, row, takeLastColumn: false);
        return PadRightVisual(t, westEdge + panel[row] + eastEdge, outerWidth);
    }

    private static string FacingEdge(ITerminal t, Room? neighbor, string[]? panel, int row, bool takeLastColumn)
    {
        if (neighbor is null || panel is null || row < 0 || row >= panel.Length)
            return " ";

        string piece = EdgeColumn(panel[row], takeLastColumn);
        if (piece.Length == 0)
            return " ";

        return t.RoomThreat(piece, EncounterDifficulty.Of(neighbor), emphasize: false);
    }

    /// <summary>First or last visible column, keeping a hallway-joint mark that sits on that glyph.</summary>
    private static string EdgeColumn(string line, bool fromEnd)
    {
        string last = "";
        string sticky = "";
        string pending = "";
        for (int i = 0; i < line.Length;)
        {
            if (line[i] == '\x1b' && i + 1 < line.Length && line[i + 1] == '[')
            {
                int start = i;
                i += 2;
                while (i < line.Length && line[i] != 'm')
                    i++;
                if (i >= line.Length)
                    break;

                i++;
                string seq = line[start..i];
                if (seq is "\x1b[219;1m" or "\x1b[219;2m")
                    sticky = seq;
                else if (seq.StartsWith("\x1b[219;", StringComparison.Ordinal))
                    pending = seq;
                else if (seq is "\x1b[0m" or "\x1b[m")
                    sticky = "";
                continue;
            }

            int adv = char.IsSurrogatePair(line, i) ? 2 : 1;
            string mark = pending.Length > 0 ? pending : sticky;
            last = mark + line.Substring(i, adv);
            if (!fromEnd)
                return last;

            pending = "";
            i += adv;
        }

        return fromEnd ? last : "";
    }

    /// <summary>
    /// How many floors <paramref name="direction"/> changes, negative when the stair goes down.
    /// Zero when that way is a hallway or there is no exit.
    /// </summary>
    public static int ExitStairDelta(Room room, char direction, IReadOnlyList<Room> allRooms)
    {
        Room? dest = ExitRoom(room, allRooms, direction);
        if (dest is null || dest.Level == room.Level)
            return 0;

        return dest.Level - room.Level;
    }

    /// <summary>The neighbor through a hallway. A stair is not on this floor, so it is not a neighbor.</summary>
    private static Room? SameFloorExit(Room room, IReadOnlyList<Room> allRooms, char direction)
    {
        if (ExitStairDelta(room, direction, allRooms) != 0)
            return null;

        return ExitRoom(room, allRooms, direction);
    }

    /// <summary>
    /// The column just outside a stair, or the facing wall of a same-floor neighbor.
    /// Steps descend to the east, so the outside column holds whichever tread is not on the door.
    /// </summary>
    private static string StairOrFacingEdge(
        ITerminal t,
        Room room,
        IReadOnlyList<Room> allRooms,
        char direction,
        Room? neighbor,
        string[]? panel,
        int cardRow,
        int cardRows)
    {
        int delta = ExitStairDelta(room, direction, allRooms);
        if (delta == 0)
            return FacingEdge(t, neighbor, panel, cardRow, direction == 'w');

        int inner = cardRow - 1;
        int doorTop = DoorInnerTop(Math.Max(2, cardRows - 2));
        int doorRow = inner - doorTop;
        bool highOnDoor = StairHighOnDoor(direction, delta);
        bool high = !highOnDoor && doorRow == 0;
        bool low = highOnDoor && doorRow == 1;
        if (!high && !low)
            return " ";

        return t.RoomThreat(StairGlyph(t, high), EncounterDifficulty.Of(room), emphasize: false);
    }

    /// <summary>
    /// The stair step in the two-column gap beside a room on the full map.
    /// Null when this row of the gap is the half the door itself already draws.
    /// </summary>
    public static string? MapStairBeside(
        ITerminal t,
        Room room,
        char direction,
        bool upperRow,
        IReadOnlyList<Room> rooms)
    {
        int delta = ExitStairDelta(room, direction, rooms);
        if (delta == 0)
            return null;

        bool highOnDoor = StairHighOnDoor(direction, delta);
        bool stepIsHigh = upperRow && !highOnDoor;
        bool stepIsLow = !upperRow && highOnDoor;
        if (!stepIsHigh && !stepIsLow)
            return null;

        string step = t.RoomThreat(StairGlyph(t, stepIsHigh), EncounterDifficulty.Of(room), emphasize: false);
        bool stepFirst = direction == 'e';
        return stepFirst ? step + " " : " " + step;
    }

    private static Room? ExitRoom(Room room, IReadOnlyList<Room> allRooms, char dir)
    {
        if (room.Exits is null || !room.Exits.TryGetValue(dir.ToString(), out string? id) || string.IsNullOrWhiteSpace(id))
            return null;

        for (int i = 0; i < allRooms.Count; i++)
        {
            if (allRooms[i].Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                return allRooms[i];
        }

        return null;
    }

    /// <summary>Lines in <see cref="BuildRoomPanel"/>.</summary>
    public const int RoomPanelRows = 4;

    /// <summary>
    /// Taller room card for the adventure map. It fills the left column.
    /// Body is 21 rows: 1 lead row, 18 for the drawing, and 2 for the common menu.
    /// </summary>
    public const int MainViewRoomPanelRows = 14;

    /// <summary>Rows reserved under the room drawing for actions that appear in every room.</summary>
    public const int MainViewCommonMenuRows = 2;

    /// <summary>
    /// Body rows for the adventure view. The room drawing fills the wide column.
    /// The mini-map sits on the last rows of the right column.
    /// </summary>
    public static int MainViewBodyHeight(int leftLineCount, int mapRows)
    {
        int left = MainViewRightColumnLeadRows + MainViewRoomViewportRows + MainViewCommonMenuRows;
        int right = mapRows;
        if (leftLineCount > 0)
            right += MainViewRightColumnLeadRows + leftLineCount + 1;
        int screenBody = ScreenRows - AdventureBodyStartRow;
        return Math.Max(screenBody, Math.Max(left, right));
    }

    /// <summary>
    /// Wide column for the adventure view. The room drawing stays under the title gap.
    /// Description and menu sit under it, shortened to the rows that remain.
    /// </summary>
    public static string[] BuildMainViewLeftLines(
        ITerminal t,
        Room room,
        IReadOnlyList<Room> allRooms,
        IReadOnlyList<string> textLines,
        int outerWidth,
        bool throneRoomOpen = true)
    {
        string[] roomLines = BuildMainViewRoomViewport(
            t, room, allRooms, outerWidth, throneRoomOpen, MainViewNeighborPeekRows, MainViewRoomPanelRows);
        int body = MainViewBodyHeight(textLines.Count, MiniMap.RowCount(allRooms));
        string blank = new string(' ', Math.Max(0, outerWidth));
        var lines = new string[Math.Max(1, body)];
        for (int i = 0; i < lines.Length; i++)
            lines[i] = blank;

        CopyLines(lines, MainViewRightColumnLeadRows, roomLines);
        if (textLines.Count > 0)
        {
            int menuTop = Math.Max(0, lines.Length - textLines.Count);
            for (int i = 0; i < textLines.Count && menuTop + i < lines.Length; i++)
                lines[menuTop + i] = PadRightVisual(t, textLines[i], outerWidth);
        }

        return lines;
    }

    /// <summary>
    /// Right column for the adventure view. Room-specific options stay at the top.
    /// The mini-map is anchored to the last rows.
    /// </summary>
    public static string[] BuildMainViewRightLines(
        ITerminal t,
        Room room,
        IReadOnlyList<Room> allRooms,
        int outerWidth,
        IReadOnlyList<string> menuLines)
    {
        int mapWidth = Math.Min(Math.Max(0, outerWidth), MapPanelOuterWidth);
        string[] mapLines = MiniMap.Build(t, allRooms, room, mapWidth);
        int mapSlot = mapLines.Length;
        int charted = MiniMap.RowCount(allRooms);
        if (charted > mapSlot)
            mapSlot = charted;
        int body = MainViewBodyHeight(0, mapSlot);
        string blank = new string(' ', Math.Max(0, outerWidth));
        var lines = new string[Math.Max(1, body)];
        for (int i = 0; i < lines.Length; i++)
            lines[i] = blank;

        int mapTop = mapLines.Length > 0 ? lines.Length - mapLines.Length : lines.Length;
        int optionTop = MainViewRightColumnLeadRows;
        for (int i = 0; i < menuLines.Count && optionTop + i < mapTop; i++)
            lines[optionTop + i] = PlaceAdventureRightLine(t, menuLines[i], outerWidth);
        if (mapLines.Length > 0)
        {
            for (int i = 0; i < mapLines.Length; i++)
                lines[mapTop + i] = PlaceAdventureRightLine(t, mapLines[i], outerWidth);
            if (t.UseAnsi)
                lines[mapTop] = GridSnapMark + lines[mapTop];
        }

        return lines;
    }

    /// <summary>Places a menu or mini-map line in the adventure right column, flush with the title bar.</summary>
    public static string PlaceAdventureRightLine(ITerminal t, string line, int outerWidth)
    {
        int indent = Math.Max(0, outerWidth - MapPanelOuterWidth);
        if (indent == 0)
            return PadRightVisual(t, line, outerWidth);

        return PadRightVisual(t, new string(' ', indent) + line, outerWidth);
    }

    private static void CopyLines(string[] dest, int start, IReadOnlyList<string> source)
    {
        for (int i = 0; i < source.Count; i++)
        {
            int y = start + i;
            if (y < 0 || y >= dest.Length)
                continue;
            dest[y] = source[i];
        }
    }

    /// <summary>
    /// Every row truncated to <paramref name="panelOuter"/> visible columns, then centered (monster/item art, HP lines).
    /// Short rows are right-padded to a common block width so sprite columns line up, then centered with odd padding biased left.
    /// </summary>
    public static string[] BuildPortraitPanelCells(ITerminal t, IReadOnlyList<string> borderedLines, int panelOuter)
    {
        int n = borderedLines.Count;
        int blockW = 0;
        for (int i = 0; i < n; i++)
        {
            int v = t.VisibleLength(borderedLines[i]);
            if (v > 0 && v < panelOuter)
                blockW = Math.Max(blockW, v);
        }

        if (blockW == 0)
            blockW = 1;

        var panel = new string[n];
        for (int i = 0; i < n; i++)
        {
            string line = borderedLines[i];
            int v = t.VisibleLength(line);
            string sized = v == 0 || v >= panelOuter
                ? line
                : PadRightVisual(t, line, blockW);
            string clipped = t.TruncateVisible(sized, panelOuter);
            // Include v == blockW so the widest sprite row uses the same odd-padding rule as padded
            // shorter rows; otherwise one row shifts a space (inventory + fight portraits).
            bool widenedToBlock = v > 0 && v < panelOuter && v <= blockW;
            panel[i] = widenedToBlock
                ? CenterVisualBiasOddLeft(t, clipped, panelOuter)
                : CenterVisual(t, clipped, panelOuter);
        }

        return panel;
    }

    /// <summary>
    /// How many portrait cards fit under the bestiary list. The title and the back hint each take a row.
    /// A card is never cut off; extra list lines are dropped before a card row is.
    /// </summary>
    public static BestiaryStrip FitBestiaryStrip(int monsterCount)
    {
        int cardW = BestiaryCardColumns;
        int cardH = BestiaryCardRows;
        int perRow = 0;
        while (perRow < monsterCount && (perRow + 1) * cardW + perRow * BestiaryCardGap <= ScreenWidth)
            perRow++;

        int listLines = Math.Min(Math.Max(monsterCount, 0), 9);
        int cardRows = 0;
        if (perRow > 0 && listLines > 0)
            cardRows = (listLines + perRow - 1) / perRow;

        const int chrome = 2;
        while (cardRows > 1 && chrome + listLines + cardRows * cardH > ScreenRows)
            cardRows--;
        while (listLines > 0 && chrome + listLines + cardRows * cardH > ScreenRows)
            listLines--;

        if (listLines == 0 || perRow == 0)
            cardRows = 0;
        else
            cardRows = Math.Min(cardRows, (listLines + perRow - 1) / perRow);

        if (cardRows > 0 && chrome + listLines + cardRows * cardH > ScreenRows)
            cardRows = 0;

        int cards = cardRows == 0 ? 0 : Math.Min(listLines, perRow * cardRows);
        return new BestiaryStrip
        {
            CardsPerRow = perRow,
            CardRows = cardRows,
            ListLines = listLines,
            Cards = cards,
        };
    }

    /// <summary>
    /// Pads or trims inner portrait rows to <see cref="PortraitCardInnerLineCount"/> (center vertical padding;
    /// if too tall, drops lines from the middle inward until it fits).
    /// <paramref name="pinContentToTop"/> keeps the first row at the top and pads below it.
    /// </summary>
    public static string[] FitPortraitCardInnerLines(
        ITerminal t,
        IReadOnlyList<string> lines,
        int innerWidth,
        bool pinContentToTop = false)
    {
        int target = PortraitCardInnerLineCount;
        string blankRow = CenterVisual(t, "", innerWidth);
        if (lines.Count == target)
            return lines.ToArray();

        if (lines.Count < target)
        {
            int pad = target - lines.Count;
            int topPad = pinContentToTop ? 0 : pad / 2;
            int bottomPad = pad - topPad;
            var padded = new List<string>(target);
            for (int i = 0; i < topPad; i++)
                padded.Add(blankRow);
            padded.AddRange(lines);
            for (int i = 0; i < bottomPad; i++)
                padded.Add(blankRow);
            return padded.ToArray();
        }

        var list = lines.ToList();
        while (list.Count > target)
        {
            int mid = list.Count / 2;
            list.RemoveAt(mid);
        }

        return list.ToArray();
    }

    /// <summary>Thin box: inner rows padded to <c>outerWidth - 2</c> visible columns.</summary>
    public static string[] WrapThinBoxAroundInnerRows(ITerminal t, string[] innerRows, int outerWidth)
    {
        int inner = outerWidth - 2;
        string top = t.PortraitFrame("┌" + new string('─', inner) + "┐");
        string bottom = t.PortraitFrame("└" + new string('─', inner) + "┘");
        int n = innerRows.Length;
        var result = new string[n + 2];
        result[0] = top;
        for (int i = 0; i < n; i++)
        {
            string body = PadRightVisual(t, innerRows[i], inner);
            result[i + 1] = t.PortraitFrame("│") + body + t.PortraitFrame("│");
        }

        result[n + 1] = bottom;
        return result;
    }

    /// <summary>Wide layout: left column at x=0, right panel at <see cref="RightPanelStartX"/>.</summary>
    public static void DrawTwoColumnRegion(
        ITerminal t,
        ScreenBuffer buffer,
        int startY,
        int leftColWidth,
        int gap,
        int panelOuter,
        int screenWidth,
        IReadOnlyList<string> leftLines,
        IReadOnlyList<string> rightPanelLines,
        int rightPanelTopOffset)
    {
        int imageH = rightPanelLines.Count;
        int leftCount = leftLines.Count;
        string blankPanelRow = new string(' ', panelOuter);
        int h = Math.Max(leftCount, rightPanelTopOffset + imageH);

        for (int i = 0; i < h; i++)
        {
            string left = i < leftCount ? leftLines[i] : "";
            int legacyPi = i - rightPanelTopOffset;
            int pi = legacyPi >= 0 && legacyPi < imageH ? legacyPi : -1;
            string right = pi >= 0 ? rightPanelLines[pi] : blankPanelRow;
            right = PadRightVisual(t, right, panelOuter);
            string row = PadRightVisual(t, left, leftColWidth) + new string(' ', gap) + right;
            buffer.DrawText(0, startY + i, PadRightVisual(t, row, screenWidth));
        }
    }

    /// <summary>
    /// Draws the same row as <see cref="DrawTwoColumnRegion"/> in one pass (used when the right cell is computed per frame).
    /// </summary>
    public static void DrawWideCompositeRow(
        ITerminal t,
        ScreenBuffer buffer,
        int y,
        string left,
        string right,
        int leftColWidth,
        int gap,
        int panelOuter,
        int screenWidth)
    {
        string r = PadRightVisual(t, right, panelOuter);
        string row = PadRightVisual(t, left, leftColWidth) + new string(' ', gap) + r;
        buffer.DrawText(0, y, PadRightVisual(t, row, screenWidth));
    }

    /// <summary>Line count for <see cref="DrawStackedTwoColumnFallback"/> (excluding title rows).</summary>
    public static int CountStackedContentRows(int leftCount, int portraitLineCount, int rightPanelTopOffset)
    {
        int n = leftCount;
        if (portraitLineCount > 0 && rightPanelTopOffset > 0)
            n++;
        n += portraitLineCount;
        return n;
    }

    /// <summary>Narrow / redirected: left block then gap then right block, full width each section line-by-line.</summary>
    public static void DrawStackedTwoColumnFallback(
        ScreenBuffer buffer,
        int startY,
        IReadOnlyList<string> leftLines,
        IReadOnlyList<string> portraitPanelLines,
        int rightPanelTopOffset)
    {
        int y = startY;
        foreach (string line in leftLines)
        {
            buffer.DrawText(0, y, line);
            y++;
        }

        if (portraitPanelLines.Count > 0)
        {
            if (rightPanelTopOffset > 0)
            {
                buffer.DrawText(0, y, "");
                y++;
            }

            foreach (string line in portraitPanelLines)
            {
                buffer.DrawText(0, y, line);
                y++;
            }
        }
    }

    /// <summary>Main adventure view: title, body (wide or stacked), trailing blank line in wide mode.</summary>
    public static void DrawInto(
        ITerminal t,
        IConsoleWrapper console,
        ScreenBuffer buffer,
        GameState state,
        IReadOnlyList<Room> allRooms,
        IReadOnlyList<MenuItem> menuItems,
        int equippedArmorRating,
        int noticeBrightnessMilli = 1000)
    {
        int leftColWidth = MainRoomOuterWidth;
        int panelOuter = AdventureRightColumnWidth;
        int screenWidth = ScreenWidth;

        string titleBarFirst = BuildAdventureTitleRow(t, state, screenWidth, equippedArmorRating);
        var specificLines = BuildMainViewLeftPanelLines(t, state, menuItems, MapPanelOuterWidth, noticeBrightnessMilli);
        var commonLines = BuildMainViewCommonMenuLines(t, menuItems, leftColWidth);
        string[] leftLines = BuildMainViewLeftLines(
            t,
            state.CurrentRoom,
            allRooms,
            commonLines,
            leftColWidth,
            state.ThroneRoomOpen);
        string[] right = BuildMainViewRightLines(
            t,
            state.CurrentRoom,
            allRooms,
            panelOuter,
            specificLines);

        buffer.DrawText(0, 0, titleBarFirst);

        if (CanUseWideLayout(console, screenWidth))
        {
            int H = right.Length;
            DrawTwoColumnRegion(
                t,
                buffer,
                startY: AdventureBodyStartRow,
                leftColWidth,
                Gap,
                panelOuter,
                screenWidth,
                leftLines,
                right,
                rightPanelTopOffset: 0);
            buffer.DrawText(0, AdventureBodyStartRow + H, new string(' ', screenWidth));
            return;
        }

        DrawStackedTwoColumnFallback(buffer, AdventureBodyStartRow, leftLines, right, rightPanelTopOffset: 0);
        buffer.DrawText(0, AdventureBodyStartRow + leftLines.Length + right.Length, "");
    }

    /// <summary>The current room's picture, drawn over the map. Null when that room has no image.</summary>
    public static ScaledPicture? BuildRoomPicture(
        ITerminal t,
        Room room,
        double offsetColumns = 0,
        double offsetRows = 0,
        double opacity = 1)
    {
        string[][] artLayers = RoomImages.Layers(room.Id);
        if (artLayers.Length == 0 || opacity <= 0)
            return null;

        int sourceRows = RoomImages.SharedRows(artLayers);
        if (sourceRows == 0)
            return null;

        int sourceColumns = RoomImages.SharedColumns(artLayers, t.VisibleLength);
        var layers = new string[artLayers.Length][];
        for (int layer = 0; layer < artLayers.Length; layer++)
        {
            string[] src = RoomImages.PadRows(artLayers[layer], sourceRows);
            var marked = new string[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                string line = t.UseAnsi ? src[i] : t.StripAnsi(src[i]);
                marked[i] = t.UseAnsi ? TitleArtMark + line : line;
            }

            layers[layer] = marked;
        }

        string[] lines = layers[^1];

        var titleLines = WrapText(room.Name, Math.Max(1, MainRoomOuterWidth - 2));
        if (titleLines.Count > 2)
        {
            titleLines = titleLines.Take(2).ToList();
            titleLines[^1] = WithEllipsis(titleLines[^1], Math.Max(1, MainRoomOuterWidth - 2));
        }

        int tier = EncounterDifficulty.Of(room);
        for (int i = 0; i < titleLines.Count; i++)
        {
            string line = titleLines[i];
            titleLines[i] = t.UseAnsi ? t.RoomThreat(line, tier, emphasize: true) : line;
        }

        return new ScaledPicture
        {
            Column = 0,
            Row = AdventureBodyStartRow + MainViewRightColumnLeadRows,
            CellWidth = MainRoomOuterWidth,
            CellHeight = MainViewRoomViewportRows,
            Lines = lines,
            SourceColumns = sourceColumns,
            GroundRow = RoomImages.SharedGroundRow(artLayers, sourceRows),
            CenterColumn = RoomImages.SharedCenterColumn(artLayers, sourceColumns),
            UprightInRoom = true,
            FloorInRoom = RoomImages.SharedFloor(artLayers),
            RoomId = room.Id,
            Title = string.Join('\n', titleLines),
            OffsetColumns = offsetColumns,
            OffsetRows = offsetRows,
            Opacity = Math.Clamp(opacity, 0, 1),
            Layers = layers,
        };
    }

    /// <summary>
    /// Where a room picture sits while walking. The leaving picture starts centered and slides away.
    /// The arriving picture starts one room away and slides into the center.
    /// </summary>
    public static void RoomPictureTravelShift(
        char direction,
        double progress,
        int outerWidth,
        int viewportRows,
        bool arriving,
        out double offsetColumns,
        out double offsetRows)
    {
        progress = Math.Clamp(progress, 0, 1);
        int steps = RoomTravelSteps(direction, outerWidth, viewportRows);
        double remain = arriving ? 1 - progress : -progress;
        offsetColumns = 0;
        offsetRows = 0;
        if (direction == 'e')
            offsetColumns = remain * steps;
        else if (direction == 'w')
            offsetColumns = -remain * steps;
        else if (direction == 's')
            offsetRows = remain * steps;
        else if (direction == 'n')
            offsetRows = -remain * steps;
    }
}

/// <summary>Portrait cards shown under the bestiary list, and how many names still fit above them.</summary>
public class BestiaryStrip
{
    public int CardsPerRow { get; init; }
    public int CardRows { get; init; }
    public int ListLines { get; init; }
    public int Cards { get; init; }
}

/// <summary>
/// A block of text drawn as a picture, scaled into a cell rectangle.
/// Text consoles ignore these. The debug bestiary uses them so a fight portrait can sit in a smaller box.
/// </summary>
public class ScaledPicture
{
    public int Column { get; init; }
    public int Row { get; init; }
    public int CellWidth { get; init; }
    public int CellHeight { get; init; }
    public string[] Lines { get; init; } = [];

    /// <summary>Visible columns in <see cref="Lines"/>. Zero keeps the bestiary portrait width.</summary>
    public int SourceColumns { get; init; }

    /// <summary>Row that meets the ground. Rows below it hang past that line. -1 uses the last row.</summary>
    public int GroundRow { get; init; } = -1;

    /// <summary>Column that sits on the room center. Negative uses the middle of <see cref="SourceColumns"/>.</summary>
    public double CenterColumn { get; init; } = -1;

    /// <summary>Draw the picture in the current room, over the map.</summary>
    public bool UprightInRoom { get; init; }

    /// <summary>Lie the picture on the tilted ground. False stands it as a facade.</summary>
    public bool FloorInRoom { get; init; }

    /// <summary>Room this picture belongs to. Empty for portraits and other pictures.</summary>
    public string RoomId { get; init; } = "";

    /// <summary>Room name drawn with a room picture. Empty for other pictures.</summary>
    public string Title { get; init; } = "";

    /// <summary>Shift the room picture by this many columns. Positive moves right.</summary>
    public double OffsetColumns { get; init; }

    /// <summary>Shift the room picture by this many rows. Positive moves down.</summary>
    public double OffsetRows { get; init; }

    /// <summary>1 is fully drawn. Stair travel fades the leaving and arriving pictures.</summary>
    public double Opacity { get; init; } = 1;

    /// <summary>Depth planes from far to near. Empty means <see cref="Lines"/> is the only plane.</summary>
    public string[][] Layers { get; init; } = [];
}

/// <summary>
/// Slides a rectangle of the screen sideways by a fraction of a column.
/// Used for the monster's attack shake. Text consoles ignore it.
/// </summary>
public class PortraitNudge
{
    public int Row { get; init; }
    public int RowCount { get; init; }
    public int Column { get; init; }
    public int ColumnCount { get; init; }
    public double OffsetColumns { get; init; }
}

/// <summary>A cell rectangle the pixel host draws as a selection highlight. Text consoles ignore it.</summary>
public class SelectionOverlay
{
    public int Column { get; set; }
    public int Row { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}

/// <summary>One card in the editor's layer stack. Pixels are 0xRRGGBB, or 0 for an empty sample.</summary>
public class LayerPanelCard
{
    public string Name { get; init; } = "";
    public int ThumbWidth { get; init; }
    public int ThumbHeight { get; init; }
    public int[] Pixels { get; init; } = [];
}

/// <summary>
/// Graphical layer stack beside the ANSI editor canvas. Drag a card to reorder.
/// Text consoles ignore it.
/// </summary>
public class EditorLayerPanel
{
    public int Column { get; init; }
    public int Row { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int Active { get; init; }
    public int DragFrom { get; init; } = -1;
    public int DragTo { get; init; } = -1;
    public int Scroll { get; init; }
    public int CardRows { get; init; } = 1;
    public LayerPanelCard[] Cards { get; init; } = [];
}

/// <summary>Border and cell grid around the ANSI editor drawing area. Text consoles ignore it.</summary>
public class EditorCanvasOverlay
{
    public int Column { get; init; }
    public int Row { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
}

/// <summary>
/// Onion-skin composite of an ANSI editor canvas. The active layer stays solid.
/// Other layers stay visible and fade with distance. Text consoles ignore it.
/// </summary>
public class EditorLayerOverlay
{
    public int Column { get; init; }
    public int Row { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int ActiveLayer { get; init; }
    public string[][] LayerLines { get; init; } = [];
    public int CursorColumn { get; init; }
    public int CursorRow { get; init; }
    public string CursorGlyph { get; init; } = "·";
}

/// <summary>One room-card frame while walking. Offsets glide a hallway. <see cref="Fade"/> dissolves one floor into the next.</summary>
public class RoomTravelMotion
{
    public required string[] Lines { get; init; }
    public double OffsetRows { get; init; }
    public double OffsetColumns { get; init; }
    public string OverflowRow { get; init; } = "";
    public string[] OverflowColumn { get; init; } = [];

    /// <summary>0 is the leaving floor. 1 is <see cref="FadeLines"/>.</summary>
    public double Fade { get; init; }
    public string[] FadeLines { get; init; } = [];

    /// <summary>The leaving floor shrinks while it fades. Going down, it grows instead.</summary>
    public bool FadeShrinks { get; init; }
}
