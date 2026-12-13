using Tav;
using Xunit;

namespace Tav.Tests;

public class EastWestSlideColorTests
{
    [Fact]
    public void East_window_keeps_the_leaving_rooms_color()
    {
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string combined = "AAAA-BBBB";

        string start = AdventureLayout.ColorEastWestSlideWindow(
            terminal,
            combined,
            offset: 0,
            panelWidth: 4,
            east: true,
            leavingTier: 2,
            arrivingTier: 4);
        Assert.Equal("\x1b[1m\x1b[32mAAAA\x1b[0m", start);

        string mid = AdventureLayout.ColorEastWestSlideWindow(
            terminal,
            combined,
            offset: 2,
            panelWidth: 4,
            east: true,
            leavingTier: 2,
            arrivingTier: 4);
        Assert.Equal(
            "\x1b[1m\x1b[32mAA\x1b[0m\x1b[36m-\x1b[0m\x1b[1m\x1b[91mB\x1b[0m",
            mid);
    }

    [Fact]
    public void West_window_keeps_the_leaving_rooms_color()
    {
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string mid = AdventureLayout.ColorEastWestSlideWindow(
            terminal,
            "BBBB-AAAA",
            offset: 2,
            panelWidth: 4,
            east: false,
            leavingTier: 2,
            arrivingTier: 4);

        Assert.Equal(
            "\x1b[1m\x1b[91mBB\x1b[0m\x1b[36m-\x1b[0m\x1b[1m\x1b[32mA\x1b[0m",
            mid);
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
            double offsetColumns)
        { }
        public void FlushOutput() { }
    }
}
