using System.Text;
using Tav.Models;
using Tav.Store;

namespace Tav;

public interface IApp
{
    void Run();
}

public class App(
    GameState state,
    IRoomStore roomStore,
    IMonsterStore monsterStore,
    IManipulativeStore manipulativeStore,
    IManipulativeUtil manipulativeDescriber,
    IMonsterImageStore monsterImageStore,
    IManipulativeImageStore manipulativeImageStore,
    IGameSave gameSave,
    ITerminal terminal,
    IConsoleWrapper console) : IApp
{
    private readonly Random _random = new();

    public void Run()
    {
        var rooms = roomStore.LoadAll();
        var roomsById = rooms.ToDictionary(r => r.Id.ToLowerInvariant());
        var monsters = monsterStore.LoadAll();
        var monstersById = monsters.ToDictionary(m => m.Id.ToLowerInvariant());
        bool snapshotExitAfterFirstFrame = string.Equals(
            Environment.GetEnvironmentVariable("TAV_SNAPSHOT"),
            "1",
            StringComparison.Ordinal);

        if (snapshotExitAfterFirstFrame)
        {
            PlayAdventure(rooms, roomsById, monstersById, snapshotExitAfterFirstFrame: true);
            return;
        }

        string? editFile = Environment.GetEnvironmentVariable("TAV_EDIT");
        if (!string.IsNullOrWhiteSpace(editFile))
            new AnsiEditor(terminal, console).Run(editFile);

        while (true)
        {
            if (!ShowStartScreen())
                return;

            PlayAdventure(rooms, roomsById, monstersById, snapshotExitAfterFirstFrame: false);
            gameSave.Write(state);
            state.ShouldExit = false;
        }
    }

    private void PlayAdventure(
        IReadOnlyList<Room> rooms,
        IReadOnlyDictionary<string, Room> roomsById,
        IReadOnlyDictionary<string, Monster> monstersById,
        bool snapshotExitAfterFirstFrame)
    {
        while (!state.ShouldExit)
        {
            var menuItems = BuildMenuItems(monstersById, state, () => state.ShouldExit = true);

            PrintScreen(state, menuItems, rooms);
            state.EntranceNotice = null;

            if (snapshotExitAfterFirstFrame)
            {
                state.ShouldExit = true;
                console.FlushOutput();
                break;
            }

            var key = ReadCommandKey();
            if (TryParseCompassMovement(key, out char compassExit) &&
                TryNavigateCompass(compassExit, roomsById, rooms, state, monstersById))
            {
                if (state.VictoryPending)
                    EndInVictory();
                gameSave.Write(state);
                continue;
            }

            char normalized = char.ToLowerInvariant(key.KeyChar);
            if (normalized == '\0' || char.IsWhiteSpace(normalized))
                continue;

            menuItems.FirstOrDefault(m => m.Key == normalized)?.Action.Invoke();
            if (state.VictoryPending)
                EndInVictory();

            gameSave.Write(state);
        }
    }

    private bool ShowStartScreen()
    {
        int selected = gameSave.Exists ? 0 : 1;
        while (true)
        {
            bool canContinue = gameSave.Exists;
            if (!canContinue && selected == 0)
                selected = 1;

            DrawStartScreen(canContinue, selected);
            StartMenuInput input = ReadStartChoice(canContinue, selected);
            selected = input.Selected;
            StartChoice choice = input.Choice;
            if (choice == StartChoice.None)
                continue;
            if (choice == StartChoice.Quit)
                return false;

            if (choice == StartChoice.Continue)
            {
                if (gameSave.TryRead(state))
                    return true;

                continue;
            }

            if (choice == StartChoice.NewGame)
            {
                GameSave.StartNew(state, roomStore, manipulativeStore);
                gameSave.Write(state);
                return true;
            }
        }
    }

    private void DrawStartScreen(bool canContinue, int selected)
    {
        int width = AdventureLayout.ScreenWidth;
        var buffer = ScreenBuffer.ForGameLayout(AdventureLayout.ScreenRows, terminal, console, width);
        List<string> art = EmbeddedImgTxtResource.ReadLines("title").ToList();
        int firstArt = 0;
        while (firstArt < art.Count && terminal.StripAnsi(art[firstArt]).Trim().Length == 0)
            firstArt++;
        int lastArt = art.Count - 1;
        while (lastArt >= firstArt && terminal.StripAnsi(art[lastArt]).Trim().Length == 0)
            lastArt--;

        // One origin for the whole picture. Center the drawn glyphs, not the leading spaces in the file.
        int inkLeft = int.MaxValue;
        int inkRight = -1;
        for (int row = firstArt; row <= lastArt; row++)
        {
            string plain = terminal.StripAnsi(art[row]);
            for (int col = 0; col < plain.Length; col++)
            {
                if (plain[col] == ' ')
                    continue;
                if (col < inkLeft)
                    inkLeft = col;
                if (col > inkRight)
                    inkRight = col;
            }
        }

        int artLeft = 0;
        if (inkRight >= inkLeft)
        {
            int inkWidth = inkRight - inkLeft + 1;
            artLeft = (width - inkWidth) / 2 - inkLeft;
        }

        int artRows = lastArt >= firstArt ? lastArt - firstArt + 1 : 0;
        // Art, a blank, the title, a blank, and the three menu rows, centered on the screen.
        int blockRows = artRows + 6;
        int artTop = Math.Max(0, (AdventureLayout.ScreenRows - blockRows) / 2);
        for (int i = firstArt; i <= lastArt && artTop + (i - firstArt) < AdventureLayout.ScreenRows; i++)
        {
            string line = terminal.UseAnsi ? art[i] : terminal.StripAnsi(art[i]);
            if (terminal.UseAnsi)
                line = AdventureLayout.TitleArtMark + line;
            buffer.DrawText(artLeft, artTop + (i - firstArt), line);
        }

        int menuRow = artTop + artRows + 1;
        buffer.DrawText(0, menuRow, AdventureLayout.CenterVisual(terminal, terminal.Title("Ashen Keep"), width));
        menuRow += 2;
        string continueLine = canContinue
            ? AdventureLayout.FormatMenuLine(terminal, "(C)ontinue", 'c', width)
            : terminal.Muted("(C)ontinue");
        string newLine = AdventureLayout.FormatMenuLine(terminal, "(N)ew game", 'n', width);
        string quitLine = AdventureLayout.FormatMenuLine(terminal, "e(X)it", 'x', width);
        string[] options = [continueLine, newLine, quitLine];
        int menuWidth = 2;
        foreach (string option in options)
            menuWidth = Math.Max(menuWidth, 2 + terminal.VisibleLength(option));
        int menuLeft = Math.Max(0, (width - menuWidth) / 2);
        for (int i = 0; i < options.Length; i++)
        {
            string cursor = i == selected ? terminal.Accent("> ") : "  ";
            buffer.DrawText(menuLeft, menuRow, cursor + options[i]);
            menuRow++;
        }

        buffer.RenderToConsole();
    }

    private enum StartChoice
    {
        None,
        Continue,
        NewGame,
        Quit,
    }

    private class StartMenuInput
    {
        public StartChoice Choice { get; init; }
        public int Selected { get; init; }

        public static StartMenuInput Pick(StartChoice choice, int selected) => new()
        {
            Choice = choice,
            Selected = selected,
        };
    }

    private StartMenuInput ReadStartChoice(bool canContinue, int selected)
    {
        if (console.IsInputRedirected)
        {
            while (true)
            {
                var line = console.ReadLine();
                if (line is null)
                    return StartMenuInput.Pick(StartChoice.Quit, selected);

                string t = line.Trim().ToLowerInvariant();
                if (t.Length == 0)
                    continue;
                if (t is "esc" or "escape" or "x" or "exit")
                    return StartMenuInput.Pick(StartChoice.Quit, selected);
                if (canContinue && t is "c" or "continue")
                    return StartMenuInput.Pick(StartChoice.Continue, selected);
                if (t is "n" or "new" or "new game")
                    return StartMenuInput.Pick(StartChoice.NewGame, selected);
                if (t is "up")
                    return StartMenuInput.Pick(StartChoice.None, MoveStartSelection(selected, -1, canContinue));
                if (t is "down")
                    return StartMenuInput.Pick(StartChoice.None, MoveStartSelection(selected, 1, canContinue));
                if (t is "enter" or "confirm")
                    return StartMenuInput.Pick(ChoiceForStartSelection(selected, canContinue), selected);
            }
        }

        while (true)
        {
            var key = console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape || key.KeyChar == '\u001b')
                return StartMenuInput.Pick(StartChoice.Quit, selected);

            if (key.Key == ConsoleKey.UpArrow)
                return StartMenuInput.Pick(StartChoice.None, MoveStartSelection(selected, -1, canContinue));

            if (key.Key == ConsoleKey.DownArrow)
                return StartMenuInput.Pick(StartChoice.None, MoveStartSelection(selected, 1, canContinue));

            if (key.Key == ConsoleKey.Enter)
                return StartMenuInput.Pick(ChoiceForStartSelection(selected, canContinue), selected);

            char c = char.ToLowerInvariant(key.KeyChar);
            if (canContinue && c == 'c')
                return StartMenuInput.Pick(StartChoice.Continue, selected);
            if (c == 'n')
                return StartMenuInput.Pick(StartChoice.NewGame, selected);
            if (c == 'x')
                return StartMenuInput.Pick(StartChoice.Quit, selected);
        }
    }

    private static int MoveStartSelection(int selected, int delta, bool canContinue)
    {
        int next = selected;
        for (int i = 0; i < 3; i++)
        {
            next = (next + delta + 3) % 3;
            if (canContinue || next != 0)
                return next;
        }

        return selected;
    }

    private static StartChoice ChoiceForStartSelection(int selected, bool canContinue)
    {
        if (selected == 0 && canContinue)
            return StartChoice.Continue;
        if (selected == 1)
            return StartChoice.NewGame;
        if (selected == 2)
            return StartChoice.Quit;
        return StartChoice.None;
    }

    private void ClearConsole()
    {
        if (console.IsOutputRedirected)
            return;

        console.Write("\u001b[H\u001b[2J");
        if (terminal.UseAnsi)
            console.Write(terminal.Reset);
        console.FlushOutput();
    }

    /// <summary>
    /// Full-width title bar plus blank line(s) plus wide or stacked two-column body (same rules as legacy
    /// <c>WriteFullWidthTitleBar</c> + <c>WriteTextAndRightImagePanel</c>).
    /// </summary>
    private void PresentTitleAndTwoColumnPanel(
        string title,
        GameState state,
        IReadOnlyList<string> leftLines,
        IReadOnlyList<string> portraitLines,
        int rightPanelTopOffset,
        int blankLinesAfterTitle,
        bool trailingBlankLine,
        double portraitShiftColumns = 0)
    {
        int panelOuter = AdventureLayout.PortraitCardOuterWidth;
        string[] panel = portraitLines.Count > 0
            ? AdventureLayout.BuildPortraitPanelCells(terminal, portraitLines, panelOuter)
            : [];

        bool wide = !console.IsOutputRedirected
                     && AdventureLayout.CanUseWideLayout(console, AdventureLayout.ScreenWidth);
        int leftColWidth = AdventureLayout.LeftColumnWidth;
        int screenWidth = AdventureLayout.ScreenWidth;
        int arm = EquippedArmorRating(state);

        int bodyRows;
        if (wide)
        {
            int imageH = panel.Length;
            int leftCount = leftLines.Count;
            bodyRows = Math.Max(leftCount, rightPanelTopOffset + imageH);
        }
        else
            bodyRows = AdventureLayout.CountStackedContentRows(leftLines.Count, panel.Length, rightPanelTopOffset);

        int rowCount = 1 + blankLinesAfterTitle + bodyRows + (trailingBlankLine ? 1 : 0);
        int titleWidth = terminal.VisibleLength(
            AdventureLayout.BuildTitleBarFirstRow(terminal, title, state, screenWidth, arm));
        var buffer = ScreenBuffer.ForGameLayout(rowCount, terminal, console, Math.Max(screenWidth, titleWidth));
        buffer.DrawText(0, 0, AdventureLayout.BuildTitleBarFirstRow(terminal, title, state, screenWidth, arm));
        buffer.DrawText(0, 1, AdventureLayout.BuildTitleBarSecondRow(terminal, state, screenWidth, arm));
        for (int b = 1; b < blankLinesAfterTitle; b++)
            buffer.DrawText(0, 1 + b, "");

        int bodyY = 1 + blankLinesAfterTitle;
        if (wide)
        {
            AdventureLayout.DrawTwoColumnRegion(
                terminal,
                buffer,
                bodyY,
                leftColWidth,
                AdventureLayout.Gap,
                panelOuter,
                screenWidth,
                leftLines,
                panel,
                rightPanelTopOffset);
        }
        else
            AdventureLayout.DrawStackedTwoColumnFallback(buffer, bodyY, leftLines, panel, rightPanelTopOffset);

        if (trailingBlankLine)
            buffer.DrawText(0, bodyY + bodyRows, "");

        PortraitNudge? nudge = null;
        if (wide && panel.Length > 0 && Math.Abs(portraitShiftColumns) > 0.001)
        {
            nudge = new PortraitNudge
            {
                Row = bodyY + rightPanelTopOffset,
                RowCount = panel.Length,
                Column = AdventureLayout.RightPanelStartX,
                ColumnCount = panelOuter,
                OffsetColumns = portraitShiftColumns,
            };
        }

        buffer.RenderToConsole(nudge: nudge);
    }

    private void PrintScreen(GameState state, IReadOnlyList<MenuItem> menuItems, IReadOnlyList<Room> rooms)
    {
        int equipped = EquippedArmorRating(state);
        var menuLines = AdventureLayout.BuildMainViewLeftPanelLines(
            terminal, state, menuItems, AdventureLayout.MapPanelOuterWidth);
        int mapRows = MiniMap.RowCount(rooms);
        int body = AdventureLayout.MainViewBodyHeight(menuLines.Count, mapRows);

        int rowCount;
        if (AdventureLayout.CanUseWideLayout(console, AdventureLayout.ScreenWidth))
            rowCount = 1 + AdventureLayout.AdventureBodyStartRow + body;
        else
            rowCount = 1 + AdventureLayout.AdventureBodyStartRow + menuLines.Count + body;

        int titleWidth = terminal.VisibleLength(
            AdventureLayout.BuildAdventureTitleRow(
                terminal, state, AdventureLayout.ScreenWidth, equipped));
        var buffer = ScreenBuffer.ForGameLayout(
            rowCount, terminal, console, Math.Max(AdventureLayout.ScreenWidth, titleWidth));
        if (string.IsNullOrEmpty(state.EntranceNotice) || console.IsOutputRedirected)
        {
            DrawAdventureFrame(buffer, state, rooms, menuItems, equipped, noticeBrightnessMilli: 1000);
            return;
        }

        const int frames = 17;
        for (int f = 0; f < frames; f++)
        {
            double t = f / (double)(frames - 1);
            DrawAdventureFrame(
                buffer,
                state,
                rooms,
                menuItems,
                equipped,
                AdventureLayout.LockedDoorNoticeBrightness(t));
            if (f + 1 < frames)
                Thread.Sleep(48);
        }
    }

    private void DrawAdventureFrame(
        ScreenBuffer buffer,
        GameState state,
        IReadOnlyList<Room> rooms,
        IReadOnlyList<MenuItem> menuItems,
        int equipped,
        int noticeBrightnessMilli)
    {
        AdventureLayout.DrawInto(
            terminal,
            console,
            buffer,
            state,
            rooms,
            menuItems,
            equipped,
            noticeBrightnessMilli);
        ScaledPicture? roomPicture = AdventureLayout.BuildRoomPicture(terminal, state.CurrentRoom);
        buffer.RenderToConsole(roomPicture is null ? null : [roomPicture]);
    }

    private void PauseForContinue()
    {
        if (console.IsInputRedirected)
        {
            console.WriteLine("(press Enter to continue)");
            _ = console.ReadLine();
            return;
        }

        console.WriteLine("Press any key to continue...");
        console.ReadKey(intercept: true);
    }

    private void PrintVictoryScreen(GameState state)
    {
        var left = new List<string>
        {
            terminal.Ok("The Ashen Baron falls, and the circlet rings on the marble."),
            terminal.Ok(
                "The candles along the walls go out one by one, as if the hall had been holding its breath."),
            "",
            terminal.Muted(
                "He looks at you without anger. The fire is over, and he is grateful the curse can finally end."),
            terminal.Muted(
                "Whatever kept this keep standing has let go."),
        };

        int ar = EquippedArmorRating(state);
        int hb = EquippedHelmetSlotAttackBonus(state);
        if (ar > 0 || hb != 0)
        {
            left.Add("");
            var parts = new List<string>();
            if (ar > 0)
                parts.Add($"Armor {ar}");
            if (hb != 0)
            {
                string sign = hb > 0 ? "+" : "";
                parts.Add($"attack (helmet) {sign}{hb}");
            }

            left.Add(terminal.Muted(string.Join(" · ", parts) + " — regalia and reach."));
        }

        left.Add("");
        left.Add(
            terminal.Muted(
                $"Level {PlayerLeveling.GetLevelFromTotalExperience(state.Experience)}, HP {state.HitPoints}/{state.MaxHitPoints}, gold {state.Gold}, XP {state.Experience}."));
        left.Add("");
        left.Add(AdventureLayout.FormatMenuLine(
            terminal,
            "(C)ontinue the adventure",
            'c',
            AdventureLayout.LeftColumnWidth));
        left.Add(AdventureLayout.FormatMenuLine(
            terminal,
            "(Q)uit",
            'q',
            AdventureLayout.LeftColumnWidth));

        Monster? baron = monsterStore.LoadAll()
            .FirstOrDefault(m => ThroneDoor.IsAshBaron(m));
        List<string> portrait = [];
        if (baron is not null)
        {
            int artRows = monsterImageStore.Lines(baron.Id).Count();
            portrait.AddRange(FightMonsterPortraitPanelBuilder.Build(
                terminal,
                monsterImageStore,
                0,
                baron,
                deathCrossPortraitArtRows: artRows));
        }

        PresentTitleAndTwoColumnPanel(
            "== Victory ==",
            state,
            left,
            portrait,
            rightPanelTopOffset: 1,
            blankLinesAfterTitle: 1,
            trailingBlankLine: true);
    }

    /// <summary>Word-wraps one description line to the adventure left column width (plain-word wrap; re-applies muted style).</summary>
    private List<string> WrapInventoryDescriptionLineToColumn(string line, int columnWidth)
    {
        if (terminal.VisibleLength(line) <= columnWidth)
            return [line];

        string plain = terminal.StripAnsi(line);
        return AdventureLayout.WrapText(plain, columnWidth).Select(terminal.Muted).ToList();
    }

    /// <summary>
    /// Scrolls from the leaving room's viewport to the arriving room's.
    /// Neighbor slivers travel with the room they belong to. The first and last frames match the settled view.
    /// Left column uses description only (no menu), matching that layout.
    /// </summary>
    private void AnimateRoomSlide(
        string[] oldPanel,
        string[] newPanel,
        Room leavingRoom,
        GameState afterNavigate,
        char direction,
        IReadOnlyList<Room> allRooms,
        IReadOnlyList<MenuItem> menuItems,
        int bodyHeight)
    {
        if (console.IsOutputRedirected)
            return;

        int leftColWidth = AdventureLayout.MainRoomOuterWidth;
        int panelOuter = AdventureLayout.AdventureRightColumnWidth;
        int screenWidth = AdventureLayout.ScreenWidth;

        if (!AdventureLayout.CanUseWideLayout(console, screenWidth))
            return;

        var menuLines = AdventureLayout.BuildMainViewLeftPanelLines(terminal, afterNavigate, menuItems, AdventureLayout.MapPanelOuterWidth);
        var commonLines = AdventureLayout.BuildMainViewCommonMenuLines(terminal, menuItems, leftColWidth);
        int panelRows = oldPanel.Length;
        const int leftPanelTopOffset = AdventureLayout.MainViewRightColumnLeadRows;
        int mapRows = MiniMap.RowCount(allRooms);
        string[] map = new string[mapRows];
        int H = Math.Max(bodyHeight, leftPanelTopOffset + panelRows);
        int mapTop = H - mapRows;
        string[] placedLeft = AdventureLayout.BuildMainViewLeftLines(
            terminal,
            afterNavigate.CurrentRoom,
            allRooms,
            commonLines,
            leftColWidth,
            afterNavigate.ThroneRoomOpen);

        string titleBarFirst = AdventureLayout.BuildAdventureTitleRow(
            terminal,
            afterNavigate,
            screenWidth,
            EquippedArmorRating(afterNavigate));
        string blankRight = new string(' ', panelOuter);
        int bodyStart = AdventureLayout.AdventureBodyStartRow;

        string RightWithMap(int r)
        {
            if (r >= mapTop && r < mapTop + map.Length)
            {
                string line = AdventureLayout.PlaceAdventureRightLine(terminal, map[r - mapTop], panelOuter);
                if (r == mapTop && terminal.UseAnsi)
                    return AdventureLayout.GridSnapMark + line;
                return line;
            }

            int option = r - AdventureLayout.MainViewRightColumnLeadRows;
            if (option >= 0 && option < menuLines.Count && r < mapTop)
                return AdventureLayout.PlaceAdventureRightLine(terminal, menuLines[option], panelOuter);

            return blankRight;
        }

        int rowCount = 1 + bodyStart + H;
        const int frames = 16;
        bool stair = leavingRoom.Level != afterNavigate.CurrentRoom.Level;
        bool goingDown = afterNavigate.CurrentRoom.Level < leavingRoom.Level;
        bool northSouth = direction is not 'e' and not 'w';
        int frameDelayMs = stair ? 22 : northSouth ? 14 : 18;
        int travelSteps = AdventureLayout.RoomTravelSteps(direction, leftColWidth, oldPanel.Length);

        for (int f = 0; f < frames; f++)
        {
            double t = frames <= 1 ? 1 : f / (double)(frames - 1);
            var buffer = ScreenBuffer.ForGameLayout(
                rowCount, terminal, console, Math.Max(screenWidth, terminal.VisibleLength(titleBarFirst)));
            buffer.DrawText(0, 0, titleBarFirst);

            RoomTravelMotion roomMotion = stair
                ? AdventureLayout.BuildStairTravelMotion(oldPanel, newPanel, t, goingDown)
                : console.SupportsSubCellScroll
                    ? AdventureLayout.BuildRoomTravelMotion(oldPanel, newPanel, direction, t, leftColWidth)
                    : new RoomTravelMotion
                    {
                        Lines = AdventureLayout.BuildRoomTravelFrame(
                            oldPanel,
                            newPanel,
                            direction,
                            (int)Math.Round(t * travelSteps),
                            leftColWidth),
                    };
            MiniMapTravel travel = MiniMap.BuildTravel(
                terminal,
                allRooms,
                leavingRoom,
                afterNavigate.CurrentRoom,
                t,
                AdventureLayout.MapPanelOuterWidth);
            map = travel.Lines;
            string[] frame = roomMotion.Lines;
            string[] leftFrame = placedLeft.ToArray();
            for (int i = 0; i < frame.Length; i++)
            {
                int y = leftPanelTopOffset + i;
                if (y >= 0 && y < leftFrame.Length)
                    leftFrame[y] = AdventureLayout.PadRightVisual(terminal, frame[i], leftColWidth);
            }

            for (int r = 0; r < H; r++)
            {
                string left = r < leftFrame.Length ? leftFrame[r] : "";
                string right = RightWithMap(r);

                AdventureLayout.DrawWideCompositeRow(
                    terminal,
                    buffer,
                    bodyStart + r,
                    left,
                    right,
                    leftColWidth,
                    AdventureLayout.Gap,
                    panelOuter,
                    screenWidth);
            }

            buffer.DrawText(0, bodyStart + H, new string(' ', screenWidth));
            ApplyMiniMapScroll(buffer, travel, mapTop);
            ApplyRoomScroll(buffer, roomMotion, panelRows);
            buffer.RenderToConsole(TravelRoomPictures(
                leavingRoom,
                afterNavigate.CurrentRoom,
                direction,
                t,
                leftColWidth,
                panelRows,
                stair));
            if (f + 1 < frames)
                Thread.Sleep(frameDelayMs);
        }

        ClearSmoothScroll();
    }

    /// <summary>Leaving and arriving room pictures, shifted with the walk or faded on a stair.</summary>
    private List<ScaledPicture> TravelRoomPictures(
        Room leavingRoom,
        Room arrivingRoom,
        char direction,
        double progress,
        int outerWidth,
        int viewportRows,
        bool stair)
    {
        var pictures = new List<ScaledPicture>(2);
        AddTravelPicture(pictures, leavingRoom, direction, progress, outerWidth, viewportRows, arriving: false, stair);
        AddTravelPicture(pictures, arrivingRoom, direction, progress, outerWidth, viewportRows, arriving: true, stair);
        return pictures;
    }

    private void AddTravelPicture(
        List<ScaledPicture> pictures,
        Room room,
        char direction,
        double progress,
        int outerWidth,
        int viewportRows,
        bool arriving,
        bool stair)
    {
        double offsetColumns = 0;
        double offsetRows = 0;
        double opacity = 1;
        if (stair)
            opacity = arriving ? progress : 1 - progress;
        else
        {
            AdventureLayout.RoomPictureTravelShift(
                direction,
                progress,
                outerWidth,
                viewportRows,
                arriving,
                out offsetColumns,
                out offsetRows);
        }

        ScaledPicture? picture = AdventureLayout.BuildRoomPicture(
            terminal,
            room,
            offsetColumns,
            offsetRows,
            opacity);
        if (picture is not null)
            pictures.Add(picture);
    }

    /// <summary>Glides the room card inside the wide column by the sub-cell remainder of the walk.</summary>
    private void ApplyRoomScroll(
        ScreenBuffer buffer,
        RoomTravelMotion motion,
        int panelRows,
        string restoreOverflowLine = "")
    {
        bool fading = motion.Fade > 1e-8 && motion.FadeLines.Length > 0;
        if (!console.SupportsSubCellScroll || (motion.OffsetRows <= 0 && motion.OffsetColumns <= 0 && !fading))
        {
            console.SetSecondarySmoothScrollRegion(0, 0, 0, 0, 0, 0);
            return;
        }

        int panelX = 0;
        int screenTop = AdventureLayout.AdventureBodyStartRow + AdventureLayout.MainViewRightColumnLeadRows;
        string overflow = motion.OffsetRows > 0 ? motion.OverflowRow : "";
        string restore = motion.OffsetRows > 0 ? restoreOverflowLine : "";

        if (motion.OffsetColumns > 0)
        {
            int x = panelX + AdventureLayout.MainRoomOuterWidth;
            int rows = Math.Min(panelRows, motion.OverflowColumn.Length);
            for (int i = 0; i < rows; i++)
            {
                if (motion.OverflowColumn[i].Length == 0)
                    continue;
                buffer.DrawText(x, screenTop + i, motion.OverflowColumn[i]);
            }
        }

        console.SetSecondarySmoothScrollRegion(
            screenTop,
            panelRows,
            motion.OffsetRows,
            panelX,
            AdventureLayout.MainRoomOuterWidth,
            motion.OffsetColumns,
            restore,
            overflow,
            motion.Fade,
            fading ? motion.FadeLines : null,
            motion.FadeShrinks);
    }

    private void ClearSmoothScroll()
    {
        console.SetSmoothScrollRegion(0, 0, 0, 0, 0, 0);
        console.SetSecondarySmoothScrollRegion(0, 0, 0, 0, 0, 0);
    }

    /// <summary>Slides the mini-map inside its frame by the sub-cell remainder of the hall crossing. A stair fades the two floors instead.</summary>
    private void ApplyMiniMapScroll(ScreenBuffer buffer, MiniMapTravel travel, int mapTop)
    {
        if (console.SupportsSubCellScroll && travel.Fade > 1e-8 && travel.FadeLines.Length > 0 && travel.Lines.Length > 0)
        {
            int screenTop = AdventureLayout.AdventureBodyStartRow + mapTop;
            console.SetSmoothScrollRegion(
                screenTop,
                travel.Lines.Length,
                0,
                AdventureLayout.RightPanelStartX + AdventureLayout.AdventureRightColumnIndent,
                AdventureLayout.MapPanelOuterWidth,
                0,
                fade: travel.Fade,
                fadeLines: MapFadeLines(travel.FadeLines, travel.Lines.Length),
                fadeShrinks: travel.FadeShrinks);
            return;
        }

        if (!console.SupportsSubCellScroll || travel.OffsetRows <= 0)
        {
            console.SetSmoothScrollRegion(0, 0, 0, 0, 0, 0);
            return;
        }

        int contentRows = travel.Lines.Length - 2;
        if (contentRows <= 0 || travel.OverflowInner.Length == 0)
        {
            console.SetSmoothScrollRegion(0, 0, 0, 0, 0, 0);
            return;
        }

        int screenContent = AdventureLayout.AdventureBodyStartRow + mapTop + 1;
        int screenRule = AdventureLayout.AdventureBodyStartRow + mapTop + travel.Lines.Length - 1;
        int innerX = AdventureLayout.RightPanelStartX + AdventureLayout.AdventureRightColumnIndent + 1;
        buffer.DrawText(innerX, screenRule, travel.OverflowInner);
        console.SetSmoothScrollRegion(
            screenContent,
            contentRows,
            travel.OffsetRows,
            innerX,
            AdventureLayout.MapPanelOuterWidth - 2,
            0,
            restoreOverflowRule: true);
    }

    /// <summary>Puts the arriving map on the same rows as the one leaving, lined up at the bottom.</summary>
    private static string[] MapFadeLines(string[] arriving, int rows)
    {
        if (arriving.Length == rows)
            return arriving;

        var fitted = new string[rows];
        string blank = new string(' ', AdventureLayout.MapPanelOuterWidth);
        if (arriving.Length > rows)
        {
            int skip = arriving.Length - rows;
            for (int i = 0; i < rows; i++)
                fitted[i] = arriving[skip + i];
            return fitted;
        }

        int pad = rows - arriving.Length;
        for (int i = 0; i < pad; i++)
            fitted[i] = blank;
        for (int i = 0; i < arriving.Length; i++)
            fitted[pad + i] = arriving[i];
        return fitted;
    }

    /// <summary>Full-width title line: screen title (left) and HP, gold, armor (right), matching the adventure view.</summary>
    private void WriteFullWidthTitleBar(string screenTitle, GameState state)
    {
        int w = AdventureLayout.ScreenWidth;
        int arm = EquippedArmorRating(state);
        console.WriteLine(
            AdventureLayout.BuildTitleBarFirstRow(
                terminal,
                screenTitle,
                state,
                w,
                arm));
        console.WriteLine(
            AdventureLayout.BuildTitleBarSecondRow(
                terminal,
                state,
                w,
                arm));
    }

    private string FormatGroundStackLine(GroundItemStack stack)
    {
        string name = manipulativeDescriber.GetDisplayName(stack.Id);
        if (stack.Quantity <= 1)
            return name;

        return $"{name} (x{stack.Quantity})";
    }

    private static bool IsInventoryItemEquipped(GameState state, string manipulativeId)
    {
        if (state.EquippedWeaponId is not null
            && string.Equals(state.EquippedWeaponId, manipulativeId, StringComparison.OrdinalIgnoreCase))
            return true;
        if (state.EquippedHelmetId is not null
            && string.Equals(state.EquippedHelmetId, manipulativeId, StringComparison.OrdinalIgnoreCase))
            return true;
        if (state.EquippedBodyArmorId is not null
            && string.Equals(state.EquippedBodyArmorId, manipulativeId, StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    /// <summary>Inventory list line: optional yellow <c>E</c> for equipped rows, muted padding when another row is equipped.</summary>
    private void WriteInventoryListLine(
        bool showEquippedYellowE,
        bool padWhenUnequipped,
        int slotNumber,
        string displayName,
        char hotkey)
    {
        string menuText = $"({slotNumber}) {displayName}";
        if (!terminal.UseAnsi)
        {
            if (showEquippedYellowE)
                console.Write("E ");
            else if (padWhenUnequipped)
                console.Write("  ");
            console.WriteLine(menuText);
            return;
        }

        if (showEquippedYellowE)
        {
            console.Write(terminal.Warn("E"));
            console.Write(terminal.Muted(" "));
        }
        else if (padWhenUnequipped)
        {
            console.Write(terminal.Muted("  "));
        }

        char ku = char.ToUpperInvariant(hotkey);
        string needle = $"({ku})";
        int i = menuText.IndexOf(needle, StringComparison.Ordinal);
        if (i < 0)
        {
            console.WriteLine(menuText);
            return;
        }

        console.Write(terminal.Muted(menuText[..i]));
        console.Write(terminal.MenuParenKey(ku));
        console.Write(terminal.Muted(menuText[(i + needle.Length)..]));
        console.WriteLine();
    }

    /// <summary>Same keyed <c>(n)</c> row style as <see cref="WriteInventoryListLine"/> (no equip column), plus muted separator and gold price.</summary>
    private void WriteNumberedListLineWithPrice(int slotNumber, string displayName, char hotkey, int priceGold)
    {
        string menuText = $"({slotNumber}) {displayName}";
        if (!terminal.UseAnsi)
        {
            console.WriteLine($"{menuText} — {priceGold} gold");
            return;
        }

        char ku = char.ToUpperInvariant(hotkey);
        string needle = $"({ku})";
        int i = menuText.IndexOf(needle, StringComparison.Ordinal);
        if (i < 0)
        {
            console.WriteLine($"{menuText} — {priceGold} gold");
            return;
        }

        console.Write(terminal.Muted(menuText[..i]));
        console.Write(terminal.MenuParenKey(ku));
        console.Write(terminal.Muted(menuText[(i + needle.Length)..]));
        console.Write(terminal.Muted(" — "));
        console.WriteLine(terminal.Gold($"{priceGold} gold"));
    }

    private void RunInventoryScreen(GameState state)
    {
        string? listFeedback = null;
        while (true)
        {
            ClearConsole();
            WriteFullWidthTitleBar("== Inventory ==", state);
            console.WriteLine();
            if (!string.IsNullOrEmpty(listFeedback))
            {
                foreach (string line in listFeedback.Split(Environment.NewLine))
                    console.WriteLine(terminal.Muted(line));
                console.WriteLine();
                listFeedback = null;
            }

            int n = state.Inventory.Count;
            if (n == 0)
            {
                console.WriteLine(terminal.Muted("  (nothing)"));
                console.WriteLine();
                PauseForContinue();
                return;
            }

            bool anyEquipped = false;
            for (int j = 0; j < n; j++)
            {
                if (IsInventoryItemEquipped(state, state.Inventory[j]))
                {
                    anyEquipped = true;
                    break;
                }
            }

            for (int i = 0; i < n; i++)
            {
                int num = i + 1;
                char key = (char)('0' + num);
                string id = state.Inventory[i];
                bool rowEquipped = IsInventoryItemEquipped(state, id);
                WriteInventoryListLine(
                    showEquippedYellowE: anyEquipped && rowEquipped,
                    padWhenUnequipped: anyEquipped && !rowEquipped,
                    slotNumber: num,
                    displayName: manipulativeDescriber.GetDisplayName(id),
                    hotkey: key);
            }
            console.WriteLine();
            console.WriteLine(terminal.EscBackHint());

            int? selectedIndex = ReadInventoryItemIndex(n);
            if (selectedIndex is null)
                return;

            listFeedback = RunSelectedInventoryItem(state, selectedIndex.Value);
            if (state.VictoryPending)
            {
                EndInVictory();
                return;
            }
        }
    }

    private void AddInventoryItemDetailMenuLines(
        List<string> left,
        bool canEat,
        bool offerEquip,
        bool offerUnequip,
        bool offerUse)
    {
        int w = AdventureLayout.LeftColumnWidth;
        if (canEat)
            left.Add(AdventureLayout.FormatMenuLine(terminal, "(E)at", 'e', w));
        if (offerEquip)
            left.Add(AdventureLayout.FormatMenuLine(terminal, "(E)quip", 'e', w));
        if (offerUnequip)
            left.Add(AdventureLayout.FormatMenuLine(terminal, "(U)nequip", 'u', w));
        if (offerUse)
            left.Add(AdventureLayout.FormatMenuLine(terminal, "(U)se", 'u', w));
        left.Add(AdventureLayout.FormatMenuLine(terminal, "(D)rop", 'd', w));
        left.Add("");
        left.Add(terminal.EscBackHint());
    }

    /// <summary>Detail screen for one stack. Returns text to show above the list on return, or <see langword="null"/> if the player backed out without acting.</summary>
    private string? RunSelectedInventoryItem(GameState state, int index)
    {
        if (index < 0 || index >= state.Inventory.Count)
            return null;

        string id = state.Inventory[index];
        var def = manipulativeStore.Get(id);
        bool canEat = def is { IsEdible: true } && (def.ConsumeEffects?.HealthRestored ?? 0) > 0;
        bool canEquipWeapon = def is { IsEquippableWeapon: true };
        bool canEquipHelmet = def is { IsEquippableHelmet: true };
        bool canEquipBodyArmor = def is { IsEquippableBodyArmor: true };
        bool isWeaponEquipped = canEquipWeapon
            && state.EquippedWeaponId is not null
            && string.Equals(state.EquippedWeaponId, id, StringComparison.OrdinalIgnoreCase);
        bool isHelmetEquipped = canEquipHelmet
            && state.EquippedHelmetId is not null
            && string.Equals(state.EquippedHelmetId, id, StringComparison.OrdinalIgnoreCase);
        bool isBodyArmorEquipped = canEquipBodyArmor
            && state.EquippedBodyArmorId is not null
            && string.Equals(state.EquippedBodyArmorId, id, StringComparison.OrdinalIgnoreCase);
        bool offerEquip = (canEquipWeapon && !isWeaponEquipped)
            || (canEquipHelmet && !isHelmetEquipped)
            || (canEquipBodyArmor && !isBodyArmorEquipped);
        bool offerUnequip = (canEquipWeapon && isWeaponEquipped)
            || (canEquipHelmet && isHelmetEquipped)
            || (canEquipBodyArmor && isBodyArmorEquipped);
        bool offerUse = def is not null
            && string.Equals(def.Id, KnownManipulativeIds.WardensKey, StringComparison.OrdinalIgnoreCase);

        ClearConsole();

        bool withImage = def?.Image is { Length: > 0 };

        var left = new List<string>
        {
            terminal.Accent(manipulativeDescriber.GetDisplayName(id)),
        };
        left.Add("");
        int descCol = AdventureLayout.LeftColumnWidth;
        if (canEat && def is not null)
        {
            foreach (string d in manipulativeDescriber.GetEdibleEffectDescriptionLines(def, state))
                left.AddRange(WrapInventoryDescriptionLineToColumn(d, descCol));
        }

        if (canEquipHelmet && def is not null)
        {
            foreach (string d in manipulativeDescriber.GetHelmetEffectDescriptionLines(def))
                left.AddRange(WrapInventoryDescriptionLineToColumn(d, descCol));
        }

        if (canEquipBodyArmor && def is not null)
        {
            foreach (string d in manipulativeDescriber.GetBodyArmorEffectDescriptionLines(def))
                left.AddRange(WrapInventoryDescriptionLineToColumn(d, descCol));
        }

        if (canEquipWeapon && def is not null)
        {
            foreach (string d in manipulativeDescriber.GetWeaponEffectDescriptionLines(def))
                left.AddRange(WrapInventoryDescriptionLineToColumn(d, descCol));
        }

        if (def is not null)
        {
            foreach (string d in manipulativeDescriber.GetSpecialUseDescriptionLines(def))
                left.AddRange(WrapInventoryDescriptionLineToColumn(d, descCol));
        }

        List<string> portrait = [];
        if (withImage && def is not null && def.Image is { Length: > 0 } stem)
        {
            portrait.AddRange(
                InventoryManipulativePortraitPanelBuilder.Build(
                    terminal,
                    manipulativeImageStore,
                    manipulativeDescriber.GetDisplayName(id),
                    stem,
                    manipulativeDescriber.GetInventoryPortraitEffectSummaryLine(def, state)));
        }

        left.Add("");
        AddInventoryItemDetailMenuLines(left, canEat, offerEquip, offerUnequip, offerUse);

        PresentTitleAndTwoColumnPanel(
            "== Inventory ==",
            state,
            left,
            portrait,
            rightPanelTopOffset: 0,
            blankLinesAfterTitle: 1,
            trailingBlankLine: false);

        var action = ReadInventoryItemDetailAction(
            console,
            canEat,
            offerEquip: offerEquip,
            offerUnequip: offerUnequip,
            offerUse: offerUse);
        if (action == InventoryItemDetailAction.BackToList)
            return null;
        if (action == InventoryItemDetailAction.Drop)
        {
            var dropped = GameStateGroundOps.DropInventoryItemAt(state, index);
            return $"You drop the {manipulativeDescriber.GetDisplayName(dropped)}.";
        }

        if (action == InventoryItemDetailAction.Equip)
        {
            if (def!.IsEquippableWeapon)
                state.EquippedWeaponId = def.Id;
            if (def.IsEquippableHelmet)
                state.EquippedHelmetId = def.Id;
            if (def.IsEquippableBodyArmor)
                state.EquippedBodyArmorId = def.Id;

            bool putOn = (def.IsEquippableHelmet || def.IsEquippableBodyArmor) && !def.IsEquippableWeapon;
            var lines = new List<string>
            {
                putOn
                    ? $"You put on the {def.Name.ToLowerInvariant()}."
                    : $"You equip the {def.Name.ToLowerInvariant()}.",
            };
            if ((def.IsEquippableHelmet || def.IsEquippableBodyArmor) && (def.Armor ?? 0) > 0)
            {
                int ar = EquippedArmorRating(state);
                lines.Add(
                    $"Armor is now {ar}: each enemy hit loses up to {ar} damage (min. 1 per hit).");
            }

            if (def.IsEquippableWeapon && (def.AttackBonus ?? 0) != 0)
            {
                int wb = EquippedWeaponSlotAttackBonus(state);
                string sign = wb > 0 ? "+" : "";
                lines.Add(
                    $"Attack bonus from your weapon is now {sign}{wb} (adds to strike damage on each hit you land).");
            }

            if (def.IsEquippableHelmet && (def.AttackBonus ?? 0) != 0)
            {
                int hb = EquippedHelmetSlotAttackBonus(state);
                string sign = hb > 0 ? "+" : "";
                lines.Add(
                    $"Attack bonus from your helmet is now {sign}{hb} (stacks with your weapon on each hit).");
            }

            return string.Join(Environment.NewLine, lines);
        }

        if (action == InventoryItemDetailAction.Unequip)
        {
            if (canEquipWeapon && isWeaponEquipped)
                state.EquippedWeaponId = null;
            if (canEquipHelmet && isHelmetEquipped)
                state.EquippedHelmetId = null;
            if (canEquipBodyArmor && isBodyArmorEquipped)
                state.EquippedBodyArmorId = null;

            var defForUnequip = def!;
            string unequipNote = defForUnequip switch
            {
                { IsEquippableHelmet: true, IsEquippableWeapon: false } =>
                    $"You take off the {defForUnequip.Name.ToLowerInvariant()}.",
                { IsEquippableBodyArmor: true, IsEquippableWeapon: false } =>
                    $"You remove the {defForUnequip.Name.ToLowerInvariant()}.",
                _ => "You put the weapon away.",
            };
            var lines = new List<string> { unequipNote };
            if ((canEquipHelmet && isHelmetEquipped) || (canEquipBodyArmor && isBodyArmorEquipped))
            {
                if ((defForUnequip.Armor ?? 0) > 0)
                {
                    int ar = EquippedArmorRating(state);
                    lines.Add($"Your Armor is now {ar}.");
                }

                if (canEquipHelmet && isHelmetEquipped && (defForUnequip.AttackBonus ?? 0) != 0)
                    lines.Add("This helmet no longer adds to your strike damage.");
            }

            if (canEquipWeapon && isWeaponEquipped && (defForUnequip.AttackBonus ?? 0) != 0)
                lines.Add("That weapon no longer adds to your strike damage.");

            return string.Join(Environment.NewLine, lines);
        }

        return TryUseInventoryItem(state, index);
    }

    /// <summary>Eats an edible item when the player chose (E)at. When consumed, the list shrinks at <paramref name="index"/>.</summary>
    private string TryUseInventoryItem(GameState state, int index)
    {
        string id = state.Inventory[index];
        var def = manipulativeStore.Get(id);
        if (def is null)
            return "You can't think of a way to use that here.";

        if (string.Equals(id, KnownManipulativeIds.WardensKey, StringComparison.OrdinalIgnoreCase))
            return TryUseWardensKey(state);

        if (!def.IsEdible)
            return "You can't think of a way to use that here.";

        int cap = def.ConsumeEffects?.HealthRestored ?? 0;
        if (cap <= 0)
            return "You can't think of a way to use that here.";

        int missing = state.MaxHitPoints - state.HitPoints;
        int heal = Math.Min(cap, missing);
        state.HitPoints += heal;
        state.Inventory.RemoveAt(index);
        string label = def.Name.ToLowerInvariant();
        if (heal <= 0)
        {
            return $"You eat the {label}. You're already at full health — satisfying, but no healing needed.";
        }

        if (heal >= cap)
        {
            return $"You eat the {label}. Sweet juice; warmth spreads through you.";
        }

        return $"You eat the {label} and recover {heal} HP.";
    }

    private static string TryUseWardensKey(GameState state)
    {
        ThroneDoorAttempt attempt = ThroneDoor.TryOpen(state);
        if (attempt == ThroneDoorAttempt.Opened)
            return "You turn the warden's key. The bolts in the north doors slide free, and the key stays in the lock.";

        if (attempt == ThroneDoorAttempt.AlreadyOpen)
            return "The hall lock is already open.";

        if (attempt == ThroneDoorAttempt.WrongPlace)
            return "The teeth are cut for a great door, not anything in this room.";

        return "You don't have the warden's key.";
    }

    private void EndInVictory()
    {
        while (state.VictoryPending && !state.ShouldExit)
        {
            ClearConsole();
            PrintVictoryScreen(state);
            switch (ReadVictoryChoice())
            {
                case VictoryChoice.Continue:
                    state.VictoryPending = false;
                    state.EntranceNotice = "The high seat stands empty. The keep is yours to wander.";
                    return;
                case VictoryChoice.Quit:
                    state.VictoryPending = false;
                    state.ShouldExit = true;
                    return;
            }
        }
    }

    private enum VictoryChoice
    {
        Continue,
        Quit,
    }

    private VictoryChoice ReadVictoryChoice()
    {
        if (console.IsInputRedirected)
        {
            while (true)
            {
                var line = console.ReadLine();
                if (line is null)
                    return VictoryChoice.Quit;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string t = line.Trim().ToLowerInvariant();
                if (t is "c" or "continue")
                    return VictoryChoice.Continue;
                if (t is "q" or "quit" or "esc" or "escape")
                    return VictoryChoice.Quit;
            }
        }

        while (true)
        {
            var key = console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape)
                return VictoryChoice.Quit;
            char c = char.ToLowerInvariant(key.KeyChar);
            if (c == 'c')
                return VictoryChoice.Continue;
            if (c == 'q')
                return VictoryChoice.Quit;
        }
    }

    private enum CharacterScreenAction
    {
        Back,
        AutoEquip,
    }

    private class AutoEquipNotice
    {
        public bool Improved { get; init; }
        public required IReadOnlyList<string> Lines { get; init; }
    }

    private enum InventoryItemDetailAction
    {
        BackToList,
        Drop,
        UseOrEat,
        Equip,
        Unequip,
    }

    // Redirected stdin: console.ReadKey is not supported — use ReadLine in those branches.
    private static InventoryItemDetailAction ReadInventoryItemDetailAction(
        IConsoleWrapper systemConsole,
        bool offerEat,
        bool offerEquip,
        bool offerUnequip,
        bool offerUse)
    {
        if (systemConsole.IsInputRedirected)
        {
            while (true)
            {
                var line = systemConsole.ReadLine();
                if (line is null)
                    return InventoryItemDetailAction.BackToList;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string t = line.Trim().ToLowerInvariant();
                if (t is "esc" or "escape")
                    return InventoryItemDetailAction.BackToList;
                if (t is "d" or "drop")
                    return InventoryItemDetailAction.Drop;
                if (offerEat && (t is "e" or "eat"))
                    return InventoryItemDetailAction.UseOrEat;
                if (offerEquip && (t == "equip" || (!offerEat && t == "e")))
                    return InventoryItemDetailAction.Equip;
                if (offerUnequip && (t is "u" or "unequip"))
                    return InventoryItemDetailAction.Unequip;
                if (offerUse && !offerUnequip && (t is "u" or "use"))
                    return InventoryItemDetailAction.UseOrEat;
            }
        }

        while (true)
        {
            var key = systemConsole.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape)
                return InventoryItemDetailAction.BackToList;
            char c = char.ToLowerInvariant(key.KeyChar);
            if (c == 'd')
                return InventoryItemDetailAction.Drop;
            if (offerEat && c == 'e')
                return InventoryItemDetailAction.UseOrEat;
            if (offerEquip && c == 'e' && !offerEat)
                return InventoryItemDetailAction.Equip;
            if (offerUnequip && c == 'u')
                return InventoryItemDetailAction.Unequip;
            if (offerUse && !offerUnequip && c == 'u')
                return InventoryItemDetailAction.UseOrEat;
        }
    }

    /// <summary>
    /// Numbered list pick: interactive keys <c>1</c>–<c>n</c> (no Enter) or Esc to cancel; redirected lines with
    /// <c>1</c>–<c>n</c> or <c>esc</c>. Returns 0-based index, or <see langword="null"/> to back out. Used for inventory,
    /// ground, shop buy/sell, and similar lists (see README “List picking and backing out”).
    /// </summary>
    private int? ReadInventoryItemIndex(int itemCount)
    {
        if (itemCount <= 0)
            return null;

        if (console.IsInputRedirected)
        {
            while (true)
            {
                var line = console.ReadLine();
                if (line is null)
                    return null;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string t = line.Trim().ToLowerInvariant();
                if (t is "esc" or "escape")
                    return null;
                if (int.TryParse(line.Trim(), out int num) && num >= 1 && num <= itemCount)
                    return num - 1;
            }
        }

        while (true)
        {
            var key = console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape)
                return null;
            char c = char.ToLowerInvariant(key.KeyChar);
            if (c >= '1' && c <= '0' + itemCount)
                return c - '1';
        }
    }

    private void RunPickUpScreen(GameState state)
    {
        while (true)
        {
            int n = GameStateGroundOps.GetStacksInCurrentRoom(state).Count;
            if (n == 0)
            {
                ClearConsole();
                WriteFullWidthTitleBar("== Ground ==", state);
                console.WriteLine();
                console.WriteLine(terminal.Muted("Nothing on the ground."));
                console.WriteLine();
                PauseForContinue();
                return;
            }

            ClearConsole();
            WriteFullWidthTitleBar("== Ground ==", state);
            console.WriteLine();
            for (int i = 0; i < n; i++)
            {
                int num = i + 1;
                char key = (char)('0' + num);
                terminal.WriteMenuLine(
                    $"({num}) {FormatGroundStackLine(GameStateGroundOps.GetStacksInCurrentRoom(state)[i])}",
                    key);
            }
            console.WriteLine();
            console.WriteLine(terminal.EscBackHint());

            int? selectedIndex = ReadInventoryItemIndex(n);
            if (selectedIndex is null)
                return;

            if (RunSelectedGroundItem(state, selectedIndex.Value))
                return;
        }
    }

    /// <returns><see langword="true"/> if an item was taken (caller should leave the Ground screen).</returns>
    private bool RunSelectedGroundItem(GameState state, int index)
    {
        var taken = GameStateGroundOps.PickUpGroundItemAt(state, index);
        if (taken is null)
            return false;

        ClearConsole();
        WriteFullWidthTitleBar("== Ground ==", state);
        console.WriteLine();
        console.WriteLine(
            terminal.Muted($"You pick up the {manipulativeDescriber.GetDisplayName(taken)}."));
        console.WriteLine();
        PauseForContinue();
        return true;
    }

    private void PrintCharacter(GameState state)
    {
        IReadOnlyList<string> notice = [];
        bool improved = false;
        while (true)
        {
            ClearConsole();
            WriteFullWidthTitleBar("== Character ==", state);
            console.WriteLine();
            WriteCharacterStats(state);
            console.WriteLine();
            WriteCharacterEquippedSection(state);
            console.WriteLine();
            for (int i = 0; i < notice.Count; i++)
            {
                console.WriteLine(improved ? terminal.Ok(notice[i]) : terminal.Muted(notice[i]));
            }

            if (notice.Count > 0)
                console.WriteLine();
            terminal.WriteMenuLine("(A)uto equip", 'a');
            console.WriteLine();
            console.WriteLine(terminal.EscBackHint());

            if (ReadCharacterAction() == CharacterScreenAction.Back)
                return;

            AutoEquipNotice result = ApplyAutoEquip(state);
            if (state.VictoryPending)
            {
                EndInVictory();
                return;
            }

            notice = result.Lines;
            improved = result.Improved;
        }
    }

    private void WriteCharacterStats(GameState state)
    {
        int level = PlayerLeveling.GetLevelFromTotalExperience(state.Experience);
        int xpInto = PlayerLeveling.ExperienceIntoCurrentLevel(state.Experience);
        int xpSpan = PlayerLeveling.ExperienceSpanForCurrentLevel(state.Experience);
        console.WriteLine(terminal.Accent($"Level: {level}"));
        if (level >= PlayerLeveling.MaxLevel)
        {
            console.WriteLine(
                terminal.Muted(
                    $"  {xpInto} XP past the level cap (total {state.Experience})."));
        }
        else
        {
            console.WriteLine(
                terminal.Muted(
                    $"  {xpInto} / {xpSpan} XP toward level {level + 1} ({state.Experience} total)."));
        }

        console.WriteLine(terminal.Accent($"STR: {state.Strength}"));
        console.WriteLine(terminal.Accent($"DEX: {state.Dexterity}"));
        console.WriteLine(
            terminal.Muted(
                "Higher DEX helps you act first, dodge, and land cleaner hits in a fight."));
        WriteCharacterArmorLine(state);
    }

    private void WriteCharacterArmorLine(GameState state)
    {
        int combatArmor = EquippedArmorRating(state);
        console.WriteLine(
            terminal.Accent($"Armor: {combatArmor}")
            + terminal.Muted(
                " — strips up to that much from each enemy hit (min. 1 damage per hit)."));
    }

    private AutoEquipNotice ApplyAutoEquip(GameState state)
    {
        AutoEquipLoadout chosen = AutoEquip.Choose(
            state.Inventory,
            new AutoEquipLoadout
            {
                WeaponId = state.EquippedWeaponId,
                HelmetId = state.EquippedHelmetId,
                BodyArmorId = state.EquippedBodyArmorId,
            },
            manipulativeStore.Get);

        var lines = new List<string>();
        if (!SameId(chosen.WeaponId, state.EquippedWeaponId))
        {
            state.EquippedWeaponId = chosen.WeaponId;
            lines.Add($"You equip the {GearName(chosen.WeaponId)}.");
        }

        if (!SameId(chosen.HelmetId, state.EquippedHelmetId))
        {
            state.EquippedHelmetId = chosen.HelmetId;
            lines.Add($"You put on the {GearName(chosen.HelmetId)}.");
        }

        if (!SameId(chosen.BodyArmorId, state.EquippedBodyArmorId))
        {
            state.EquippedBodyArmorId = chosen.BodyArmorId;
            lines.Add($"You put on the {GearName(chosen.BodyArmorId)}.");
        }

        if (lines.Count == 0)
        {
            return new AutoEquipNotice
            {
                Improved = false,
                Lines = ["Nothing you carry would improve what you have on."],
            };
        }

        return new AutoEquipNotice { Improved = true, Lines = lines };
    }

    private string GearName(string? id)
    {
        if (id is null)
            return "gear";

        return (manipulativeStore.Get(id)?.Name ?? manipulativeDescriber.GetDisplayName(id)).ToLowerInvariant();
    }

    private static bool SameId(string? a, string? b) =>
        string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private CharacterScreenAction ReadCharacterAction()
    {
        if (console.IsInputRedirected)
        {
            while (true)
            {
                string? line = console.ReadLine();
                if (line is null)
                    return CharacterScreenAction.Back;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string t = line.Trim().ToLowerInvariant();
                if (t is "esc" or "escape")
                    return CharacterScreenAction.Back;
                if (t is "a" or "auto" or "autoequip")
                    return CharacterScreenAction.AutoEquip;
            }
        }

        while (true)
        {
            ConsoleKeyInfo key = console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape)
                return CharacterScreenAction.Back;
            if (key.Key == ConsoleKey.A || char.ToLowerInvariant(key.KeyChar) == 'a')
                return CharacterScreenAction.AutoEquip;
        }
    }

    private void WriteCharacterEquippedSection(GameState state)
    {
        console.WriteLine(terminal.Accent("Equipped"));
        if (state.EquippedWeaponId is null)
        {
            console.WriteLine(terminal.Muted("  Weapon: none"));
        }
        else
        {
            var weaponDef = manipulativeStore.Get(state.EquippedWeaponId);
            string weaponName = weaponDef?.Name ?? manipulativeDescriber.GetDisplayName(state.EquippedWeaponId);
            console.WriteLine(terminal.Accent($"  Weapon: {weaponName}"));

            if (weaponDef is null)
            {
                console.WriteLine(terminal.Muted("  No effect data for this item."));
            }
            else
            {
                bool wroteWeaponBonus = false;
                if (weaponDef.AttackBonus is int bonus && bonus != 0)
                {
                    string sign = bonus > 0 ? "+" : "";
                    console.WriteLine(
                        terminal.Muted($"  Attack {sign}{bonus} on each strike in a fight."));
                    wroteWeaponBonus = true;
                }

                if (!wroteWeaponBonus && weaponDef.IsEquippableWeapon)
                    console.WriteLine(terminal.Muted("  No combat bonuses from this weapon."));
            }
        }

        if (state.EquippedHelmetId is null)
        {
            console.WriteLine(terminal.Muted("  Helmet: none"));
        }
        else
        {
            var helmetDef = manipulativeStore.Get(state.EquippedHelmetId);
            string helmetName = helmetDef?.Name ?? manipulativeDescriber.GetDisplayName(state.EquippedHelmetId);
            console.WriteLine(terminal.Accent($"  Helmet: {helmetName}"));

            if (helmetDef is null)
            {
                console.WriteLine(terminal.Muted("  No effect data for this item."));
            }
            else
            {
                bool wroteHelmet = false;
                if (helmetDef.Armor is int ar && ar > 0)
                {
                    console.WriteLine(
                        terminal.Muted($"  Armor {ar} from this piece — stacks with body armor (min. 1 damage per hit)."));
                    wroteHelmet = true;
                }
                else if (helmetDef.IsEquippableHelmet)
                {
                    console.WriteLine(terminal.Muted("  Armor 0 — no reduction from this helmet."));
                    wroteHelmet = true;
                }

                if (helmetDef.AttackBonus is int hb && hb != 0)
                {
                    string sign = hb > 0 ? "+" : "";
                    console.WriteLine(
                        terminal.Muted($"  Attack {sign}{hb} from helmet — stacks with weapon on each hit you land."));
                    wroteHelmet = true;
                }

                if (!wroteHelmet && helmetDef.IsEquippableHelmet)
                    console.WriteLine(terminal.Muted("  No combat bonuses from this helmet."));
            }
        }

        if (state.EquippedBodyArmorId is null)
        {
            console.WriteLine(terminal.Muted("  Armor: none"));
            return;
        }

        var bodyDef = manipulativeStore.Get(state.EquippedBodyArmorId);
        string bodyName = bodyDef?.Name ?? manipulativeDescriber.GetDisplayName(state.EquippedBodyArmorId);
        console.WriteLine(terminal.Accent($"  Armor: {bodyName}"));

        if (bodyDef is null)
        {
            console.WriteLine(terminal.Muted("  No effect data for this item."));
            return;
        }

        if (bodyDef.Armor is int bar && bar > 0)
        {
            console.WriteLine(
                terminal.Muted($"  Armor {bar} from this piece — stacks with helmet (min. 1 damage per hit)."));
            return;
        }

        console.WriteLine(terminal.Muted("  Armor 0 — no reduction from this piece."));
    }

    private void RunSleepAtInn(GameState state)
    {
        if (!state.CurrentRoom.AllowSleep)
            return;

        ClearConsole();
        WriteFullWidthTitleBar("== Inn ==", state);
        console.WriteLine();
        console.WriteLine(
            terminal.Muted(
                "A warm cot by the hearth, a wool blanket — the innkeeper lets you rest with no charge, for now."));
        console.WriteLine();
        state.HitPoints = state.MaxHitPoints;
        ClearConsole();
        WriteFullWidthTitleBar("== Inn ==", state);
        console.WriteLine();
        console.WriteLine(terminal.Ok($"You wake rested. HP {state.HitPoints}/{state.MaxHitPoints}."));
        PauseForContinue();
    }

    private void RunShopScreen(GameState state)
    {
        if (!state.CurrentRoom.AllowShop)
            return;

        while (true)
        {
            ClearConsole();
            WriteFullWidthTitleBar("== Shop ==", state);
            console.WriteLine();
            console.WriteLine(terminal.Muted("The trader taps the scale and waits."));
            console.WriteLine();
            terminal.WriteMenuLine("(P)urchase", 'p');
            terminal.WriteMenuLine("(S)ell", 's');
            console.WriteLine();
            console.WriteLine(terminal.EscBackHint());

            switch (ReadShopHubAction())
            {
                case ShopHubAction.Back:
                    return;
                case ShopHubAction.Purchase:
                    RunShopBuy(state);
                    break;
                case ShopHubAction.Sell:
                    RunShopSell(state);
                    break;
            }
        }
    }

    private enum ShopHubAction
    {
        Back,
        Purchase,
        Sell,
    }

    private ShopHubAction ReadShopHubAction()
    {
        if (console.IsInputRedirected)
        {
            while (true)
            {
                var line = console.ReadLine();
                if (line is null)
                    return ShopHubAction.Back;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string t = line.Trim().ToLowerInvariant();
                if (t is "esc" or "escape")
                    return ShopHubAction.Back;
                if (t is "p" or "purchase" or "buy")
                    return ShopHubAction.Purchase;
                if (t is "s" or "sell")
                    return ShopHubAction.Sell;
            }
        }

        while (true)
        {
            var key = console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape)
                return ShopHubAction.Back;
            char c = char.ToLowerInvariant(key.KeyChar);
            if (c == 'p')
                return ShopHubAction.Purchase;
            if (c == 's')
                return ShopHubAction.Sell;
        }
    }

    private static int? ShopSellPrice(ManipulativeDefinition? def)
    {
        if (def is null)
            return null;
        if (def.ShopSellGold is int tagged && tagged > 0)
            return tagged;
        if (def.ShopBuyGold is int buy && buy > 0)
            return Math.Max(1, buy / 2);
        return null;
    }

    private List<ManipulativeDefinition> GetShopBuyStock()
    {
        return manipulativeStore
            .ListAll()
            .Where(d => d.ShopBuyGold is int p && p > 0)
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void RunShopBuy(GameState state)
    {
        while (true)
        {
            List<ManipulativeDefinition> stock = GetShopBuyStock();
            ClearConsole();
            WriteFullWidthTitleBar("== Shop — Buy ==", state);
            console.WriteLine();

            if (stock.Count == 0)
            {
                console.WriteLine(terminal.Muted("The shelves are bare — nothing is for sale today."));
                console.WriteLine();
                PauseForContinue();
                return;
            }

            for (int i = 0; i < stock.Count; i++)
            {
                int num = i + 1;
                char key = (char)('0' + num);
                ManipulativeDefinition d = stock[i];
                int price = d.ShopBuyGold!.Value;
                WriteNumberedListLineWithPrice(
                    num,
                    manipulativeDescriber.GetDisplayName(d.Id),
                    key,
                    price);
            }

            console.WriteLine();
            console.WriteLine(terminal.EscBackHint());

            int? pickIndex = ReadInventoryItemIndex(stock.Count);
            if (pickIndex is null)
                return;

            ManipulativeDefinition chosen = stock[pickIndex.Value];
            int cost = chosen.ShopBuyGold!.Value;
            if (state.Gold < cost)
            {
                console.WriteLine();
                console.WriteLine(terminal.Warn("You cannot afford that."));
                PauseForContinue();
                continue;
            }

            state.Gold -= cost;
            state.Inventory.Add(chosen.Id);
            ClearConsole();
            WriteFullWidthTitleBar("== Shop — Buy ==", state);
            console.WriteLine();
            console.WriteLine(
                terminal.Ok(
                    $"You pay {cost} gold for the {manipulativeDescriber.GetDisplayName(chosen.Id)}."));
            PauseForContinue();
        }
    }

    private void RunShopSell(GameState state)
    {
        while (true)
        {
            var sellRows = new List<(int InventoryIndex, string Id, int Price)>();
            for (int i = 0; i < state.Inventory.Count; i++)
            {
                string id = state.Inventory[i];
                if (IsInventoryItemEquipped(state, id))
                    continue;

                ManipulativeDefinition? def = manipulativeStore.Get(id);
                int? price = ShopSellPrice(def);
                if (price is int p && p > 0)
                    sellRows.Add((i, id, p));
            }

            ClearConsole();
            WriteFullWidthTitleBar("== Shop — Sell ==", state);
            console.WriteLine();

            if (sellRows.Count == 0)
            {
                console.WriteLine(
                    terminal.Muted("You have nothing unequipped that the trader wants to buy."));
                console.WriteLine();
                PauseForContinue();
                return;
            }

            for (int r = 0; r < sellRows.Count; r++)
            {
                (int invIdx, string id, int price) = sellRows[r];
                int num = r + 1;
                char key = (char)('0' + num);
                WriteNumberedListLineWithPrice(
                    num,
                    manipulativeDescriber.GetDisplayName(id),
                    key,
                    price);
            }

            console.WriteLine();
            console.WriteLine(terminal.EscBackHint());

            int? sellPickIndex = ReadInventoryItemIndex(sellRows.Count);
            if (sellPickIndex is null)
                return;

            (int inventoryIndex, string itemId, int sellPrice) = sellRows[sellPickIndex.Value];
            state.Inventory.RemoveAt(inventoryIndex);
            state.Gold += sellPrice;
            ClearConsole();
            WriteFullWidthTitleBar("== Shop — Sell ==", state);
            console.WriteLine();
            console.WriteLine(
                terminal.Ok(
                    $"You sell the {manipulativeDescriber.GetDisplayName(itemId)} for {sellPrice} gold."));
            PauseForContinue();
        }
    }

    private void RunDebugScreen(GameState state)
    {
        while (true)
        {
            ClearConsole();
            WriteFullWidthTitleBar("== Debug ==", state);
            console.WriteLine();
            console.WriteLine(terminal.Muted($"HP: {state.HitPoints}/{state.MaxHitPoints}"));
            console.WriteLine(terminal.Muted($"Gold: {state.Gold}"));
            console.WriteLine(
                terminal.Muted(
                    $"Level: {PlayerLeveling.GetLevelFromTotalExperience(state.Experience)}  "
                    + $"XP: {state.Experience}"));
            console.WriteLine();
            terminal.WriteMenuLine("(H)eal", 'h');
            terminal.WriteMenuLine("Set (G)old", 'g');
            terminal.WriteMenuLine("(L)evel up", 'l');
            terminal.WriteMenuLine("(B)estiary", 'b');
            terminal.WriteMenuLine("(F)inal battle", 'f');
            terminal.WriteMenuLine("(U)nlock doors", 'u');
            terminal.WriteMenuLine("(A)nsi", 'a');
            console.WriteLine();
            console.WriteLine(terminal.EscBackHint());

            switch (ReadDebugMainAction())
            {
                case DebugMainAction.Back:
                    return;
                case DebugMainAction.Heal:
                    RunDebugHeal(state);
                    break;
                case DebugMainAction.SetGold:
                    RunDebugSetGold(state);
                    break;
                case DebugMainAction.LevelUp:
                    RunDebugLevelUp(state);
                    break;
                case DebugMainAction.Bestiary:
                    RunDebugBestiary(state);
                    break;
                case DebugMainAction.FinalBattle:
                    RunDebugFinalBattle(state);
                    return;
                case DebugMainAction.UnlockDoors:
                    RunDebugUnlockDoors(state);
                    break;
                case DebugMainAction.Ansi:
                    new AnsiEditor(terminal, console).Run();
                    break;
            }
        }
    }

    private enum DebugMainAction
    {
        Back,
        Heal,
        SetGold,
        LevelUp,
        Bestiary,
        FinalBattle,
        UnlockDoors,
        Ansi,
    }

    private DebugMainAction ReadDebugMainAction()
    {
        if (console.IsInputRedirected)
        {
            while (true)
            {
                var line = console.ReadLine();
                if (line is null)
                    return DebugMainAction.Back;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string t = line.Trim().ToLowerInvariant();
                if (t is "esc" or "escape")
                    return DebugMainAction.Back;
                if (t is "h" or "heal")
                    return DebugMainAction.Heal;
                if (t is "g" or "gold")
                    return DebugMainAction.SetGold;
                if (t is "l" or "level" or "levelup")
                    return DebugMainAction.LevelUp;
                if (t is "b" or "bestiary")
                    return DebugMainAction.Bestiary;
                if (t is "f" or "final" or "final battle")
                    return DebugMainAction.FinalBattle;
                if (t is "u" or "unlock" or "unlock doors")
                    return DebugMainAction.UnlockDoors;
                if (t is "a" or "ansi")
                    return DebugMainAction.Ansi;
            }
        }

        while (true)
        {
            var key = console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape)
                return DebugMainAction.Back;
            if (key.Key == ConsoleKey.H || char.ToLowerInvariant(key.KeyChar) == 'h')
                return DebugMainAction.Heal;
            if (char.ToLowerInvariant(key.KeyChar) == 'g')
                return DebugMainAction.SetGold;
            if (key.Key == ConsoleKey.L || char.ToLowerInvariant(key.KeyChar) == 'l')
                return DebugMainAction.LevelUp;
            if (char.ToLowerInvariant(key.KeyChar) == 'b')
                return DebugMainAction.Bestiary;
            if (char.ToLowerInvariant(key.KeyChar) == 'f')
                return DebugMainAction.FinalBattle;
            if (char.ToLowerInvariant(key.KeyChar) == 'u')
                return DebugMainAction.UnlockDoors;
            if (char.ToLowerInvariant(key.KeyChar) == 'a')
                return DebugMainAction.Ansi;
        }
    }

    private void RunDebugBestiary(GameState state)
    {
        var monsters = monsterStore.LoadAll()
            .OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        int cardPage = 0;

        while (true)
        {
            if (monsters.Count == 0)
            {
                ClearConsole();
                WriteFullWidthTitleBar("== Bestiary ==", state);
                console.WriteLine();
                console.WriteLine(terminal.Muted("  (no creatures recorded)"));
                console.WriteLine();
                PauseForContinue();
                return;
            }

            BestiaryStrip strip = AdventureLayout.FitBestiaryStrip(monsters.Count);
            int pageCount = strip.Cards <= 0
                ? 1
                : (monsters.Count + strip.Cards - 1) / strip.Cards;
            if (cardPage >= pageCount)
                cardPage = pageCount - 1;

            bool canNext = cardPage + 1 < pageCount;
            bool canPrev = cardPage > 0;
            DrawBestiary(state, monsters, strip, cardPage, pageCount, canNext, canPrev);

            BestiaryChoice choice = ReadBestiaryChoice(
                Math.Min(strip.ListLines, monsters.Count),
                canNext,
                canPrev);
            if (choice.Back)
                return;
            if (choice.NextPage)
            {
                cardPage++;
                continue;
            }
            if (choice.PrevPage)
            {
                cardPage--;
                continue;
            }
            if (choice.Selected is int selected)
                ShowDebugBestiaryEntry(state, monsters[selected]);
        }
    }

    private void DrawBestiary(
        GameState state,
        IReadOnlyList<Monster> monsters,
        BestiaryStrip strip,
        int cardPage,
        int pageCount,
        bool canNext,
        bool canPrev)
    {
        int screenWidth = AdventureLayout.ScreenWidth;
        string title = AdventureLayout.BuildTitleBarFirstRow(
            terminal,
            "== Bestiary ==",
            state,
            screenWidth,
            EquippedArmorRating(state));
        var buffer = ScreenBuffer.ForGameLayout(
            AdventureLayout.ScreenRows,
            terminal,
            console,
            Math.Max(screenWidth, terminal.VisibleLength(title)));
        buffer.DrawText(0, 0, title);

        int nameWidth = 0;
        for (int i = 0; i < strip.ListLines; i++)
            nameWidth = Math.Max(nameWidth, monsters[i].Name.Length);
        nameWidth = Math.Max(nameWidth, "Name".Length);

        for (int i = 0; i < strip.ListLines; i++)
        {
            int num = i + 1;
            string line = AdventureLayout.FormatMenuLine(
                terminal,
                $"({num}) {monsters[i].Name.PadRight(nameWidth)}  {FormatBestiaryThreatCell(monsters[i])}",
                (char)('0' + num),
                screenWidth);
            buffer.DrawText(0, 1 + i, line);
        }

        int cardH = AdventureLayout.BestiaryCardRows;
        int cardTop = AdventureLayout.ScreenRows - strip.CardRows * cardH;
        int hintRow = strip.CardRows > 0 ? cardTop - 1 : 1 + strip.ListLines;
        string hint = terminal.EscBackHint();
        if (pageCount > 1)
        {
            hint += "   "
                + FormatBestiaryPageHint(terminal, "(N)ext", 'n', canNext, screenWidth)
                + "  "
                + FormatBestiaryPageHint(terminal, "(P)rev", 'p', canPrev, screenWidth)
                + terminal.Muted($"   {cardPage + 1}/{pageCount}");
        }
        buffer.DrawText(0, hintRow, hint);

        int cardW = AdventureLayout.BestiaryCardColumns;
        int gap = AdventureLayout.BestiaryCardGap;
        int first = cardPage * strip.Cards;
        int shown = Math.Min(strip.Cards, Math.Max(0, monsters.Count - first));
        var pictures = new ScaledPicture[shown];
        for (int i = 0; i < shown; i++)
        {
            int monsterIndex = first + i;
            int row = i / strip.CardsPerRow;
            int col = i % strip.CardsPerRow;
            int rowStart = row * strip.CardsPerRow;
            int inRow = Math.Min(strip.CardsPerRow, shown - rowStart);
            int rowWidth = inRow * cardW + (inRow - 1) * gap;
            int x0 = (screenWidth - rowWidth) / 2;
            pictures[i] = new ScaledPicture
            {
                Column = x0 + col * (cardW + gap),
                Row = cardTop + row * cardH,
                CellWidth = cardW,
                CellHeight = cardH,
                Lines = FightMonsterPortraitPanelBuilder.Build(
                    terminal,
                    monsterImageStore,
                    monsters[monsterIndex].HitPoints,
                    monsters[monsterIndex]),
            };
        }

        buffer.RenderToConsole(pictures);
    }

    private static string FormatBestiaryThreatCell(Monster monster)
    {
        string summary = monster.FormatThreatSummary();
        const string prefix = "Threat ";
        if (summary.StartsWith(prefix, StringComparison.Ordinal))
            return summary[prefix.Length..];
        return summary;
    }

    private static string FormatBestiaryPageHint(
        ITerminal terminal,
        string text,
        char key,
        bool available,
        int maxWidth)
    {
        if (available)
            return AdventureLayout.FormatMenuLine(terminal, text, key, maxWidth);

        return terminal.Muted(text);
    }

    private BestiaryChoice ReadBestiaryChoice(int itemCount, bool canNext, bool canPrev)
    {
        if (console.IsInputRedirected)
        {
            while (true)
            {
                var line = console.ReadLine();
                if (line is null)
                    return BestiaryChoice.Leave();

                string t = line.Trim().ToLowerInvariant();
                if (t.Length == 0)
                    continue;
                if (t is "esc" or "escape")
                    return BestiaryChoice.Leave();
                if (canNext && t is "n" or "next")
                    return BestiaryChoice.Next();
                if (canPrev && t is "p" or "prev" or "previous")
                    return BestiaryChoice.Prev();
                if (int.TryParse(line.Trim(), out int num) && num >= 1 && num <= itemCount)
                    return BestiaryChoice.Pick(num - 1);
            }
        }

        while (true)
        {
            var key = console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape)
                return BestiaryChoice.Leave();

            char c = char.ToLowerInvariant(key.KeyChar);
            if (canNext && c == 'n')
                return BestiaryChoice.Next();
            if (canPrev && c == 'p')
                return BestiaryChoice.Prev();
            if (c >= '1' && c <= '0' + itemCount)
                return BestiaryChoice.Pick(c - '1');
        }
    }

    private class BestiaryChoice
    {
        public bool Back { get; init; }
        public bool NextPage { get; init; }
        public bool PrevPage { get; init; }
        public int? Selected { get; init; }

        public static BestiaryChoice Leave() => new() { Back = true };
        public static BestiaryChoice Next() => new() { NextPage = true };
        public static BestiaryChoice Prev() => new() { PrevPage = true };
        public static BestiaryChoice Pick(int index) => new() { Selected = index };
    }

    private void ShowDebugBestiaryEntry(GameState state, Monster monster)
    {
        int w = AdventureLayout.LeftColumnWidth;
        var left = new List<string>
        {
            terminal.Accent(monster.Name),
            "",
        };
        foreach (string line in AdventureLayout.WrapText(monster.Blurb, w))
            left.Add(terminal.Muted(line));

        left.Add("");
        left.Add(terminal.Muted($"HP {monster.HitPoints}"));
        left.Add(terminal.Muted($"STR {monster.Strength}"));
        left.Add(terminal.Muted($"DEX {monster.Dexterity}"));
        left.Add(terminal.Muted($"Attack +{monster.AttackBonus}"));
        left.Add(terminal.Muted(monster.FormatThreatSummary()));
        left.Add(terminal.Muted($"XP {monster.GetExperienceReward()}"));
        left.Add("");
        left.Add(AdventureLayout.FormatMenuLine(terminal, "(A)ttack", 'a', w));
        left.Add("");
        left.Add(terminal.EscBackHint());

        string[] portrait = FightMonsterPortraitPanelBuilder.Build(
            terminal,
            monsterImageStore,
            monster.HitPoints,
            monster);

        while (true)
        {
            PresentTitleAndTwoColumnPanel(
                "== Bestiary ==",
                state,
                left,
                portrait,
                rightPanelTopOffset: 0,
                blankLinesAfterTitle: 1,
                trailingBlankLine: false);

            if (console.IsInputRedirected)
            {
                var line = console.ReadLine();
                if (line is null)
                    return;
                string t = line.Trim().ToLowerInvariant();
                if (t is "esc" or "escape")
                    return;
                if (t is "a" or "attack")
                    ShakeMonsterPortrait("== Bestiary ==", state, left, portrait);
                continue;
            }

            var key = console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape)
                return;
            if (char.ToLowerInvariant(key.KeyChar) == 'a')
                ShakeMonsterPortrait("== Bestiary ==", state, left, portrait);
        }
    }

    private void RunDebugUnlockDoors(GameState state)
    {
        ClearConsole();
        WriteFullWidthTitleBar("== Debug ==", state);
        console.WriteLine();
        if (state.ThroneRoomOpen)
        {
            console.WriteLine(terminal.Warn("Every door is already unlocked."));
            PauseForContinue();
            return;
        }

        state.ThroneRoomOpen = true;
        console.WriteLine(terminal.Ok("The doors to the Baron's Hall stand open."));
        PauseForContinue();
    }

    private void RunDebugFinalBattle(GameState state)
    {
        Room? throne = roomStore.LoadAll()
            .FirstOrDefault(ThroneDoor.IsThroneRoom);
        Monster? baron = monsterStore.LoadAll()
            .FirstOrDefault(ThroneDoor.IsAshBaron);
        if (throne is null || baron is null)
        {
            ClearConsole();
            WriteFullWidthTitleBar("== Debug ==", state);
            console.WriteLine();
            console.WriteLine(terminal.Warn("The final battle is not set up."));
            PauseForContinue();
            return;
        }

        state.ThroneRoomOpen = true;
        state.CurrentRoom = throne;
        RunFightEncounter(state, [baron]);
    }

    private void RunDebugHeal(GameState state)
    {
        ClearConsole();
        WriteFullWidthTitleBar("== Debug ==", state);
        console.WriteLine();
        if (state.HitPoints >= state.MaxHitPoints)
        {
            console.WriteLine(terminal.Warn($"Already at full health ({state.HitPoints}/{state.MaxHitPoints})."));
            PauseForContinue();
            return;
        }

        state.HitPoints = state.MaxHitPoints;
        console.WriteLine(terminal.Ok($"HP is now {state.HitPoints}/{state.MaxHitPoints}."));
        PauseForContinue();
    }

    private void RunDebugLevelUp(GameState state)
    {
        int level = PlayerLeveling.GetLevelFromTotalExperience(state.Experience);
        if (level >= PlayerLeveling.MaxLevel)
        {
            ClearConsole();
            WriteFullWidthTitleBar("== Debug ==", state);
            console.WriteLine();
            console.WriteLine(terminal.Warn($"Already at max level ({PlayerLeveling.MaxLevel})."));
            PauseForContinue();
            return;
        }

        int grant = PlayerLeveling.MinTotalXpForLevel(level + 1) - state.Experience;
        if (grant < 1)
            grant = 1;

        List<string> lines = PlayerLeveling.GainExperience(state, grant, terminal);
        ClearConsole();
        WriteFullWidthTitleBar("== Debug ==", state);
        console.WriteLine();
        foreach (string line in lines)
            console.WriteLine(line);

        if (lines.Count == 0)
            console.WriteLine(terminal.Warn("No level change."));

        PauseForContinue();
    }

    /// <summary>Most digits in a 32-bit non-negative integer (<see cref="int.MaxValue"/>).</summary>
    private const int MaxGoldDigitInputLength = 10;

    private void RunDebugSetGold(GameState state)
    {
        while (true)
        {
            ClearConsole();
            WriteFullWidthTitleBar("== Debug ==", state);
            console.WriteLine();
            console.WriteLine(terminal.Accent($"Current gold: {state.Gold}"));
            console.WriteLine();
            console.WriteLine(
                terminal.Muted(
                    "Amount: digits 0–9 only (no spaces or symbols). Enter applies; blank line or Esc cancels."));
            console.WriteLine();
            console.WriteLine(terminal.EscBackHint());

            int value;
            if (console.IsInputRedirected)
            {
                (DebugGoldRedirectedRead outcome, int parsed) = ReadDebugGoldAmountRedirected();
                if (outcome == DebugGoldRedirectedRead.CancelLeaveScreen)
                    return;
                if (outcome == DebugGoldRedirectedRead.Retry)
                    continue;

                value = parsed;
            }
            else
            {
                (bool cancelled, int? parsed, string? error) = ReadDebugGoldAmountInteractive();
                if (cancelled)
                    return;

                if (error is not null)
                {
                    console.WriteLine();
                    console.WriteLine(terminal.Warn(error));
                    PauseForContinue();
                    continue;
                }

                value = parsed!.Value;
            }

            state.Gold = value;
            ClearConsole();
            WriteFullWidthTitleBar("== Debug ==", state);
            console.WriteLine();
            console.WriteLine(terminal.Ok($"Gold is now {state.Gold}."));
            PauseForContinue();
            return;
        }
    }

    private enum DebugGoldRedirectedRead
    {
        CancelLeaveScreen,
        Retry,
        Ok,
    }

    private (DebugGoldRedirectedRead Outcome, int Value) ReadDebugGoldAmountRedirected()
    {
        string? line = console.ReadLine();
        if (line is null)
            return (DebugGoldRedirectedRead.CancelLeaveScreen, 0);

        string trimmed = line.Trim();
        if (trimmed.Length == 0 ||
            string.Equals(trimmed, "esc", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "escape", StringComparison.OrdinalIgnoreCase))
            return (DebugGoldRedirectedRead.CancelLeaveScreen, 0);

        if (!IsAllAsciiDigits(trimmed))
        {
            console.WriteLine();
            console.WriteLine(terminal.Warn("Digits 0–9 only — no letters, spaces, or signs."));
            PauseForContinue();
            return (DebugGoldRedirectedRead.Retry, 0);
        }

        if (!int.TryParse(trimmed, out int parsed))
        {
            console.WriteLine();
            console.WriteLine(terminal.Warn("Number too large for the game to store."));
            PauseForContinue();
            return (DebugGoldRedirectedRead.Retry, 0);
        }

        return (DebugGoldRedirectedRead.Ok, parsed);
    }

    /// <summary>Interactive: only digit keys are accepted; Enter submits, Esc or empty Enter cancels.</summary>
    private (bool Cancelled, int? Value, string? ErrorMessage) ReadDebugGoldAmountInteractive()
    {
        console.Write(terminal.Muted("Amount: "));
        var sb = new StringBuilder();

        while (true)
        {
            var ki = console.ReadKey(intercept: true);
            if (ki.Key == ConsoleKey.Escape)
            {
                console.WriteLine();
                return (Cancelled: true, Value: null, ErrorMessage: null);
            }

            if (ki.Key == ConsoleKey.Enter)
            {
                console.WriteLine();
                if (sb.Length == 0)
                    return (Cancelled: true, Value: null, ErrorMessage: null);

                if (!int.TryParse(sb.ToString(), out int parsed))
                    return (Cancelled: false, Value: null, ErrorMessage: "Number too large for the game to store.");

                return (Cancelled: false, Value: parsed, ErrorMessage: null);
            }

            if (ki.Key == ConsoleKey.Backspace)
            {
                if (sb.Length > 0)
                {
                    sb.Length--;
                    console.Write("\b \b");
                }

                continue;
            }

            char? digit = null;
            char c = ki.KeyChar;
            if (c >= '0' && c <= '9')
                digit = c;
            else if (ki.Key >= ConsoleKey.NumPad0 && ki.Key <= ConsoleKey.NumPad9)
                digit = (char)('0' + (ki.Key - ConsoleKey.NumPad0));

            if (digit is not char d || sb.Length >= MaxGoldDigitInputLength)
                continue;

            sb.Append(d);
            console.Write(d.ToString());
        }
    }

    private static bool IsAllAsciiDigits(string s)
    {
        foreach (char c in s)
        {
            if (c < '0' || c > '9')
                return false;
        }

        return true;
    }

    private void PrintMapScreen(GameState state)
    {
        // Full reachable graph in map coordinates: (0,0) is the player's room.
        // North is y=-1, south is y=+1. A 3×3 viewport is scrolled with WASD / arrows.
        var allRooms = roomStore.LoadAll();
        var roomsById = allRooms.ToDictionary(r => r.Id.ToLowerInvariant());

        int outerW = AdventureLayout.MapPanelOuterWidth;
        int outerH = AdventureLayout.BuildRoomPanel(terminal, state.CurrentRoom, outerW, isCurrentRoom: true)
            .Length;
        const int viewRadius = 1; // 3×3 window
        const int gap = 2;
        const int indent = 2;

        var placed = new Dictionary<(int x, int y), Room>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var q = new Queue<(Room room, int x, int y)>();

        q.Enqueue((state.CurrentRoom, 0, 0));
        seen.Add(state.CurrentRoom.Id);

        while (q.Count > 0)
        {
            var (room, x, y) = q.Dequeue();
            if (!placed.ContainsKey((x, y)))
                placed[(x, y)] = room;

            if (room.Exits is null)
                continue;

            foreach (var kv in room.Exits)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
                    continue;

                char dir = char.ToLowerInvariant(kv.Key.Trim()[0]);
                (int dx, int dy) = dir switch
                {
                    'n' => (0, -1),
                    'e' => (1, 0),
                    's' => (0, 1),
                    'w' => (-1, 0),
                    _ => (0, 0),
                };
                if (dx == 0 && dy == 0)
                    continue;

                string destId = kv.Value.ToLowerInvariant();
                if (!roomsById.TryGetValue(destId, out var dest))
                    continue;
                if (dest.Level != room.Level)
                    continue;

                int nx = x + dx;
                int ny = y + dy;
                if (seen.Add(dest.Id))
                    q.Enqueue((dest, nx, ny));
            }
        }

        int minX = placed.Keys.Min(p => p.x);
        int maxX = placed.Keys.Max(p => p.x);
        int minY = placed.Keys.Min(p => p.y);
        int maxY = placed.Keys.Max(p => p.y);

        double viewX = 0;
        double viewY = 0;

        int cellPitchX = outerW + gap;
        int cellPitchY = outerH + 1;
        int viewW = 3 * outerW + 2 * gap;
        int viewH = 3 * outerH + 2;
        // Title, two hints, the view, one overflow row for scrolling, then the footer. Stays inside ScreenRows.
        const int mapTop = 3;
        int footerY = mapTop + viewH + 1;
        int rowCount = footerY + 1;
        int arm = EquippedArmorRating(state);

        var panelCache = new Dictionary<(int x, int y), string[]>();
        string[] BlankPanel()
        {
            string blankLine = new string(' ', outerW);
            var p = new string[outerH];
            for (int i = 0; i < outerH; i++)
                p[i] = blankLine;
            return p;
        }

        string[] BoxFor((int x, int y) cell)
        {
            if (panelCache.TryGetValue(cell, out var cached))
                return cached;
            if (!placed.TryGetValue(cell, out var room))
                return panelCache[cell] = BlankPanel();
            bool isCurrent = room.Id.Equals(state.CurrentRoom.Id, StringComparison.OrdinalIgnoreCase);
            return panelCache[cell] = AdventureLayout.BuildRoomPanel(
                terminal,
                room,
                outerW,
                isCurrentRoom: isCurrent,
                throneRoomOpen: state.ThroneRoomOpen,
                uniformHalls: true,
                rooms: allRooms,
                markPlayer: isCurrent);
        }

        void DrawMapFrame(double cx, double cy)
        {
            string mapTitle = AdventureLayout.BuildTitleBarFirstRow(
                terminal, "== Map ==", state, AdventureLayout.ScreenWidth, arm);
            var buffer = ScreenBuffer.ForGameLayout(
                rowCount, terminal, console, Math.Max(AdventureLayout.ScreenWidth, terminal.VisibleLength(mapTitle)));
            buffer.DrawText(
                0,
                0,
                mapTitle);
            buffer.DrawText(
                0,
                1,
                terminal.Muted(
                    "Color is threat: cyan safe, green easy, yellow moderate, red hard. Your room is bold."));
            buffer.DrawText(
                0,
                2,
                terminal.Muted(
                    console.SupportsHeldDirection
                        ? "Hold WASD / arrows to scroll · Esc back"
                        : "WASD / arrows scroll · Esc back"));

            // Camera in text cells; fractional parts are drawn as sub-cell pixel shifts when the host supports it.
            (int baseRow, double rowFraction) = SplitCameraCell((cy - viewRadius) * cellPitchY);
            (int baseCol, double colFraction) = SplitCameraCell((cx - viewRadius) * cellPitchX);

            int clipBottom = mapTop + viewH + (rowFraction > 0 ? 1 : 0);
            int clipRight = indent + viewW + (colFraction > 0 ? 1 : 0);

            foreach (var (cell, _) in placed)
            {
                (int rx, int ry) = cell;
                int screenX = indent + rx * cellPitchX - baseCol;
                int screenY = mapTop + ry * cellPitchY - baseRow;

                if (screenX + outerW <= indent || screenX >= clipRight)
                    continue;
                if (screenY + outerH <= mapTop || screenY >= clipBottom)
                    continue;

                string[] panel = BoxFor(cell);
                for (int line = 0; line < outerH; line++)
                {
                    int y = screenY + line;
                    if (y < mapTop || y >= clipBottom)
                        continue;

                    int drawX = screenX;
                    string text = panel[line];
                    int skip = 0;
                    if (drawX < indent)
                    {
                        skip = indent - drawX;
                        drawX = indent;
                    }

                    int maxW = clipRight - drawX;
                    if (maxW <= 0)
                        continue;
                    if (skip > 0 || terminal.VisibleLength(text) > maxW)
                        text = SliceVisible(text, skip, maxW);

                    buffer.DrawText(drawX, y, text);
                }
            }

            // Corridors in the gaps, the same doorway halls as the room card.
            foreach (var (cell, room) in placed)
            {
                int screenX = indent + cell.x * cellPitchX - baseCol;
                int screenY = mapTop + cell.y * cellPitchY - baseRow;
                if (placed.TryGetValue((cell.x + 1, cell.y), out Room? east) && RoomsJoin(room, east, 'e', 'w'))
                {
                    DrawMapText(screenX + outerW, screenY + 1, AdventureLayout.BuildMapSideHall(terminal, room, east, 3), gap);
                    DrawMapText(screenX + outerW, screenY + 2, AdventureLayout.BuildMapSideHall(terminal, room, east, 4), gap);
                }

                if (placed.TryGetValue((cell.x, cell.y + 1), out Room? south) && RoomsJoin(room, south, 's', 'n'))
                {
                    DrawMapText(
                        screenX,
                        screenY + outerH,
                        AdventureLayout.BuildMapNorthSouthHall(terminal, room, south, outerW),
                        outerW);
                }

                DrawStairGap(room, 'e', screenX + outerW, screenY);
                DrawStairGap(room, 'w', screenX - gap, screenY);
            }

            buffer.DrawText(0, footerY, terminal.EscBackHint());
            console.SetSmoothScrollRegion(mapTop, viewH, rowFraction, indent, viewW, colFraction);
            buffer.RenderToConsole();

            void DrawStairGap(Room room, char direction, int x, int y)
            {
                string? upper = AdventureLayout.MapStairBeside(terminal, room, direction, upperRow: true, allRooms);
                if (upper != null)
                    DrawMapText(x, y + 1, upper, gap);

                string? lower = AdventureLayout.MapStairBeside(terminal, room, direction, upperRow: false, allRooms);
                if (lower != null)
                    DrawMapText(x, y + 2, lower, gap);
            }

            void DrawMapText(int x, int y, string text, int width)
            {
                if (y < mapTop || y >= clipBottom || width <= 0)
                    return;

                int drawX = x;
                int skip = 0;
                if (drawX < indent)
                {
                    skip = indent - drawX;
                    drawX = indent;
                }

                int maxW = Math.Min(width - skip, clipRight - drawX);
                if (maxW <= 0)
                    return;
                if (skip > 0 || terminal.VisibleLength(text) > maxW)
                    text = SliceVisible(text, skip, maxW);

                buffer.DrawText(drawX, y, text);
            }
        }

        static bool RoomsJoin(Room from, Room to, char forward, char back) =>
            Leads(from, forward, to) || Leads(to, back, from);

        static bool Leads(Room room, char dir, Room dest)
        {
            if (room.Exits is null || !room.Exits.TryGetValue(dir.ToString(), out string? id))
                return false;

            return id.Equals(dest.Id, StringComparison.OrdinalIgnoreCase);
        }

        (int whole, double fraction) SplitCameraCell(double cells)
        {
            if (!console.SupportsSubCellScroll)
                return ((int)Math.Round(cells), 0);

            int whole = (int)Math.Floor(cells);
            double fraction = cells - whole;
            if (fraction > 0.999)
                return (whole + 1, 0);
            if (fraction < 0.001)
                return (whole, 0);
            return (whole, fraction);
        }

        void AnimateMapScroll(double fromX, double fromY, double toX, double toY)
        {
            if (console.IsOutputRedirected || (fromX == toX && fromY == toY))
            {
                DrawMapFrame(toX, toY);
                return;
            }

            const int frames = 20;
            const int frameDelayMs = 16;
            for (int f = 1; f <= frames; f++)
            {
                double t = f / (double)frames;
                t = 1 - (1 - t) * (1 - t); // ease-out
                double cx = fromX + (toX - fromX) * t;
                double cy = fromY + (toY - fromY) * t;
                DrawMapFrame(cx, cy);
                Thread.Sleep(frameDelayMs);
            }
        }

        try
        {
            RunMapScrollLoop();
        }
        finally
        {
            ClearSmoothScroll();
        }

        void RunMapScrollLoop()
        {
            DrawMapFrame(viewX, viewY);

            if (console.SupportsHeldDirection && !console.IsInputRedirected)
            {
                RunHeldMapScroll();
                return;
            }

            RunSteppedMapScroll();
        }

        void RunHeldMapScroll()
        {
            const int frameDelayMs = 8;
            const double roomsPerSecond = 1.75;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double last = clock.Elapsed.TotalSeconds;

            while (true)
            {
                while (console.TryReadKey(out var key))
                {
                    if (key.Key == ConsoleKey.Escape)
                        return;
                }

                double now = clock.Elapsed.TotalSeconds;
                double dt = Math.Min(now - last, 0.05);
                last = now;

                if (console.TryGetHeldDirection(out int dx, out int dy))
                {
                    // Equal on-screen speed on both axes: measure distance in column widths.
                    double rowInColumns = console.CellHeightToWidthRatio;
                    double columnsPerSecond = roomsPerSecond * cellPitchX;
                    double len = Math.Sqrt(dx * dx + dy * dy);
                    double travel = columnsPerSecond * dt / len;
                    double nextX = Math.Clamp(viewX + dx * travel / cellPitchX, minX, maxX);
                    double nextY = Math.Clamp(viewY + dy * travel / (cellPitchY * rowInColumns), minY, maxY);
                    if (nextX != viewX || nextY != viewY)
                    {
                        viewX = nextX;
                        viewY = nextY;
                        DrawMapFrame(viewX, viewY);
                    }
                }

                Thread.Sleep(frameDelayMs);
            }
        }

        void RunSteppedMapScroll()
        {
            while (true)
            {
                if (!TryReadMapScroll(out int dx, out int dy))
                    return;

                double nextX = Math.Clamp(viewX + dx, minX, maxX);
                double nextY = Math.Clamp(viewY + dy, minY, maxY);
                if (nextX == viewX && nextY == viewY)
                    continue;

                AnimateMapScroll(viewX, viewY, nextX, nextY);
                viewX = nextX;
                viewY = nextY;
            }
        }
    }

    /// <summary>Visible-column slice of <paramref name="s"/>, preserving leading SGR so mid-panel clips keep color.</summary>
    private string SliceVisible(string s, int startVisible, int maxVisible)
    {
        if (maxVisible <= 0)
            return "";
        if (startVisible < 0)
            startVisible = 0;

        var sb = new StringBuilder();
        int vis = 0;
        bool emitting = startVisible == 0;
        bool cutShort = false;
        string pendingOpen = "";

        for (int i = 0; i < s.Length;)
        {
            if (s[i] == '\x1b' && i + 1 < s.Length && s[i + 1] == '[')
            {
                int start = i;
                i += 2;
                while (i < s.Length && s[i] != 'm')
                    i++;
                if (i >= s.Length)
                    break;

                string seq = s.Substring(start, i - start + 1);
                i++;
                if (seq == terminal.Reset)
                    pendingOpen = "";
                else
                    pendingOpen += seq;

                if (emitting)
                    sb.Append(seq);
                continue;
            }

            if (vis < startVisible)
            {
                vis++;
                i++;
                if (vis != startVisible)
                    continue;

                emitting = true;
                if (pendingOpen.Length > 0)
                    sb.Append(pendingOpen);
                continue;
            }

            if (vis - startVisible >= maxVisible)
            {
                cutShort = true;
                break;
            }

            sb.Append(s[i]);
            vis++;
            i++;
        }

        if (terminal.UseAnsi && cutShort)
            sb.Append(terminal.Reset);

        return sb.ToString();
    }

    /// <summary>
    /// Reads one map-scroll input. Returns <see langword="false"/> when the user backs out (Esc / esc).
    /// On success, <paramref name="dx"/>/<paramref name="dy"/> is a unit pan in map coordinates.
    /// </summary>
    private bool TryReadMapScroll(out int dx, out int dy)
    {
        dx = 0;
        dy = 0;

        if (console.IsInputRedirected)
        {
            while (true)
            {
                var line = console.ReadLine();
                if (line is null)
                    return false;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string t = line.Trim().ToLowerInvariant();
                if (t is "esc" or "escape")
                    return false;

                if (t is "w" or "n" or "up")
                {
                    dy = -1;
                    return true;
                }

                if (t is "s" or "down")
                {
                    dy = 1;
                    return true;
                }

                if (t is "a" or "left")
                {
                    dx = -1;
                    return true;
                }

                if (t is "d" or "e" or "right")
                {
                    dx = 1;
                    return true;
                }
            }
        }

        while (true)
        {
            var key = console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Escape)
                return false;

            if (key.Key == ConsoleKey.UpArrow || char.ToLowerInvariant(key.KeyChar) is 'w' or 'n')
            {
                dy = -1;
                return true;
            }

            if (key.Key == ConsoleKey.DownArrow || char.ToLowerInvariant(key.KeyChar) == 's')
            {
                dy = 1;
                return true;
            }

            if (key.Key == ConsoleKey.LeftArrow || char.ToLowerInvariant(key.KeyChar) == 'a')
            {
                dx = -1;
                return true;
            }

            if (key.Key == ConsoleKey.RightArrow || char.ToLowerInvariant(key.KeyChar) is 'd' or 'e')
            {
                dx = 1;
                return true;
            }
        }
    }

    private List<MenuItem> BuildMenuItems(
        IReadOnlyDictionary<string, Monster> monstersById,
        GameState state,
        Action exit)
    {
        var items = new List<MenuItem>();

        var groundStacks = GameStateGroundOps.GetStacksInCurrentRoom(state);
        if (groundStacks.Count > 0)
        {
            string groundList = string.Join(
                ", ",
                groundStacks.Select(FormatGroundStackLine));
            items.Add(new MenuItem
            {
                Text = $"(G)round - {groundList}",
                Key = 'g',
                Action = () => RunPickUpScreen(state),
            });
        }

        if (state.CurrentRoom.AllowSleep)
        {
            items.Add(new MenuItem
            {
                Text = "(R)est at the inn",
                Key = 'r',
                Action = () => RunSleepAtInn(state),
                BlankLineAfter = true,
            });
        }

        if (state.CurrentRoom.AllowShop)
        {
            items.Add(new MenuItem
            {
                Text = "(T)rade at the shop",
                Key = 't',
                Action = () => RunShopScreen(state),
                BlankLineAfter = true,
            });
        }

        items.Add(new MenuItem
        {
            Text = "(I)nventory",
            Key = 'i',
            Action = () => RunInventoryScreen(state),
        });
        items.Add(new MenuItem
        {
            Text = "(C)haracter",
            Key = 'c',
            Action = () => PrintCharacter(state),
        });
        items.Add(new MenuItem
        {
            Text = "(M)ap",
            Key = 'm',
            Action = () => PrintMapScreen(state),
        });
        items.Add(new MenuItem
        {
            Text = "(F)ight",
            Key = 'f',
            Action = () => RunFightEncounter(state, EncounterPoolFor(state, monstersById)),
        });
        items.Add(new MenuItem
        {
            Text = state.EncountersEnabled ? "Enc(O)unters on" : "Enc(O)unters off",
            Key = 'o',
            Action = () => state.EncountersEnabled = !state.EncountersEnabled,
        });
        items.Add(new MenuItem
        {
            Text = "De(B)ug",
            Key = 'b',
            Action = () => RunDebugScreen(state),
        });
        items.Add(new MenuItem
        {
            Text = "e(X)it",
            Key = 'x',
            Action = exit,
        });
        return items;
    }

    /// <summary>
    /// Maps player movement keys to exit keys on <see cref="Room.Exits"/> (n/e/s/w).
    /// Arrows and WASD: up/W north, left/A west, down/S south, right/D east.
    /// Also accepts N, E, S as compass initials; west is A only (W is north).
    /// </summary>
    private static bool TryParseCompassMovement(ConsoleKeyInfo key, out char compassExitKey)
    {
        switch (key.Key)
        {
            case ConsoleKey.UpArrow:
                compassExitKey = 'n';
                return true;
            case ConsoleKey.RightArrow:
                compassExitKey = 'e';
                return true;
            case ConsoleKey.DownArrow:
                compassExitKey = 's';
                return true;
            case ConsoleKey.LeftArrow:
                compassExitKey = 'w';
                return true;
        }

        return TryParseCompassMovementKey(key.KeyChar, out compassExitKey);
    }

    private static bool TryParseCompassMovementKey(char input, out char compassExitKey)
    {
        compassExitKey = default;
        switch (char.ToLowerInvariant(input))
        {
            case 'w':
            case 'n':
                compassExitKey = 'n';
                return true;
            case 'd':
            case 'e':
                compassExitKey = 'e';
                return true;
            case 's':
                compassExitKey = 's';
                return true;
            case 'a':
                compassExitKey = 'w';
                return true;
            default:
                return false;
        }
    }

    /// <summary>After entering a room via movement, percent chance (0–100) to start a fight from that room’s encounter list.</summary>
    private const int RandomEncounterChancePercent = 35;

    private bool TryNavigateCompass(
        char internalDirection,
        IReadOnlyDictionary<string, Room> roomsById,
        IReadOnlyList<Room> allRooms,
        GameState state,
        IReadOnlyDictionary<string, Monster> monstersById)
    {
        if (internalDirection is not ('n' or 'e' or 's' or 'w'))
            return false;

        var room = state.CurrentRoom;
        if (room.Exits is null ||
            !room.Exits.TryGetValue(internalDirection.ToString(), out var destId))
            return false;

        if (!roomsById.TryGetValue(destId.ToLowerInvariant(), out var destRoom))
            return false;

        if (ThroneDoor.IsSealed(state, destRoom))
        {
            state.EntranceNotice = "The doors to the Baron's Hall are barred. The lock is cut for a warden's key.";
            if (ThroneDoor.HoldsKey(state))
                state.EntranceNotice = "The doors to the Baron's Hall are barred. Use the warden's key on this lock.";
            return false;
        }

        Room leavingRoom = state.CurrentRoom;
        var oldRoomPanel = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            leavingRoom,
            allRooms,
            AdventureLayout.MainRoomOuterWidth,
            state.ThroneRoomOpen,
            AdventureLayout.MainViewNeighborPeekRows,
            AdventureLayout.MainViewRoomPanelRows);
        state.CurrentRoom = destRoom;

        var menuAfterMove = BuildMenuItems(monstersById, state, static () => { });
        int bodyHeight = AdventureLayout.MainViewBodyHeight(
            AdventureLayout.BuildMainViewLeftPanelLines(
                terminal,
                state,
                menuAfterMove,
                AdventureLayout.MapPanelOuterWidth).Count,
            MiniMap.RowCount(allRooms));
        AnimateRoomSlide(
            oldRoomPanel,
            AdventureLayout.BuildMainViewRoomViewport(
                terminal,
                state.CurrentRoom,
                allRooms,
                AdventureLayout.MainRoomOuterWidth,
                state.ThroneRoomOpen,
                AdventureLayout.MainViewNeighborPeekRows,
                AdventureLayout.MainViewRoomPanelRows),
            leavingRoom,
            state,
            internalDirection,
            allRooms,
            menuAfterMove,
            bodyHeight);
        if (state.VictoryPending)
            return true;

        MaybeRandomEncounterAfterRoomEntry(state, monstersById);
        return true;
    }

    private void MaybeRandomEncounterAfterRoomEntry(GameState state, IReadOnlyDictionary<string, Monster> monstersById)
    {
        if (!state.EncountersEnabled)
            return;

        List<Monster> pool = EncounterPoolFor(state, monstersById);
        if (pool.Count == 0)
            return;

        if (!ThroneDoor.IsThroneRoom(state.CurrentRoom)
            && _random.Next(100) >= RandomEncounterChancePercent)
            return;

        RunFightEncounter(state, pool);
    }

    private int EquippedWeaponSlotAttackBonus(GameState state)
    {
        if (state.EquippedWeaponId is null)
            return 0;
        return manipulativeStore.Get(state.EquippedWeaponId)?.AttackBonus ?? 0;
    }

    private int EquippedArmorRating(GameState state)
    {
        int sum = 0;
        if (state.EquippedHelmetId is not null)
            sum += manipulativeStore.Get(state.EquippedHelmetId)?.Armor ?? 0;
        if (state.EquippedBodyArmorId is not null)
            sum += manipulativeStore.Get(state.EquippedBodyArmorId)?.Armor ?? 0;
        return sum;
    }

    private int EquippedHelmetSlotAttackBonus(GameState state)
    {
        if (state.EquippedHelmetId is null)
            return 0;
        return manipulativeStore.Get(state.EquippedHelmetId)?.AttackBonus ?? 0;
    }

    private static List<Monster> EncounterPoolFor(
        GameState state,
        IReadOnlyDictionary<string, Monster> monstersById)
    {
        List<Monster> pool = ResolveEncounterMonsters(state.CurrentRoom, monstersById);
        if (!state.GameWon)
            return pool;

        return pool.Where(monster => !ThroneDoor.IsAshBaron(monster)).ToList();
    }

    private static List<Monster> ResolveEncounterMonsters(Room room, IReadOnlyDictionary<string, Monster> monstersById)
    {
        if (room.EncounterMonsterIds is null || room.EncounterMonsterIds.Count == 0)
            return [];

        var list = new List<Monster>();
        foreach (string rawId in room.EncounterMonsterIds)
        {
            if (monstersById.TryGetValue(rawId.ToLowerInvariant(), out Monster? m))
                list.Add(m);
        }

        return list;
    }

    private void RunFightEncounter(GameState state, IReadOnlyList<Monster> encounterPool)
    {
        if (encounterPool.Count == 0)
        {
            ClearConsole();
            WriteFullWidthTitleBar("== Fight ==", state);
            console.WriteLine();
            console.WriteLine(terminal.Muted("Nothing stirs worth crossing blades with here."));
            console.WriteLine();
            PauseForContinue();
            return;
        }

        var monster = encounterPool[_random.Next(encounterPool.Count)];
        int monsterHp = monster.HitPoints;
        var battleLog = new List<string>();
        bool showIntro = true;
        _fightLogShown = null;

        while (monsterHp > 0 && state.HitPoints > 0)
        {
            AnimateFightLog(monster, state, monsterHp, battleLog, showIntro);
            var left = BuildFightLeftColumn(
                monster,
                state,
                battleLog,
                showIntro,
                EquippedArmorRating(state),
                EquippedHelmetSlotAttackBonus(state));
            PresentTitleAndTwoColumnPanel(
                "== Fight ==",
                state,
                left,
                FightMonsterPortraitPanelBuilder.Build(terminal, monsterImageStore, monsterHp, monster),
                rightPanelTopOffset: 0,
                blankLinesAfterTitle: 1,
                trailingBlankLine: false);

            var key = char.ToLowerInvariant(ReadInputChar());
            if (key == 'r')
            {
                if (ThroneDoor.IsAshBaron(monster))
                    RetreatFromThrone(state);
                return;
            }

            if (key == 'w')
            {
                PresentFightVictory(state, monster);
                return;
            }

            if (key == 'd')
            {
                showIntro = false;
                AppendBattleLog(battleLog, "You give in.");
                state.HitPoints = 0;
                PresentFightDefeat(state, monster, monsterHp, battleLog);
                return;
            }

            if (key != 'a')
                continue;

            showIntro = false;

            bool playerActsFirst = state.Dexterity > monster.Dexterity;
            if (state.Dexterity == monster.Dexterity)
                playerActsFirst = _random.Next(2) == 0;

            if (playerActsFirst)
            {
                if (TryCompletePlayerAttack(state, monster, ref monsterHp, battleLog))
                    return;
                if (TryCompleteMonsterAttack(state, monster, monsterHp, battleLog))
                    return;
            }
            else
            {
                if (TryCompleteMonsterAttack(state, monster, monsterHp, battleLog))
                    return;
                if (TryCompletePlayerAttack(state, monster, ref monsterHp, battleLog))
                    return;
            }

            AppendBattleLog(battleLog, "");
        }
    }

    /// <summary>Brief silhouette flash on portrait art only (HP/name stay normal); ends on full color.</summary>
    private void FlashMonsterPortraitOnHit(
        IReadOnlyList<string> leftAfterStrike,
        int monsterHp,
        Monster monster,
        GameState fightState)
    {
        void Frame(bool silhouetteArt)
        {
            PresentTitleAndTwoColumnPanel(
                "== Fight ==",
                fightState,
                leftAfterStrike,
                FightMonsterPortraitPanelBuilder.Build(terminal, monsterImageStore, monsterHp, monster, silhouetteArt),
                rightPanelTopOffset: 0,
                blankLinesAfterTitle: 1,
                trailingBlankLine: false);
            console.FlushOutput();
        }

        if (!terminal.UseAnsi)
        {
            Frame(silhouetteArt: false);
            return;
        }

        Frame(silhouetteArt: true);
        Thread.Sleep(85);
        Frame(silhouetteArt: false);
        Thread.Sleep(55);
        Frame(silhouetteArt: true);
        Thread.Sleep(85);
        Frame(silhouetteArt: false);
    }

    /// <summary>
    /// The portrait rattles left and right, then settles. Same motion as a classic battle sprite's attack.
    /// </summary>
    private void ShakeMonsterPortrait(
        string title,
        GameState state,
        IReadOnlyList<string> left,
        IReadOnlyList<string> portrait)
    {
        if (!console.SupportsSubCellScroll || console.IsOutputRedirected || portrait.Count == 0)
            return;

        ReadOnlySpan<double> steps = [0.22, -0.22, 0.4, -0.4, 0.22, -0.22, 0];
        for (int i = 0; i < steps.Length; i++)
        {
            PresentTitleAndTwoColumnPanel(
                title,
                state,
                left,
                portrait,
                rightPanelTopOffset: 0,
                blankLinesAfterTitle: 1,
                trailingBlankLine: false,
                portraitShiftColumns: steps[i]);
            if (i + 1 < steps.Length)
                Thread.Sleep(40);
        }
    }

    /// <summary>Player attacks; returns true if the fight ended (victory).</summary>
    private bool TryCompletePlayerAttack(
        GameState state,
        Monster monster,
        ref int monsterHp,
        List<string> battleLog)
    {
        int weaponBonus = EquippedWeaponSlotAttackBonus(state) + EquippedHelmetSlotAttackBonus(state);
        AttackResolution res = CombatMath.ResolveAttack(
            _random,
            state.Strength,
            state.Dexterity,
            weaponBonus,
            monster.Dexterity);

        if (!res.Hit)
        {
            AppendBattleLog(battleLog, "You miss.");
            return false;
        }

        monsterHp -= res.Damage;
        AppendBattleLog(battleLog, $"You hit for {res.Damage} damage.");

        if (!console.IsOutputRedirected)
        {
            AnimateFightLog(monster, state, monsterHp, battleLog, showIntro: false);
            var leftAfterStrike = BuildFightLeftColumn(
                monster,
                state,
                battleLog,
                showIntro: false,
                EquippedArmorRating(state),
                EquippedHelmetSlotAttackBonus(state));
            FlashMonsterPortraitOnHit(leftAfterStrike, monsterHp, monster, state);
        }

        if (monsterHp > 0)
            return false;

        return PresentFightVictory(state, monster);
    }

    /// <summary>Award loot and show the victory panel; returns true so callers can exit the fight loop.</summary>
    private bool PresentFightVictory(GameState state, Monster monster)
    {
        int goldFound = _random.Next(3, 11);
        state.Gold += goldFound;
        int xpGain = monster.GetExperienceReward();
        IReadOnlyList<string> levelUpLines = PlayerLeveling.GainExperience(state, xpGain, terminal);
        var victoryLeft = new List<string>
        {
            terminal.Ok($"The {monster.Name} falls."),
            "",
            terminal.Muted($"You scrape up {goldFound} gold among the debris."),
            terminal.Muted($"You gain {xpGain} experience."),
        };
        if (levelUpLines.Count > 0)
            victoryLeft.Add("");

        int levelUpWrap = AdventureLayout.LeftColumnWidth;
        foreach (string line in levelUpLines)
        {
            foreach (string w in AdventureLayout.WrapText(terminal.StripAnsi(line), levelUpWrap))
                victoryLeft.Add(terminal.Ok(w));
        }

        if (_random.NextDouble() < 0.35)
        {
            state.Inventory.Add(KnownManipulativeIds.Apple);
            victoryLeft.Add("");
            victoryLeft.Add(terminal.Ok("The monster has dropped an apple."));
        }

        victoryLeft.Add("");
        int victoryArtRows = monsterImageStore.Lines(monster.Id).Count();
        PresentTitleAndTwoColumnPanel(
            "== Fight ==",
            state,
            victoryLeft,
            FightMonsterPortraitPanelBuilder.Build(terminal, monsterImageStore, 0, monster, deathCrossPortraitArtRows: victoryArtRows),
            rightPanelTopOffset: 0,
            blankLinesAfterTitle: 1,
            trailingBlankLine: true);
        PauseForContinue();
        if (ThroneDoor.IsAshBaron(monster))
        {
            state.GameWon = true;
            state.VictoryPending = true;
        }
        return true;
    }

    /// <summary>Monster attacks; returns true if the fight ended (defeat).</summary>
    private bool TryCompleteMonsterAttack(
        GameState state,
        Monster monster,
        int monsterHp,
        List<string> battleLog)
    {
        if (console.SupportsSubCellScroll && !console.IsOutputRedirected)
        {
            var posing = BuildFightLeftColumn(
                monster,
                state,
                battleLog,
                showIntro: false,
                EquippedArmorRating(state),
                EquippedHelmetSlotAttackBonus(state));
            ShakeMonsterPortrait(
                "== Fight ==",
                state,
                posing,
                FightMonsterPortraitPanelBuilder.Build(terminal, monsterImageStore, monsterHp, monster));
        }

        AttackResolution res = CombatMath.ResolveAttack(
            _random,
            monster.Strength,
            monster.Dexterity,
            monster.AttackBonus,
            state.Dexterity);

        if (!res.Hit)
        {
            AppendBattleLog(battleLog, $"The {monster.Name} misses.");
            return false;
        }

        int rolled = res.Damage;
        int armorRating = EquippedArmorRating(state);
        int damage = CombatMath.ApplyArmorToIncomingDamage(rolled, armorRating);
        int absorbed = rolled - damage;

        state.HitPoints = Math.Max(0, state.HitPoints - damage);
        string hitLine = absorbed > 0
            ? $"The {monster.Name} hits you for {damage} damage ({absorbed} absorbed by your armor)."
            : $"The {monster.Name} hits you for {damage} damage.";
        AppendBattleLog(battleLog, hitLine);

        if (state.HitPoints > 0)
            return false;

        PresentFightDefeat(state, monster, monsterHp, battleLog);
        return true;
    }

    private void PresentFightDefeat(GameState state, Monster monster, int monsterHp, List<string> battleLog)
    {
        int defeatLogW = AdventureLayout.LeftColumnWidth;
        var defeatLeft = new List<string>();
        defeatLeft.AddRange(
            BuildFightLogDisplayLines(showIntro: false, monster, defeatLogW, battleLog, FightDefeatLogMaxVisibleLines));
        if (battleLog.Count > 0)
            defeatLeft.Add("");
        defeatLeft.Add("");
        PresentTitleAndTwoColumnPanel(
            "== Fight ==",
            state,
            defeatLeft,
            FightMonsterPortraitPanelBuilder.Build(terminal, monsterImageStore, monsterHp, monster),
            rightPanelTopOffset: 0,
            blankLinesAfterTitle: 1,
            trailingBlankLine: false);
        console.WriteLine();
        console.WriteLine(terminal.Combat("Everything goes dark…"));
        if (ThroneDoor.IsAshBaron(monster))
            console.WriteLine(terminal.Muted("The baron does not follow. You wake at the gate, bruised and alone."));
        else
            console.WriteLine(terminal.Muted("You wake later, bruised and alone. Someone dragged you clear."));

        int goldLost = state.Gold / 2;
        state.Gold -= goldLost;
        state.CurrentRoom = state.InitialRoom;
        string place = state.InitialRoom.Name;
        if (goldLost > 0)
        {
            console.WriteLine(
                terminal.Muted(
                    $"You find yourself back at {place}. Half your gold is gone ({goldLost} lost, {state.Gold} left)."));
        }
        else
        {
            console.WriteLine(terminal.Muted($"You find yourself back at {place}, empty-pursed as before."));
        }

        state.HitPoints = Math.Max(1, state.MaxHitPoints / 4);
        console.WriteLine();
        PauseForContinue();
    }

    private void RetreatFromThrone(GameState state)
    {
        Room? hall = roomStore.LoadAll()
            .FirstOrDefault(room => ThroneDoor.IsGreatHall(room));
        if (hall is null)
            return;

        state.CurrentRoom = hall;
        state.EntranceNotice = "You fall back through the doors of the Baron's Hall.";
    }

    /// <summary>Log lines kept on the defeat screen, which also prints the wake-up text below the log.</summary>
    private const int FightDefeatLogMaxVisibleLines = 8;

    /// <summary>
    /// Log rows on the fight screen: whatever fits under the header within <see cref="AdventureLayout.ScreenRows"/>
    /// (title bar, header, blank before the log, trailing blank).
    /// </summary>
    private static int FightLogMaxVisibleLines(int headerRows) =>
        Math.Max(4, AdventureLayout.ScreenRows - 2 - headerRows - 2);

    /// <summary>Intro (optional) plus battle log entries as screen lines (wrap + round blanks), trimmed from the top when over <paramref name="maxLines"/>.</summary>
    private List<string> BuildFightLogDisplayLines(
        bool showIntro,
        Monster monster,
        int wrapWidth,
        IReadOnlyList<string> battleLog,
        int maxLines)
    {
        var buffer = BuildFightLogFullLines(showIntro, monster, wrapWidth, battleLog);
        if (buffer.Count > maxLines)
            buffer.RemoveRange(0, buffer.Count - maxLines);

        return buffer;
    }

    /// <summary>Fight log lines currently on screen (untrimmed), so the next change can animate from them.</summary>
    private List<string>? _fightLogShown;

    /// <summary>
    /// Reveals newly added fight log lines one at a time; once the log is full, older lines slide up off the top
    /// (sub-row smooth on pixel hosts). Leaves the screen on the final layout's log.
    /// </summary>
    private void AnimateFightLog(Monster monster, GameState state, int monsterHp, List<string> battleLog, bool showIntro)
    {
        int w = AdventureLayout.LeftColumnWidth;
        var full = BuildFightLogFullLines(showIntro, monster, w, battleLog);
        var prev = _fightLogShown;
        _fightLogShown = full;

        if (console.IsOutputRedirected || prev is null)
            return;

        bool isPrefix = prev.Count <= full.Count && prev.SequenceEqual(full.Take(prev.Count));
        int from = isPrefix ? prev.Count : 0;
        int to = full.Count;
        if (to <= from)
            return;

        const double linesPerSecond = 10;
        const int frameDelayMs = 16;
        var header = BuildFightLeftColumnHeader(EquippedArmorRating(state), EquippedHelmetSlotAttackBonus(state));
        int max = FightLogMaxVisibleLines(header.Count);
        int logRow = 2 + header.Count + 1; // title rows, header, blank before the log
        var portrait = FightMonsterPortraitPanelBuilder.Build(terminal, monsterImageStore, monsterHp, monster);
        bool subCell = console.SupportsSubCellScroll;

        void Frame(double c)
        {
            double top = Math.Max(0, c - max);
            int baseTop = (int)Math.Floor(top);
            double frac = subCell ? top - baseTop : 0;
            int visibleEnd = Math.Min(full.Count, (int)Math.Ceiling(c));
            int windowEnd = Math.Min(visibleEnd, baseTop + max + (frac > 0 ? 1 : 0));

            var left = new List<string>(header) { "" };
            left.AddRange(full.Skip(baseTop).Take(windowEnd - baseTop));
            if (windowEnd - baseTop <= max)
                left.Add("");

            console.SetSmoothScrollRegion(logRow, max, frac, 0, w, 0);
            PresentTitleAndTwoColumnPanel(
                "== Fight ==",
                state,
                left,
                portrait,
                rightPanelTopOffset: 0,
                blankLinesAfterTitle: 1,
                trailingBlankLine: false);
        }

        try
        {
            double duration = (to - from) / linesPerSecond;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                double t = Math.Min(1, clock.Elapsed.TotalSeconds / duration);
                double c = from + (to - from) * t;
                if (!subCell)
                    c = Math.Floor(c);
                Frame(c);
                if (t >= 1)
                    break;
                Thread.Sleep(frameDelayMs);
            }
        }
        finally
        {
            ClearSmoothScroll();
        }
    }

    /// <summary>Intro (optional) plus every battle log entry as screen lines (wrap + round blanks), untrimmed.</summary>
    private List<string> BuildFightLogFullLines(
        bool showIntro,
        Monster monster,
        int wrapWidth,
        IReadOnlyList<string> battleLog)
    {
        var buffer = new List<string>();
        if (showIntro)
        {
            string nameForWrap = monster.Name.Replace(" ", "\u00A0", StringComparison.Ordinal);
            string plainIntro = ThroneDoor.IsAshBaron(monster)
                ? $"The {nameForWrap} rises from the high seat. {monster.Blurb}"
                : $"Something stirs — a {nameForWrap}! {monster.Blurb}";
            foreach (string rawLine in AdventureLayout.WrapText(plainIntro, wrapWidth))
            {
                string line = rawLine.Replace("\u00A0", " ", StringComparison.Ordinal);
                int idx = line.IndexOf(monster.Name, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    buffer.Add(
                        terminal.Muted(line[..idx])
                        + terminal.Combat(monster.Name)
                        + terminal.Muted(line[(idx + monster.Name.Length)..]));
                    continue;
                }

                buffer.Add(terminal.Muted(line));
            }

            buffer.AddRange(
                AdventureLayout.WrapText(monster.FormatThreatSummary(), wrapWidth).Select(terminal.Muted));
        }

        foreach (string entry in battleLog)
        {
            if (entry.Length == 0)
            {
                buffer.Add("");
                continue;
            }

            buffer.AddRange(AdventureLayout.WrapText(entry, wrapWidth).Select(terminal.Muted));
        }

        return buffer;
    }

    private List<string> BuildFightLeftColumn(
        Monster monster,
        GameState state,
        List<string> battleLog,
        bool showIntro,
        int defenderArmorRating,
        int helmetSlotAttackBonus)
    {
        int w = AdventureLayout.LeftColumnWidth;
        var left = BuildFightLeftColumnHeader(defenderArmorRating, helmetSlotAttackBonus);
        int maxLogLines = FightLogMaxVisibleLines(left.Count);
        if (showIntro || battleLog.Count > 0)
        {
            left.Add("");
            left.AddRange(BuildFightLogDisplayLines(showIntro, monster, w, battleLog, maxLogLines));
        }

        left.Add("");
        return left;
    }

    /// <summary>Fight left column above the log: armor/helmet notes, blank, then the action menu.</summary>
    private List<string> BuildFightLeftColumnHeader(int defenderArmorRating, int helmetSlotAttackBonus)
    {
        int w = AdventureLayout.LeftColumnWidth;
        var left = new List<string>();
        if (defenderArmorRating > 0)
        {
            string armorPlain =
                $"Armor {defenderArmorRating}: each enemy hit loses up to {defenderArmorRating} damage (min. 1 per hit).";
            left.AddRange(AdventureLayout.WrapText(armorPlain, w).Select(terminal.Muted));
        }

        if (helmetSlotAttackBonus != 0)
        {
            string sign = helmetSlotAttackBonus > 0 ? "+" : "";
            string helmetPlain =
                $"Attack {sign}{helmetSlotAttackBonus} from helmet — stacks with weapon on each hit you land.";
            left.AddRange(AdventureLayout.WrapText(helmetPlain, w).Select(terminal.Muted));
        }

        left.Add("");
        left.Add(AdventureLayout.FormatMenuLine(terminal, "(A)ttack", 'a', w));
        left.Add(AdventureLayout.FormatMenuLine(terminal, "(R)un", 'r', w));
        left.Add(AdventureLayout.FormatMenuLine(terminal, "(D)ie", 'd', w));
        left.Add(AdventureLayout.FormatMenuLine(terminal, "(W)in", 'w', w));
        return left;
    }

    private static void AppendBattleLog(List<string> battleLog, string line) => battleLog.Add(line);

    private ConsoleKeyInfo ReadCommandKey()
    {
        if (console.IsInputRedirected)
        {
            char c = ReadInputChar();
            return new ConsoleKeyInfo(c, ConsoleKey.None, false, false, false);
        }

        while (true)
        {
            while (console.TryReadPointer() is not null)
            {
            }

            var key = console.ReadKey(intercept: true);
            while (console.TryReadPointer() is not null)
            {
            }

            if (key.Key is ConsoleKey.UpArrow or ConsoleKey.DownArrow or ConsoleKey.LeftArrow or ConsoleKey.RightArrow)
                return key;
            if (key.KeyChar != '\0' && !char.IsWhiteSpace(key.KeyChar))
                return key;
        }
    }

    private char ReadInputChar()
    {
        if (console.IsInputRedirected)
        {
            while (true)
            {
                var line = console.ReadLine();
                if (line is null)
                    return 'x';
                if (line.Length > 0)
                    return line[0];
            }
        }

        while (true)
        {
            var key = console.ReadKey(intercept: true);
            if (key.KeyChar != '\0' && !char.IsWhiteSpace(key.KeyChar))
                return key.KeyChar;
        }
    }
}
