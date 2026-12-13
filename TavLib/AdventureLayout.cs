using System.Text;
using Tav.Models;

namespace Tav;

/// <summary>Fixed column geometry and adventure/map panel composition. Draws into a <see cref="ScreenBuffer"/> at explicit coordinates.</summary>
public static class AdventureLayout
{
    public const int Gap = 2;
    public const int LeftColumnWidth = 46;
    // Room panel spec (see README): 16 chars wide, 5 chars tall.
    public const int MapPanelOuterWidth = 16;

    /// <summary>Monster/item portrait frame: two columns wider than the room/map panel.</summary>
    public const int PortraitCardOuterWidth = MapPanelOuterWidth + 2;

    /// <summary>Interior width between thin vertical portrait borders.</summary>
    public const int PortraitCardInnerWidth = PortraitCardOuterWidth - 2;

    /// <summary>Fixed inner row count for portrait cards (tall cells + room for 7-line art); one line taller than the prior 11-row card.</summary>
    public const int PortraitCardInnerLineCount = 12;

    public const int ScreenWidth = LeftColumnWidth + Gap + PortraitCardOuterWidth;

    /// <summary>Rows the pixel host sizes its font for; screens taller than this get a smaller font.</summary>
    public const int ScreenRows = 22;

    /// <summary>Segment count for HP bars in the title row and monster portrait.</summary>
    public const int HealthBarWidth = 12;

    /// <summary>First column of the right panel in wide layout (map, portrait, compass).</summary>
    public const int RightPanelStartX = LeftColumnWidth + Gap;

    /// <summary>Vertical offset from the content start row: room/map begins one line below the title block gap.</summary>
    public const int MainViewRightPanelTopOffset = 1;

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

    /// <summary>Title on the left; health bar, HP, gold, level, XP, and armor on the same top line.</summary>
    public static string BuildTitleBarFirstRow(
        ITerminal t,
        string screenTitle,
        GameState state,
        int screenWidth,
        int equippedArmorRating)
    {
        string left = t.Title(screenTitle);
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
        string stats = t.HpStatus(state.HitPoints, state.MaxHitPoints)
                       + t.Muted("  Gold: ")
                       + t.Gold(state.Gold.ToString())
                       + PlayerLeveling.BuildXpTitleFragment(t, state);
        if (equippedArmorRating > 0)
            stats += t.Muted("  Armor ") + t.Accent(equippedArmorRating.ToString());
        return stats;
    }

    public static string BuildHealthBar(ITerminal t, int currentHp, int maxHp, int barWidth = HealthBarWidth)
    {
        if (maxHp <= 0)
            return "";

        int shown = Math.Max(0, currentHp);
        int filled = (int)Math.Round((double)shown / maxHp * barWidth);
        filled = Math.Clamp(filled, 0, barWidth);
        int empty = barWidth - filled;
        string filledGlyphs = new string('█', filled);
        string emptyGlyphs = new string('█', empty);
        if (!t.UseAnsi)
            return filledGlyphs + emptyGlyphs;

        double ratio = (double)shown / maxHp;
        string fillOpen = ratio <= 0.25 ? "\x1b[91m" : ratio <= 0.5 ? "\x1b[93m" : "\x1b[92m";
        return fillOpen + filledGlyphs + t.Reset + t.Muted(emptyGlyphs);
    }

