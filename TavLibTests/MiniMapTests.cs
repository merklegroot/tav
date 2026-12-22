using Tav;
using Tav.Models;
using Xunit;

namespace Tav.Tests;

public class MiniMapTests
{
    [Fact]
    public void Build_shows_a_three_room_window_with_exits_between_rooms()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        var terminal = new Terminal(new ConsoleWrapper());
        string[] lines = MiniMap.Build(terminal, rooms, entrance, AdventureLayout.MapPanelOuterWidth);

        Assert.Equal(MiniMapRows, lines.Select(terminal.StripAnsi).ToArray());
        Assert.Equal(lines.Length, MiniMap.RowCount(rooms));
    }

    [Fact]
    public void Build_shifts_the_window_toward_the_player()
    {
        var rooms = new RoomStore().LoadAll();
        Room throne = rooms.Single(r => r.Id == "throne_room");
        var terminal = new Terminal(new ConsoleWrapper());
        string[] lines = MiniMap.Build(terminal, rooms, throne, AdventureLayout.MapPanelOuterWidth);

        Assert.Equal(
            [
                "┌──────────────┐",
                "│     ☺ o>     │",
                "│     │ │      │",
                "│     o─o      │",
                "│     │        │",
                "│     o o─o    │",
                "└──────────────┘",
            ],
            lines.Select(terminal.StripAnsi).ToArray());
    }

    [Fact]
    public void Build_paints_only_the_current_room_in_the_you_are_here_color()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = MiniMap.Build(terminal, rooms, entrance, AdventureLayout.MapPanelOuterWidth);

        Assert.StartsWith("\x1b[90m┌", lines[0], StringComparison.Ordinal);
        string row = lines[3];
        Assert.Contains("\x1b[38;5;214m☺", row, StringComparison.Ordinal);
        Assert.Equal(1, CountOf(row, "\x1b[38;5;214m☺"));
        Assert.Contains("\x1b[32mo", row, StringComparison.Ordinal);
        Assert.Contains("\x1b[36mo", row, StringComparison.Ordinal);
        Assert.Contains("\x1b[36m\x1b[218m\x1b[32m─", row, StringComparison.Ordinal);
        Assert.Contains("\x1b[32m\x1b[218m\x1b[32m─", row, StringComparison.Ordinal);
        Assert.DoesNotContain("\x1b[2m\x1b[37m─", row, StringComparison.Ordinal);
    }

    [Fact]
    public void Travel_matches_the_settled_map_at_both_ends()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        Room gatehouse = rooms.Single(r => r.Id == "gatehouse");
        var terminal = new Terminal(new AlwaysAnsiConsole());

        Assert.Equal(
            MiniMap.Build(terminal, rooms, entrance, AdventureLayout.MapPanelOuterWidth),
            MiniMap.BuildTravel(terminal, rooms, entrance, gatehouse, 0, AdventureLayout.MapPanelOuterWidth).Lines);
        Assert.Equal(
            MiniMap.Build(terminal, rooms, gatehouse, AdventureLayout.MapPanelOuterWidth),
            MiniMap.BuildTravel(terminal, rooms, entrance, gatehouse, 1, AdventureLayout.MapPanelOuterWidth).Lines);
    }

    [Fact]
    public void Travel_east_lights_the_link_without_scrolling_the_window()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        Room courtyard = rooms.Single(r => r.Id == "courtyard");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] settled = MiniMap.Build(terminal, rooms, entrance, AdventureLayout.MapPanelOuterWidth);
        MiniMapTravel mid = MiniMap.BuildTravel(
            terminal, rooms, entrance, courtyard, 0.5, AdventureLayout.MapPanelOuterWidth);

        Assert.Equal(0, mid.OffsetRows, 3);
        Assert.Equal(0, mid.OffsetColumns, 3);
        Assert.NotEqual(settled.Select(terminal.StripAnsi), mid.Lines.Select(terminal.StripAnsi));
        AssertSmileyOnHall(terminal, mid.Lines[3], "│   o─o☺o      │");
        MiniMapTravel early = MiniMap.BuildTravel(
            terminal, rooms, entrance, courtyard, 0.15, AdventureLayout.MapPanelOuterWidth);
        MiniMapTravel late = MiniMap.BuildTravel(
            terminal, rooms, entrance, courtyard, 0.9, AdventureLayout.MapPanelOuterWidth);
        AssertSmileyOnHall(terminal, early.Lines[3], "│   o─o☺o      │");
        AssertSmileyOnHall(terminal, late.Lines[3], "│   o─o☺o      │");
    }

    [Fact]
    public void Travel_north_scrolls_the_window_and_lights_the_pipe()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        Room gatehouse = rooms.Single(r => r.Id == "gatehouse");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] from = MiniMap.Build(terminal, rooms, entrance, AdventureLayout.MapPanelOuterWidth);
        string[] to = MiniMap.Build(terminal, rooms, gatehouse, AdventureLayout.MapPanelOuterWidth);
        MiniMapTravel mid = MiniMap.BuildTravel(
            terminal, rooms, entrance, gatehouse, 0.5, AdventureLayout.MapPanelOuterWidth);

        Assert.Equal(0, mid.OffsetRows, 3);
        Assert.NotEqual(from.Select(terminal.StripAnsi), mid.Lines.Select(terminal.StripAnsi));
        Assert.NotEqual(to.Select(terminal.StripAnsi), mid.Lines.Select(terminal.StripAnsi));
        Assert.Contains("\x1b[38;5;214m☺", string.Join('\n', mid.Lines), StringComparison.Ordinal);
        MiniMapTravel early = MiniMap.BuildTravel(
            terminal, rooms, entrance, gatehouse, 0.15, AdventureLayout.MapPanelOuterWidth);
        MiniMapTravel late = MiniMap.BuildTravel(
            terminal, rooms, entrance, gatehouse, 0.9, AdventureLayout.MapPanelOuterWidth);
        Assert.Contains("\x1b[38;5;214m☺", string.Join('\n', early.Lines), StringComparison.Ordinal);
        Assert.Contains("\x1b[38;5;214m☺", string.Join('\n', late.Lines), StringComparison.Ordinal);
        Assert.NotEqual(early.Lines.Select(terminal.StripAnsi), late.Lines.Select(terminal.StripAnsi));
        Assert.NotEqual(to.Select(terminal.StripAnsi), late.Lines.Select(terminal.StripAnsi));
    }

    [Fact]
    public void Stair_travel_fades_the_minimap_instead_of_sliding_it()
    {
        var rooms = new RoomStore().LoadAll();
        Room kitchen = rooms.Single(r => r.Id == "kitchen");
        Room cellar = rooms.Single(r => r.Id == "cellar");
        var terminal = new Terminal(new ConsoleWrapper());
        int width = AdventureLayout.MapPanelOuterWidth;

        MiniMapTravel down = MiniMap.BuildTravel(terminal, rooms, kitchen, cellar, 0.5, width);
        Assert.Equal(0.5, down.Fade);
        Assert.False(down.FadeShrinks);
        Assert.Equal(0, down.OffsetRows);
        Assert.Equal(0, down.OffsetColumns);
        Assert.Equal(
            MiniMap.Build(terminal, rooms, kitchen, width).Select(terminal.StripAnsi),
            down.Lines.Select(terminal.StripAnsi));
        Assert.Equal(
            MiniMap.Build(terminal, rooms, cellar, width).Select(terminal.StripAnsi),
            down.FadeLines.Select(terminal.StripAnsi));

        MiniMapTravel up = MiniMap.BuildTravel(terminal, rooms, cellar, kitchen, 0.4, width);
        Assert.Equal(0.4, up.Fade);
        Assert.True(up.FadeShrinks);
        Assert.Equal(
            MiniMap.Build(terminal, rooms, cellar, width).Select(terminal.StripAnsi),
            up.Lines.Select(terminal.StripAnsi));
        Assert.Equal(
            MiniMap.Build(terminal, rooms, kitchen, width).Select(terminal.StripAnsi),
            up.FadeLines.Select(terminal.StripAnsi));
    }

    private static readonly string[] MiniMapRows =
    [
        "┌──────────────┐",
        "│     o o─o    │",
        "│     │ │      │",
        "│   o─☺─o      │",
        "│   │          │",
        "│   o          │",
        "└──────────────┘",
    ];

    private static void AssertSmileyOnHall(Terminal terminal, string row, string stripped)
    {
        Assert.Equal(stripped, terminal.StripAnsi(row));
        Assert.Contains("\x1b[38;5;214m☺", row, StringComparison.Ordinal);
        Assert.DoesNotContain("\x1b[1m\x1b[32m─", row, StringComparison.Ordinal);
    }

    private static int CountOf(string text, string needle)
    {
        int count = 0;
        int at = 0;
        while ((at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
        {
            count++;
            at += needle.Length;
        }

        return count;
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
