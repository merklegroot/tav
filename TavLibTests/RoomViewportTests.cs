using Tav;
using Tav.Models;
using Xunit;

namespace Tav.Tests;

public class RoomViewportTests
{
    [Fact]
    public void Entrance_shows_exit_arrows_instead_of_a_room_border()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            entrance,
            rooms,
            AdventureLayout.MapPanelOuterWidth);

        Assert.Equal(
            [
                "                ",
                "                ",
                "        ↑       ",
                "                ",
                " ←            → ",
                "                ",
                "                ",
                "                ",
            ],
            lines.Select(terminal.StripAnsi).ToArray());

        Assert.DoesNotContain("─", string.Join('\n', lines.Select(terminal.StripAnsi)), StringComparison.Ordinal);
        Assert.DoesNotContain("Keep", string.Join('\n', lines.Select(terminal.StripAnsi)), StringComparison.Ordinal);
        Assert.Contains("\x1b[97m↑", lines[2], StringComparison.Ordinal);
        Assert.Contains("\x1b[97m←", lines[4], StringComparison.Ordinal);
        Assert.Contains("\x1b[97m→", lines[4], StringComparison.Ordinal);
        Assert.DoesNotContain("↓", string.Join('\n', lines.Select(terminal.StripAnsi)), StringComparison.Ordinal);

        string[] wide = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            entrance,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, wide.Length);
        Assert.Equal(AdventureLayout.MainRoomOuterWidth, terminal.VisibleLength(wide[2]));
        Assert.Equal('↑', terminal.StripAnsi(wide[2]).Trim()[0]);
        Assert.DoesNotContain("Keep Entrance", string.Join('\n', wide.Select(terminal.StripAnsi)), StringComparison.Ordinal);
        Assert.Contains("←", terminal.StripAnsi(wide[9]), StringComparison.Ordinal);
        Assert.Contains("→", terminal.StripAnsi(wide[9]), StringComparison.Ordinal);
        Assert.DoesNotContain("↓", string.Join('\n', wide.Select(terminal.StripAnsi)), StringComparison.Ordinal);
    }

    [Fact]
    public void Shop_peeks_only_north()
    {
        var rooms = new RoomStore().LoadAll();
        Room shop = rooms.Single(r => r.Id == "shop");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            shop,
            rooms,
            AdventureLayout.MapPanelOuterWidth);

        Assert.DoesNotContain("─", terminal.StripAnsi(string.Join('\n', lines)), StringComparison.Ordinal);
        Assert.Contains("↑", terminal.StripAnsi(string.Join('\n', lines)), StringComparison.Ordinal);
        Assert.DoesNotContain("Roadside Shop", terminal.StripAnsi(string.Join('\n', lines)), StringComparison.Ordinal);

        Room throne = rooms.Single(r => r.Id == "throne_room");
        string throneCard = string.Join('\n', AdventureLayout.BuildRoomPanel(terminal, throne, 14, isCurrentRoom: true));
        Assert.Contains("\x1b[210;0;12;500;12mBaron's Hall\x1b[211m", throneCard, StringComparison.Ordinal);

        string[] wide = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            shop,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, wide.Length);
        Assert.Equal(AdventureLayout.MainRoomOuterWidth, terminal.VisibleLength(wide[2]));
        Assert.DoesNotContain("Roadside", string.Join('\n', wide.Select(terminal.StripAnsi)), StringComparison.Ordinal);
        Assert.Contains("↑", string.Join('\n', wide.Select(terminal.StripAnsi)), StringComparison.Ordinal);
        Assert.DoesNotContain("Inn", string.Join('\n', wide.Select(terminal.StripAnsi)), StringComparison.Ordinal);
        Assert.DoesNotContain("Roadside Inn", string.Join('\n', wide.Select(terminal.StripAnsi)), StringComparison.Ordinal);

        string[] left = AdventureLayout.BuildMainViewLeftLines(
            terminal,
            shop,
            rooms,
            [],
            AdventureLayout.MainRoomOuterWidth);
        Assert.Equal(21, left.Length);
        Assert.Equal(new string(' ', AdventureLayout.MainRoomOuterWidth), terminal.StripAnsi(left[0]));
        Assert.DoesNotContain("Roadside", string.Join('\n', left.Select(terminal.StripAnsi)), StringComparison.Ordinal);
        Assert.Contains("↑", string.Join('\n', left.Select(terminal.StripAnsi)), StringComparison.Ordinal);

        string[] right = AdventureLayout.BuildMainViewRightLines(
            terminal,
            shop,
            rooms,
            AdventureLayout.MapPanelOuterWidth,
            ["(I)nventory"]);
        Assert.Equal(21, right.Length);
        Assert.Equal("", terminal.StripAnsi(right[0]).Trim());
        Assert.Equal("(I)nventory", terminal.StripAnsi(right[AdventureLayout.MainViewRightColumnLeadRows]).Trim());
        Assert.Contains("☺", terminal.StripAnsi(string.Join('\n', right)), StringComparison.Ordinal);
        Assert.DoesNotContain("(W)", terminal.StripAnsi(string.Join('\n', right)), StringComparison.Ordinal);
    }

    [Fact]
    public void Sealed_throne_door_puts_a_lock_in_the_door_gap()
    {
        var rooms = new RoomStore().LoadAll();
        Room hall = rooms.Single(r => r.Id == "great_hall");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] open = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            hall,
            rooms,
            AdventureLayout.MapPanelOuterWidth);
        string[] barred = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            hall,
            rooms,
            AdventureLayout.MapPanelOuterWidth,
            throneRoomOpen: false);

        Assert.DoesNotContain("┐ ┌", terminal.StripAnsi(string.Join('\n', open)), StringComparison.Ordinal);
        Assert.Contains("↑", terminal.StripAnsi(string.Join('\n', open)), StringComparison.Ordinal);
        Assert.Contains("→", terminal.StripAnsi(string.Join('\n', open)), StringComparison.Ordinal);
        Assert.Contains("↓", terminal.StripAnsi(string.Join('\n', open)), StringComparison.Ordinal);
        Assert.DoesNotContain(ThroneDoor.MapMark, terminal.StripAnsi(string.Join('\n', open)));

        Assert.DoesNotContain("┐ ┌", terminal.StripAnsi(string.Join('\n', barred)), StringComparison.Ordinal);
        Assert.DoesNotContain("↑", terminal.StripAnsi(string.Join('\n', barred)), StringComparison.Ordinal);
        Assert.Contains("→", terminal.StripAnsi(string.Join('\n', barred)), StringComparison.Ordinal);
        Assert.Contains("↓", terminal.StripAnsi(string.Join('\n', barred)), StringComparison.Ordinal);
        Assert.Contains(ThroneDoor.MapMark, terminal.StripAnsi(string.Join('\n', barred)));
        Assert.Contains("\x1b[97m" + ThroneDoor.MapMark, string.Join('\n', barred), StringComparison.Ordinal);

        Room throne = rooms.Single(r => r.Id == "throne_room");
        string[] fromThrone = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            throne,
            rooms,
            AdventureLayout.MapPanelOuterWidth,
            throneRoomOpen: false);
        Assert.DoesNotContain("┐ ┌", terminal.StripAnsi(string.Join('\n', fromThrone)), StringComparison.Ordinal);
        Assert.DoesNotContain("↓", terminal.StripAnsi(string.Join('\n', fromThrone)), StringComparison.Ordinal);
        Assert.Contains(ThroneDoor.MapMark, terminal.StripAnsi(string.Join('\n', fromThrone)));
        Assert.Contains("\x1b[97m" + ThroneDoor.MapMark, string.Join('\n', fromThrone), StringComparison.Ordinal);

        string mapWall = terminal.StripAnsi(string.Join(
            '\n',
            AdventureLayout.BuildRoomPanel(terminal, hall, AdventureLayout.MapPanelOuterWidth, throneRoomOpen: false)));
        Assert.Contains($"┘{ThroneDoor.MapMark}└", mapWall, StringComparison.Ordinal);
        Assert.Equal(1, mapWall.Count(c => c == ThroneDoor.MapMark));
    }

    [Fact]
    public void Main_view_omits_the_room_description_and_keeps_the_menu()
    {
        var rooms = new RoomStore().LoadAll();
        Room hall = rooms.Single(r => r.Id == "great_hall");
        var state = new GameState(hall, [])
        {
            EntranceNotice = "The throne-room doors are barred. Use the warden's key on this lock.",
        };
        var terminal = new Terminal(new AlwaysAnsiConsole());
        MenuItem[] menu = MainMenu();

        string[] barred = AdventureLayout.BuildMainViewLeftPanelLines(
            terminal,
            state,
            menu,
            AdventureLayout.MapPanelOuterWidth).ToArray();
        string barredText = terminal.StripAnsi(string.Join('\n', barred));
        Assert.True(barred.Length <= AdventureLayout.MainViewBodyRows);
        Assert.DoesNotContain("Timbers", barredText, StringComparison.Ordinal);
        Assert.DoesNotContain("(I)nventory", barredText, StringComparison.Ordinal);
        string common = terminal.StripAnsi(string.Join(
            '\n',
            AdventureLayout.BuildMainViewCommonMenuLines(terminal, menu, AdventureLayout.MainRoomOuterWidth)));
        Assert.Contains("(I)nventory", common, StringComparison.Ordinal);
        Assert.DoesNotContain("Floor:", barredText, StringComparison.Ordinal);
        string title = terminal.StripAnsi(
            AdventureLayout.BuildAdventureTitleRow(terminal, state, AdventureLayout.ScreenWidth, equippedArmorRating: 0));
        int nameAt = title.IndexOf("Great Hall", StringComparison.Ordinal);
        int floorAt = title.IndexOf("Floor: Ground", StringComparison.Ordinal);
        Assert.True(nameAt >= 0 && floorAt > nameAt);
        Assert.Equal("  ", title[(nameAt + "Great Hall".Length)..floorAt]);
        Assert.True(floorAt < title.IndexOf('█'));
        Assert.InRange(terminal.VisibleLength(title), 1, AdventureLayout.ScreenWidth);
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        string entranceTitle = terminal.StripAnsi(
            AdventureLayout.BuildAdventureTitleRow(
                terminal,
                new GameState(entrance, []),
                AdventureLayout.ScreenWidth,
                equippedArmorRating: 0));
        Assert.Contains("Keep Entrance", entranceTitle, StringComparison.Ordinal);
        Assert.Contains("Floor: Ground", entranceTitle, StringComparison.Ordinal);
        Assert.True(entranceTitle.IndexOf("Floor: Ground", StringComparison.Ordinal)
                    > entranceTitle.IndexOf("Keep Entrance", StringComparison.Ordinal));
        Assert.InRange(terminal.VisibleLength(entranceTitle), 1, AdventureLayout.ScreenWidth);
        Assert.Contains("warden's key", barredText, StringComparison.Ordinal);
        state.CurrentRoom = hall;
        Assert.Equal(1000, AdventureLayout.LockedDoorNoticeBrightness(0));
        Assert.Equal(1000, AdventureLayout.LockedDoorNoticeBrightness(0.5));
        Assert.Equal(1000, AdventureLayout.LockedDoorNoticeBrightness(1));
        int firstDip = AdventureLayout.LockedDoorNoticeBrightness(0.25);
        Assert.Equal(firstDip, AdventureLayout.LockedDoorNoticeBrightness(0.75));
        Assert.InRange(firstDip, 500, 700);

        string dimmed = string.Join(
            '\n',
            AdventureLayout.BuildMainViewLeftPanelLines(
                terminal,
                state,
                menu,
                AdventureLayout.MapPanelOuterWidth,
                firstDip));
        Assert.Contains($"\x1b[93;213;{firstDip}m", dimmed, StringComparison.Ordinal);
        Assert.All(
            barred,
            line => Assert.True(terminal.VisibleLength(line) <= AdventureLayout.MapPanelOuterWidth));

        state.CurrentRoom = rooms.Single(r => r.Id == "castle_entrance");
        state.EntranceNotice = null;
        string openText = terminal.StripAnsi(string.Join(
            '\n',
            AdventureLayout.BuildMainViewLeftPanelLines(
                terminal,
                state,
                menu,
                AdventureLayout.MapPanelOuterWidth)));
        Assert.DoesNotContain("Cold stone", openText, StringComparison.Ordinal);
        Assert.DoesNotContain("(M)ap", openText, StringComparison.Ordinal);
        Assert.True(openText.Split('\n').Length <= AdventureLayout.MainViewBodyRows);
    }

    [Fact]
    public void Adventure_menu_and_mini_map_line_up_with_the_title_bar()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        var state = new GameState(entrance, []);
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] menuLines = AdventureLayout.BuildMainViewLeftPanelLines(
            terminal,
            state,
            MainMenu(),
            AdventureLayout.MapPanelOuterWidth).ToArray();
        string[] right = AdventureLayout.BuildMainViewRightLines(
            terminal,
            entrance,
            rooms,
            AdventureLayout.AdventureRightColumnWidth,
            menuLines);

        Assert.Equal(AdventureLayout.ScreenWidth, AdventureLayout.RightPanelStartX + AdventureLayout.AdventureRightColumnWidth);
        Assert.All(right, line => Assert.Equal(AdventureLayout.AdventureRightColumnWidth, terminal.VisibleLength(line)));

        string rightText = terminal.StripAnsi(string.Join('\n', right));
        string map = terminal.StripAnsi(right[^1]);
        Assert.DoesNotContain("(I)nventory", rightText, StringComparison.Ordinal);
        Assert.Equal('└', map[AdventureLayout.AdventureRightColumnIndent]);
        Assert.Equal('┘', map[AdventureLayout.AdventureRightColumnIndent + AdventureLayout.MapPanelOuterWidth - 1]);

        string[] left = AdventureLayout.BuildMainViewLeftLines(
            terminal,
            entrance,
            rooms,
            AdventureLayout.BuildMainViewCommonMenuLines(terminal, MainMenu(), AdventureLayout.MainRoomOuterWidth),
            AdventureLayout.MainRoomOuterWidth);
        string bottom = terminal.StripAnsi(string.Join('\n', left[^AdventureLayout.MainViewCommonMenuRows..]));
        Assert.Contains("(I)nventory", bottom, StringComparison.Ordinal);
        Assert.Contains("e(X)it", bottom, StringComparison.Ordinal);
        Assert.DoesNotContain("(G)round", bottom, StringComparison.Ordinal);
    }

    [Fact]
    public void Room_specific_options_stay_on_the_right()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        var state = new GameState(entrance, []);
        var terminal = new Terminal(new AlwaysAnsiConsole());
        MenuItem[] menu =
        [
            new() { Text = "(G)round - apple", Key = 'g', Action = static () => { } },
            new() { Text = "(R)est at the inn", Key = 'r', Action = static () => { } },
            ..MainMenu(),
        ];
        string[] specific = AdventureLayout.BuildMainViewLeftPanelLines(
            terminal,
            state,
            menu,
            AdventureLayout.MapPanelOuterWidth).ToArray();
        string specificText = terminal.StripAnsi(string.Join('\n', specific));
        Assert.Contains("(G)round", specificText, StringComparison.Ordinal);
        Assert.Contains("(R)est", specificText, StringComparison.Ordinal);
        Assert.DoesNotContain("(I)nventory", specificText, StringComparison.Ordinal);

        string[] right = AdventureLayout.BuildMainViewRightLines(
            terminal,
            entrance,
            rooms,
            AdventureLayout.AdventureRightColumnWidth,
            specific);
        Assert.Equal("", terminal.StripAnsi(right[0]).Trim());
        Assert.Contains("(G)round", terminal.StripAnsi(right[AdventureLayout.MainViewRightColumnLeadRows]), StringComparison.Ordinal);

        string common = terminal.StripAnsi(string.Join(
            '\n',
            AdventureLayout.BuildMainViewCommonMenuLines(terminal, menu, AdventureLayout.MainRoomOuterWidth)));
        Assert.Contains("(I)nventory", common, StringComparison.Ordinal);
        Assert.DoesNotContain("(G)round", common, StringComparison.Ordinal);
        Assert.DoesNotContain("(R)est", common, StringComparison.Ordinal);
    }

    private static MenuItem[] MainMenu() =>
    [
        new() { Text = "(I)nventory", Key = 'i', Action = static () => { } },
        new() { Text = "(C)haracter", Key = 'c', Action = static () => { } },
        new() { Text = "(M)ap", Key = 'm', Action = static () => { } },
        new() { Text = "(F)ight", Key = 'f', Action = static () => { } },
        new() { Text = "Enc(O)unters on", Key = 'o', Action = static () => { } },
        new() { Text = "De(B)ug", Key = 'b', Action = static () => { } },
        new() { Text = "e(X)it", Key = 'x', Action = static () => { } },
    ];

    [Fact]
    public void East_travel_starts_and_ends_on_the_settled_rooms_and_scrolls_one_column()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        Room courtyard = rooms.Single(r => r.Id == "courtyard");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] from = AdventureLayout.BuildMainViewRoomViewport(
            terminal, entrance, rooms, AdventureLayout.MapPanelOuterWidth);
        string[] to = AdventureLayout.BuildMainViewRoomViewport(
            terminal, courtyard, rooms, AdventureLayout.MapPanelOuterWidth);

        string[] start = AdventureLayout.BuildRoomTravelFrame(from, to, 'e', 0, 16);
        string[] end = AdventureLayout.BuildRoomTravelFrame(
            from,
            to,
            'e',
            AdventureLayout.RoomTravelSteps('e', 16),
            16);
        Assert.Equal(from.Select(terminal.StripAnsi), start.Select(terminal.StripAnsi));
        Assert.Equal(to.Select(terminal.StripAnsi), end.Select(terminal.StripAnsi));

        string[] step = AdventureLayout.BuildRoomTravelFrame(from, to, 'e', 1, 16);
        for (int i = 0; i < from.Length; i++)
        {
            string leaving = terminal.StripAnsi(from[i]);
            string arriving = terminal.StripAnsi(to[i]);
            Assert.Equal(leaving[1..] + arriving[2], terminal.StripAnsi(step[i]));
        }
    }

    [Fact]
    public void North_travel_scrolls_the_room_above_into_the_card()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        Room gatehouse = rooms.Single(r => r.Id == "gatehouse");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] from = AdventureLayout.BuildMainViewRoomViewport(
            terminal, entrance, rooms, AdventureLayout.MapPanelOuterWidth);
        string[] to = AdventureLayout.BuildMainViewRoomViewport(
            terminal, gatehouse, rooms, AdventureLayout.MapPanelOuterWidth);

        string[] start = AdventureLayout.BuildRoomTravelFrame(from, to, 'n', 0, 16);
        string[] end = AdventureLayout.BuildRoomTravelFrame(
            from,
            to,
            'n',
            AdventureLayout.RoomTravelSteps('n', 16),
            16);
        Assert.Equal(from.Select(terminal.StripAnsi), start.Select(terminal.StripAnsi));
        Assert.Equal(to.Select(terminal.StripAnsi), end.Select(terminal.StripAnsi));

        string[] step = AdventureLayout.BuildRoomTravelFrame(from, to, 'n', 1, 16);
        RoomTravelMotion mid = AdventureLayout.BuildRoomTravelMotion(from, to, 'n', 0.1, 16);
        Assert.Equal(0.5, mid.OffsetRows, 3);
        Assert.Equal(0, mid.OffsetColumns, 3);
        Assert.Equal(step.Select(terminal.StripAnsi), mid.Lines.Select(terminal.StripAnsi));
        Assert.False(string.IsNullOrEmpty(mid.OverflowRow));

        RoomTravelMotion east = AdventureLayout.BuildRoomTravelMotion(from, to, 'e', 0.05, 16);
        Assert.Equal(0.7, east.OffsetColumns, 3);
        Assert.Equal(0, east.OffsetRows, 3);
        Assert.Equal(from.Select(terminal.StripAnsi), east.Lines.Select(terminal.StripAnsi));
        Assert.Equal(from.Length, east.OverflowColumn.Length);

        Assert.Equal(terminal.StripAnsi(to[4]), terminal.StripAnsi(step[0]));
        Assert.Equal(terminal.StripAnsi(to[5]), terminal.StripAnsi(step[1]));
        Assert.Equal(terminal.StripAnsi(to[6]), terminal.StripAnsi(step[2]));
        Assert.Equal(terminal.StripAnsi(to[7]), terminal.StripAnsi(step[3]));
        Assert.Equal(terminal.StripAnsi(from[3]), terminal.StripAnsi(step[4]));
        Assert.Equal(terminal.StripAnsi(from[6]), terminal.StripAnsi(step[7]));

        Room cellar = rooms.Single(r => r.Id == "cellar");
        Room vault = rooms.Single(r => r.Id == "wine_vault");
        string[] cellarPanel = AdventureLayout.BuildRoomPanel(
            terminal, cellar, AdventureLayout.MapPanelOuterWidth, panelRows: AdventureLayout.MainViewRoomPanelRows);
        string[] vaultPanel = AdventureLayout.BuildRoomPanel(
            terminal, vault, AdventureLayout.MapPanelOuterWidth, panelRows: AdventureLayout.MainViewRoomPanelRows);
        string cellarNorth = terminal.StripAnsi(cellarPanel[0]);
        string vaultSouth = terminal.StripAnsi(vaultPanel[^1]);
        // The shared doorway keeps the same jamb columns on both sides of the wall.
        Assert.Equal(cellarNorth.IndexOf('┘'), vaultSouth.IndexOf('┐'));
        Assert.Equal(cellarNorth.LastIndexOf('└'), vaultSouth.LastIndexOf('┌'));
    }

    [Fact]
    public void Map_halls_line_up_with_the_room_card_doors()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        Room gatehouse = rooms.Single(r => r.Id == "gatehouse");
        Room inn = rooms.Single(r => r.Id == "inn");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        int width = AdventureLayout.MapPanelOuterWidth;

        string[] box = AdventureLayout.BuildRoomPanel(
            terminal, entrance, width, uniformHalls: true);
        string top = terminal.StripAnsi(box[0]);
        string hall = terminal.StripAnsi(AdventureLayout.BuildMapNorthSouthHall(terminal, gatehouse, entrance, width));
        int jamb = top.IndexOf('┘');
        Assert.True(jamb >= 0);
        Assert.Equal(jamb, hall.IndexOf('│'));
        Assert.Equal(jamb + 2, hall.LastIndexOf('│'));

        string colored = AdventureLayout.BuildMapNorthSouthHall(terminal, gatehouse, entrance, width);
        Assert.StartsWith(AdventureLayout.MapHallMark, colored, StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.HallSplitMark, colored, StringComparison.Ordinal);

        string side = AdventureLayout.BuildMapSideHall(terminal, inn, entrance, 3);
        Assert.Equal("──", terminal.StripAnsi(side));
        Assert.Contains("\x1b[36m\x1b[219;3m─", side, StringComparison.Ordinal);
        Assert.Contains("\x1b[32m\x1b[219;3m─", side, StringComparison.Ordinal);
    }

    [Fact]
    public void Kitchen_east_is_a_stair_down_to_the_cellar()
    {
        var rooms = new RoomStore().LoadAll();
        Room kitchen = rooms.Single(r => r.Id == "kitchen");
        Room cellar = rooms.Single(r => r.Id == "cellar");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        int width = AdventureLayout.MapPanelOuterWidth;

        Assert.Equal(-1, cellar.Level);
        Assert.Equal("Floor: -1", terminal.StripAnsi(AdventureLayout.FloorLine(terminal, cellar.Level)));
        string[] here = AdventureLayout.BuildRoomPanel(
            terminal, cellar, width, isCurrentRoom: true, uniformHalls: true, rooms: rooms, markPlayer: true);
        Assert.Contains("☺", terminal.StripAnsi(here[1]), StringComparison.Ordinal);
        Assert.Contains(Terminal.PlayerAmber + "☺", here[1], StringComparison.Ordinal);
        string[] elsewhere = AdventureLayout.BuildRoomPanel(
            terminal, kitchen, width, isCurrentRoom: false, uniformHalls: true, rooms: rooms, markPlayer: false);
        Assert.DoesNotContain("☺", string.Join('\n', elsewhere.Select(terminal.StripAnsi)), StringComparison.Ordinal);
        Assert.Equal(-1, AdventureLayout.ExitStairDelta(kitchen, 'e', rooms));
        Assert.Equal(1, AdventureLayout.ExitStairDelta(cellar, 'w', rooms));
        Assert.Equal(0, AdventureLayout.ExitStairDelta(kitchen, 's', rooms));

        string[] panel = AdventureLayout.BuildRoomPanel(
            terminal, kitchen, width, isCurrentRoom: true, uniformHalls: true, rooms: rooms);
        Assert.Equal('┐', terminal.StripAnsi(panel[1])[^1]);
        Assert.Equal(' ', terminal.StripAnsi(panel[2])[^1]);
        Assert.Contains(AdventureLayout.StairHighMark, panel[1], StringComparison.Ordinal);

        string[] view = AdventureLayout.BuildMainViewRoomViewport(terminal, kitchen, rooms, width);
        Assert.Contains("→", terminal.StripAnsi(string.Join('\n', view)), StringComparison.Ordinal);
        Assert.DoesNotContain("cellar", string.Join('\n', view.Select(terminal.StripAnsi)), StringComparison.OrdinalIgnoreCase);

        string[] tall = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            kitchen,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        Assert.Contains("→", terminal.StripAnsi(tall[9]), StringComparison.Ordinal);
        Assert.Contains("↓", terminal.StripAnsi(tall[15]), StringComparison.Ordinal);
        Assert.DoesNotContain(AdventureLayout.StairHighMark, string.Join('\n', tall), StringComparison.Ordinal);
        Assert.DoesNotContain(AdventureLayout.StairLowMark, string.Join('\n', tall), StringComparison.Ordinal);

        string? gap = AdventureLayout.MapStairBeside(terminal, kitchen, 'e', upperRow: false, rooms);
        Assert.NotNull(gap);
        Assert.Equal("└ ", terminal.StripAnsi(gap));
        Assert.Contains(AdventureLayout.StairLowMark, gap, StringComparison.Ordinal);

        string[] down = MiniMap.Build(terminal, rooms, cellar, width).Select(terminal.StripAnsi).ToArray();
        Assert.Contains(">", string.Join('\n', down), StringComparison.Ordinal);
        Assert.DoesNotContain("Kitchen", string.Join('\n', down), StringComparison.Ordinal);
    }

    [Fact]
    public void Stair_travel_reveals_the_next_floor_in_place()
    {
        var rooms = new RoomStore().LoadAll();
        Room kitchen = rooms.Single(r => r.Id == "kitchen");
        Room cellar = rooms.Single(r => r.Id == "cellar");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        int width = AdventureLayout.MapPanelOuterWidth;
        string[] kitchenView = AdventureLayout.BuildMainViewRoomViewport(terminal, kitchen, rooms, width);
        string[] cellarView = AdventureLayout.BuildMainViewRoomViewport(terminal, cellar, rooms, width);

        RoomTravelMotion start = AdventureLayout.BuildStairTravelMotion(kitchenView, cellarView, 0, goingDown: true);
        Assert.Equal(kitchenView.Select(terminal.StripAnsi), start.Lines.Select(terminal.StripAnsi));
        Assert.Equal(0, start.Fade);

        RoomTravelMotion end = AdventureLayout.BuildStairTravelMotion(kitchenView, cellarView, 1, goingDown: true);
        Assert.Equal(cellarView.Select(terminal.StripAnsi), end.Lines.Select(terminal.StripAnsi));
        Assert.Equal(0, end.Fade);

        RoomTravelMotion mid = AdventureLayout.BuildStairTravelMotion(kitchenView, cellarView, 0.5, goingDown: true);
        Assert.Equal(0, mid.OffsetColumns);
        Assert.Equal(0, mid.OffsetRows);
        Assert.Equal(0.5, mid.Fade);
        Assert.Equal(kitchenView.Select(terminal.StripAnsi), mid.Lines.Select(terminal.StripAnsi));
        Assert.Equal(cellarView.Select(terminal.StripAnsi), mid.FadeLines.Select(terminal.StripAnsi));
        Assert.False(mid.FadeShrinks);

        RoomTravelMotion up = AdventureLayout.BuildStairTravelMotion(cellarView, kitchenView, 0.4, goingDown: false);
        Assert.Equal(0, up.OffsetColumns);
        Assert.Equal(0, up.OffsetRows);
        Assert.Equal(0.4, up.Fade);
        Assert.Equal(cellarView.Select(terminal.StripAnsi), up.Lines.Select(terminal.StripAnsi));
        Assert.Equal(kitchenView.Select(terminal.StripAnsi), up.FadeLines.Select(terminal.StripAnsi));
        Assert.True(up.FadeShrinks);
    }

    private sealed class AlwaysAnsiConsole : IConsoleWrapper
    {
        public bool IsOutputRedirected => false;
        public bool IsInputRedirected => false;
        public int WindowWidth => 80;
        public bool SupportsHeldDirection => false;
        public bool SupportsSubCellScroll => false;
        public double CellHeightToWidthRatio => 2;
        public void SetCursorVisible(bool visible) { }
        public void Write(string? value) { }
        public void WriteLine(string? value) { }
        public void WriteLine() { }
        public string? ReadLine() => null;
        public ConsoleKeyInfo ReadKey(bool intercept) => default;
        public bool TryReadKey(out ConsoleKeyInfo key)
        {
            key = default;
            return false;
        }
        public bool TryGetHeldDirection(out int dx, out int dy)
        {
            dx = 0;
            dy = 0;
            return false;
        }
        public void SetSmoothScrollRegion(
            int firstRow,
            int rowCount,
            double offsetRows,
            int firstColumn,
            int columnCount,
            double offsetColumns,
            bool restoreOverflowRule = false,
            double fade = 0,
            string[]? fadeLines = null,
            bool fadeShrinks = false)
        { }
        public void FlushOutput() { }
    }
}
