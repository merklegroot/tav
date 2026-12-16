namespace Tav;

public class ConsoleWrapper : IConsoleWrapper
{
    public bool IsOutputRedirected => Console.IsOutputRedirected;

    public bool IsInputRedirected => Console.IsInputRedirected;

    public int WindowWidth => Console.WindowWidth;

    public bool SupportsHeldDirection => false;

    public bool SupportsSubCellScroll => false;

    public double CellHeightToWidthRatio => 2.0;

    public void SetCursorVisible(bool visible) => Console.CursorVisible = visible;

    public void Write(string? value) => Console.Write(value);

    public void WriteLine(string? value) => Console.WriteLine(value);

    public void WriteLine() => Console.WriteLine();

    public string? ReadLine() => Console.ReadLine();

    public ConsoleKeyInfo ReadKey(bool intercept) => Console.ReadKey(intercept);

    public bool TryReadKey(out ConsoleKeyInfo key)
    {
        key = default;
        if (IsInputRedirected)
            return false;
        if (!Console.KeyAvailable)
            return false;

        key = Console.ReadKey(intercept: true);
        return true;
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
    {
    }

    public void FlushOutput() => Console.Out.Flush();
}