    public static List<string> BuildLeftColumnLines(ITerminal t, GameState state, int leftColWidth)
    {
        var leftLines = new List<string>
        {
            t.RoomThreat(
                Truncate(state.CurrentRoom.Name, leftColWidth),
                EncounterDifficulty.Of(state.CurrentRoom),
                emphasize: true),
        };
        leftLines.Add("");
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

    public static List<string> BuildMainViewLeftPanelLines(
        ITerminal t,
        GameState state,
        IReadOnlyList<MenuItem> menuItems,
        int leftColWidth)
    {
        var lines = BuildLeftColumnLines(t, state, leftColWidth);
        if (menuItems.Count == 0)
            return lines;

        lines.Add("");
        int i = 0;
        if (IsGroundMenuLine(menuItems[0]))
        {
            lines.Add(FormatMenuLine(t, menuItems[0].Text, menuItems[0].Key, leftColWidth));
            lines.Add("");
            i = 1;
        }

        for (; i < menuItems.Count; i++)
        {
            if (menuItems[i].Key == 'x')
                lines.Add("");
            lines.Add(FormatMenuLine(t, menuItems[i].Text, menuItems[i].Key, leftColWidth));
            if (menuItems[i].BlankLineAfter)
                lines.Add("");
        }

        return lines;
    }

    private static bool HasExit(Room room, char dir) =>
        room.Exits?.ContainsKey(dir.ToString()) == true;

    /// <summary>Horizontal wall; optional centered doorway — north uses <c>┘ └</c>, south <c>┐ ┌</c> (see README).</summary>
    private static string BuildHorizontalWall(
        char leftCorner,
        char rightCorner,
        int innerWidth,
        bool hasNorthSouthDoor)
    {
        if (!hasNorthSouthDoor || innerWidth < 3)
            return leftCorner + new string('─', innerWidth) + rightCorner;

        int dashTotal = innerWidth - 3;
        int leftDashes = dashTotal / 2;
        int rightDashes = dashTotal - leftDashes;
        bool northDoor = leftCorner == '┌' && rightCorner == '┐';
        string gap = northDoor ? "┘ └" : "┐ ┌";
        return leftCorner
               + new string('─', leftDashes)
               + gap
               + new string('─', rightDashes)
               + rightCorner;
    }

    /// <summary>Inner rows: │ walls; west <c>┘/┐</c>, east <c>└/┌</c> jambs with an open middle row (see README).</summary>
    private static string BuildSideWallLine(
        string paddedBody,
        int inner,
        bool openWest,
        bool openEast,
        int innerRowIndex)
    {
        char left = openWest
            ? innerRowIndex switch
            {
                0 => '┘',
                1 => ' ',
                2 => '┐',
                _ => '│',
            }
            : '│';
        char right = openEast
            ? innerRowIndex switch
            {
                0 => '└',
                1 => ' ',
                2 => '┌',
                _ => '│',
            }
            : '│';
        return left + paddedBody + right;
    }

    private static string PadInner(string content, int innerWidth)
    {
        if (content.Length > innerWidth)
            return content[..innerWidth];
        int pad = innerWidth - content.Length;
        int left = pad / 2;
        return new string(' ', left) + content + new string(' ', pad - left);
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
        bool isCurrentRoom = false)
    {
        int inner = outerWidth - 2;

        bool n = HasExit(room, 'n');
        bool e = HasExit(room, 'e');
        bool s = HasExit(room, 's');
        bool w = HasExit(room, 'w');

        var titleLines = WrapText(room.Name, Math.Max(1, inner));
        if (titleLines.Count > 3)
        {
            titleLines = titleLines.Take(3).ToList();
            titleLines[2] = Truncate(titleLines[2], Math.Max(1, inner));
        }

        for (int i = 0; i < titleLines.Count; i++)
            titleLines[i] = Truncate(titleLines[i], Math.Max(1, inner));

        string top = BuildHorizontalWall('┌', '┐', inner, hasNorthSouthDoor: n);
        string bottom = BuildHorizontalWall('└', '┘', inner, hasNorthSouthDoor: s);

        string blankInner = new string(' ', inner);
        var innerRows = new List<string>(capacity: 3);

        int titleCount = Math.Clamp(titleLines.Count, 1, 3);
        int startRow = (3 - titleCount + 1) / 2;
        int titleLineIndex = 0;
        for (int r = 0; r < 3; r++)
        {
            bool isTitleRow = r >= startRow && r < startRow + titleCount;
            string body = isTitleRow
                ? PadInner(titleLines[titleLineIndex++], inner)
                : blankInner;

            innerRows.Add(BuildSideWallLine(body, inner, w, e, innerRowIndex: r));
        }

        var plain = new[]
        {
            top,
            innerRows[0],
            innerRows[1],
            innerRows[2],
            bottom,
        };

        int tier = EncounterDifficulty.Of(room);
        return plain.Select(line => t.RoomThreat(line, tier, isCurrentRoom)).ToArray();
    }

    /// <summary>
    /// Colors one east/west slide window. <paramref name="combinedPlain"/> is leaving, one hall column, then arriving when <paramref name="east"/>; otherwise arriving, hall, leaving.
    /// Each room keeps its own threat color. The hall column stays a border.
    /// </summary>
    public static string ColorEastWestSlideWindow(
        ITerminal t,
        string combinedPlain,
        int offset,
        int panelWidth,
        bool east,
        int leavingTier,
        int arrivingTier)
    {
        int hallAt = panelWidth;
        int end = offset + panelWidth;
        var colored = new StringBuilder();
        int i = offset;
        while (i < end)
        {
            int regionEnd = end;
            if (i < hallAt)
                regionEnd = hallAt;
            if (i == hallAt)
                regionEnd = hallAt + 1;

            int sliceEnd = Math.Min(end, regionEnd);
            string slice = combinedPlain.Substring(i, sliceEnd - i);
            colored.Append(PaintEastWestSlice(t, slice, i, hallAt, east, leavingTier, arrivingTier));
            i = sliceEnd;
        }

        return colored.ToString();
    }

    private static string PaintEastWestSlice(
        ITerminal t,
        string slice,
        int index,
        int hallAt,
        bool east,
        int leavingTier,
        int arrivingTier)
    {
        if (index == hallAt)
            return t.Border(slice);

        bool onLeavingSide = east ? index < hallAt : index > hallAt;
        int tier = onLeavingSide ? leavingTier : arrivingTier;
        return t.RoomThreat(slice, tier, emphasize: true);
    }

    public static string[] BuildCompassPanel(ITerminal t, Room room, int outerWidth)
    {
        bool n = HasExit(room, 'n');
        bool e = HasExit(room, 'e');
        bool s = HasExit(room, 's');
        bool w = HasExit(room, 'w');

        // Closed exits keep the "(X)" footprint so letters don't shift with availability.
        string DirLetter(bool open, char letter) =>
            open ? t.MenuParenKey(letter) : " " + t.Muted(letter.ToString()) + " ";

        string rowN = CenterVisual(t, DirLetter(n, 'W'), outerWidth);
        string rowS = CenterVisual(t, DirLetter(s, 'S'), outerWidth);
        string pipe = CenterVisual(t, t.Muted("|"), outerWidth);
        string rowWe = CenterVisual(
            t,
            DirLetter(w, 'A') + t.Muted(" -   - ") + DirLetter(e, 'D'),
            outerWidth);

        return new[] { rowN, pipe, rowWe, pipe, rowS };
    }

    /// <summary>Lines in <see cref="BuildRoomPanel"/>.</summary>
    public const int RoomPanelRows = 5;

    /// <summary>Lines in <see cref="BuildCompassPanel"/>.</summary>
    public const int CompassRows = 5;

    /// <summary>
    /// Body rows for the adventure view: room and compass at the top of the right column,
    /// mini-map on the bottom row of that column, left text allowed to run longer.
    /// </summary>
    public static int MainViewBodyHeight(int leftLineCount, bool showCompass, int mapRows)
    {
        int right = MainViewRightPanelTopOffset + RoomPanelRows;
        if (showCompass)
            right += 2 + CompassRows;
        if (mapRows > 0)
            right += 1 + mapRows;
        return Math.Max(leftLineCount, right);
    }

    /// <summary>
    /// Right column for the adventure view. The room box and compass stay under the title gap.
    /// The mini-map is anchored to the last rows so it sits in the bottom-right of the screen.
    /// </summary>
    public static string[] BuildMainViewRightLines(
        ITerminal t,
        Room room,
        IReadOnlyList<Room> allRooms,
        int outerWidth,
        int leftLineCount,
        bool showCompass)
    {
        string[] roomLines = BuildRoomPanel(t, room, outerWidth, isCurrentRoom: true);
        string[] compassLines = showCompass ? BuildCompassPanel(t, room, outerWidth) : [];
        string[] mapLines = MiniMap.Build(t, allRooms, room, outerWidth);
        int body = MainViewBodyHeight(leftLineCount, showCompass, mapLines.Length);
        string blank = new string(' ', Math.Max(0, outerWidth));
        var lines = new string[Math.Max(1, body)];
        for (int i = 0; i < lines.Length; i++)
            lines[i] = blank;

        CopyLines(lines, MainViewRightPanelTopOffset, roomLines);
        int belowRoom = MainViewRightPanelTopOffset + roomLines.Length;
        if (showCompass)
            CopyLines(lines, belowRoom + 2, compassLines);
        if (mapLines.Length > 0)
        {
            int mapTop = lines.Length - mapLines.Length;
            int occupied = belowRoom;
            if (showCompass)
                occupied += 2 + compassLines.Length;
            if (mapTop < occupied)
                mapTop = occupied;
            CopyLines(lines, mapTop, mapLines);
        }

        return lines;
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

    /// <summary>Room art, two blank rows, then the compass (see README).</summary>
    public static string[] BuildMainViewRightPanel(
        ITerminal t,
        Room room,
        int outerWidth,
        bool isCurrentRoom = true)
    {
        string[] roomLines = BuildRoomPanel(t, room, outerWidth, isCurrentRoom);
        string[] compassLines = BuildCompassPanel(t, room, outerWidth);
        string blankRow = new string(' ', outerWidth);
        var combined = new string[roomLines.Length + 2 + compassLines.Length];
        int c = 0;
        for (int i = 0; i < roomLines.Length; i++)
            combined[c++] = roomLines[i];
        combined[c++] = blankRow;
        combined[c++] = blankRow;
        for (int i = 0; i < compassLines.Length; i++)
            combined[c++] = compassLines[i];
        return combined;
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
    /// Pads or trims inner portrait rows to <see cref="PortraitCardInnerLineCount"/> (center vertical padding;
    /// if too tall, drops lines from the middle inward until it fits).
    /// </summary>
    public static string[] FitPortraitCardInnerLines(ITerminal t, IReadOnlyList<string> lines, int innerWidth)
    {
        int target = PortraitCardInnerLineCount;
        string blankRow = CenterVisual(t, "", innerWidth);
        if (lines.Count == target)
            return lines.ToArray();

        if (lines.Count < target)
        {
            int pad = target - lines.Count;
            int topPad = pad / 2;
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
        int equippedArmorRating)
    {
        int leftColWidth = LeftColumnWidth;
        int panelOuter = MapPanelOuterWidth;
        int screenWidth = ScreenWidth;

        string titleBarFirst = BuildTitleBarFirstRow(t, "== Adventure Game ==", state, screenWidth, equippedArmorRating);
        string titleBarSecond = BuildTitleBarSecondRow(t, state, screenWidth, equippedArmorRating);
        var leftLines = BuildMainViewLeftPanelLines(t, state, menuItems, leftColWidth);

        bool showCompass = menuItems.Count > 0;
        string[] right = BuildMainViewRightLines(
            t,
            state.CurrentRoom,
            allRooms,
            panelOuter,
            leftLines.Count,
            showCompass);

        buffer.DrawText(0, 0, titleBarFirst);
        buffer.DrawText(0, 1, titleBarSecond);

        if (CanUseWideLayout(console, screenWidth))
        {
            int H = right.Length;
            DrawTwoColumnRegion(
                t,
                buffer,
                startY: 2,
                leftColWidth,
                Gap,
                panelOuter,
                screenWidth,
                leftLines,
                right,
                rightPanelTopOffset: 0);
            buffer.DrawText(0, 2 + H, new string(' ', screenWidth));
            return;
        }

        DrawStackedTwoColumnFallback(buffer, 2, leftLines, right, rightPanelTopOffset: 0);
        buffer.DrawText(0, 2 + leftLines.Count + right.Length, "");
    }
}
