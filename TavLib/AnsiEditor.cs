namespace Tav;

/// <summary>Debug editor for the repo's <c>.ans</c> pictures. Saves write the source files.</summary>
public class AnsiEditor(ITerminal terminal, IConsoleWrapper console)
{
    private const int CanvasTop = 3;
    private const int CanvasRows = 16;
    private const int CanvasLeft = 1;
    private const int CanvasColumns = AdventureLayout.ScreenWidth - 2;

    private readonly AnsiSource _source = new();

    public void Run()
    {
        if (!_source.Available)
        {
            DrawMessage("The ANSI files are not next to this build. Run the game from the repo.");
            Pause();
            return;
        }

        IReadOnlyList<string> files = _source.ListFiles();
        int selected = 0;
        while (true)
        {
            DrawFileList(files, selected);
            FileListChoice choice = ReadFileListChoice(files.Count, selected);
            if (choice.Leave)
                return;

            if (choice.Move is int move)
            {
                selected = Math.Clamp(move, 0, Math.Max(0, files.Count - 1));
                continue;
            }

            if (choice.Open is int open && open >= 0 && open < files.Count)
            {
                selected = open;
                Edit(files[open]);
            }
        }
    }

    private void Edit(string relativePath)
    {
        AnsiPicture picture = AnsiPicture.Parse(ReadLines(_source.ReadText(relativePath)));
        picture.EnsureSize(Math.Max(8, picture.Width), Math.Max(4, picture.Height));
        int cursorX = 0;
        int cursorY = 0;
        int scrollX = 0;
        int scrollY = 0;
        int palette = 1;
        bool dirty = false;
        string status = "";

        while (true)
        {
            KeepCursorVisible(picture, cursorX, cursorY, ref scrollX, ref scrollY);
            DrawEditor(relativePath, picture, cursorX, cursorY, scrollX, scrollY, palette, dirty, status);
            status = "";
            ConsoleKeyInfo key = ReadKey();
            if (key.Key == ConsoleKey.Escape)
            {
                if (!dirty)
                    return;

                char leave = ConfirmLeave();
                if (leave == 'd')
                    return;
                if (leave == 's')
                {
                    _source.WriteText(relativePath, picture.ToFileText());
                    return;
                }

                continue;
            }

            if (IsSave(key))
            {
                _source.WriteText(relativePath, picture.ToFileText());
                dirty = false;
                status = "Saved " + relativePath;
                continue;
            }

            if (key.Key == ConsoleKey.Tab)
            {
                palette = key.Modifiers.HasFlag(ConsoleModifiers.Shift)
                    ? (palette + Palette.Length - 1) % Palette.Length
                    : (palette + 1) % Palette.Length;
                continue;
            }

            if (key.Modifiers.HasFlag(ConsoleModifiers.Control) && char.ToLowerInvariant(key.KeyChar) == 'g')
            {
                palette = PaletteIndex(picture.Rows[cursorY][cursorX]);
                continue;
            }

            if (TryMove(key, picture, ref cursorX, ref cursorY))
                continue;

            if (key.Key is ConsoleKey.Backspace or ConsoleKey.Delete)
            {
                ClearCell(picture, cursorX, cursorY);
                dirty = true;
                if (key.Key == ConsoleKey.Backspace && cursorX > 0)
                    cursorX--;
                continue;
            }

            if (key.Key == ConsoleKey.Enter)
            {
                cursorX = 0;
                if (cursorY + 1 >= picture.Height)
                    picture.EnsureSize(picture.Width, picture.Height + 1);
                cursorY = Math.Min(cursorY + 1, picture.Height - 1);
                continue;
            }

            char glyph = key.KeyChar;
            if (glyph < ' ' || glyph == '\t' || glyph == '\r')
                continue;

            Paint(picture, cursorX, cursorY, glyph, Palette[palette]);
            dirty = true;
            if (cursorX + 1 >= picture.Width)
                picture.EnsureSize(picture.Width + 1, picture.Height);
            cursorX = Math.Min(cursorX + 1, picture.Width - 1);
        }
    }

    private void DrawFileList(IReadOnlyList<string> files, int selected)
    {
        var buffer = ScreenBuffer.ForGameLayout(AdventureLayout.ScreenRows, terminal, console);
        buffer.DrawText(0, 0, terminal.Title("== ANSI =="));
        buffer.DrawText(0, 2, terminal.Muted("Source files under TavLib/res"));
        for (int i = 0; i < files.Count && i < 16; i++)
        {
            string label = (i == selected ? "> " : "  ") + files[i];
            string line = i == selected ? terminal.Accent(label) : terminal.Muted(label);
            buffer.DrawText(0, 4 + i, line);
        }

        buffer.DrawText(0, AdventureLayout.ScreenRows - 1, terminal.EscBackHint());
        buffer.RenderToConsole();
    }

    private void DrawEditor(
        string relativePath,
        AnsiPicture picture,
        int cursorX,
        int cursorY,
        int scrollX,
        int scrollY,
        int palette,
        bool dirty,
        string status)
    {
        var buffer = ScreenBuffer.ForGameLayout(AdventureLayout.ScreenRows, terminal, console);
        string mark = dirty ? " *" : "";
        buffer.DrawText(0, 0, terminal.Title("== ANSI ==") + "  " + terminal.Muted(relativePath + mark));
        buffer.DrawText(0, 1, terminal.Muted(picture.Width + "x" + picture.Height));

        for (int row = 0; row < CanvasRows; row++)
        {
            int src = scrollY + row;
            if (src >= picture.Height)
                break;

            buffer.DrawText(CanvasLeft, CanvasTop + row, picture.RenderLine(src, scrollX, CanvasColumns));
        }

        int viewX = CanvasLeft + (cursorX - scrollX);
        int viewY = CanvasTop + (cursorY - scrollY);
        AnsiCell under = picture.Rows[cursorY][cursorX];
        char shown = under.Glyph == ' ' ? '·' : under.Glyph;
        buffer.DrawText(viewX, viewY, terminal.UseAnsi ? "\x1b[38;5;214m" + shown + "\x1b[0m" : shown.ToString());

        AnsiSwatch swatch = Palette[palette];
        string colorName = swatch.Name;
        string help = "Arrows move  Tab color  Ctrl+G pick  Ctrl+S save";
        buffer.DrawText(
            0,
            AdventureLayout.ScreenRows - 3,
            terminal.Muted($"r{cursorY + 1} c{cursorX + 1}  ") + PaintSample(swatch) + " " + terminal.Muted(colorName));
        buffer.DrawText(0, AdventureLayout.ScreenRows - 2, terminal.Muted(status.Length > 0 ? status : help));
        buffer.DrawText(0, AdventureLayout.ScreenRows - 1, terminal.EscBackHint());
        buffer.RenderToConsole();
    }

    private string PaintSample(AnsiSwatch swatch)
    {
        var cell = new AnsiCell { Glyph = '#', ColorCode = swatch.ColorCode, Dim = swatch.Dim };
        string open = cell.OpenAnsi();
        if (!terminal.UseAnsi || open.Length == 0)
            return "#";
        return open + "#" + "\x1b[0m";
    }

    private void DrawMessage(string text)
    {
        var buffer = ScreenBuffer.ForGameLayout(AdventureLayout.ScreenRows, terminal, console);
        buffer.DrawText(0, 0, terminal.Title("== ANSI =="));
        buffer.DrawText(0, 2, terminal.Warn(text));
        buffer.DrawText(0, AdventureLayout.ScreenRows - 1, terminal.EscBackHint());
        buffer.RenderToConsole();
    }

    private char ConfirmLeave()
    {
        var buffer = ScreenBuffer.ForGameLayout(AdventureLayout.ScreenRows, terminal, console);
        buffer.DrawText(0, 0, terminal.Title("== ANSI =="));
        buffer.DrawText(0, 2, terminal.Warn("Unsaved changes."));
        buffer.DrawText(0, 4, AdventureLayout.FormatMenuLine(terminal, "(S)ave and leave", 's', AdventureLayout.ScreenWidth));
        buffer.DrawText(0, 5, AdventureLayout.FormatMenuLine(terminal, "(D)iscard", 'd', AdventureLayout.ScreenWidth));
        buffer.DrawText(0, AdventureLayout.ScreenRows - 1, terminal.EscBackHint());
        buffer.RenderToConsole();

        while (true)
        {
            ConsoleKeyInfo key = ReadKey();
            if (key.Key == ConsoleKey.Escape)
                return '\0';
            char c = char.ToLowerInvariant(key.KeyChar);
            if (c is 'd' or 's')
                return c;
        }
    }

    private FileListChoice ReadFileListChoice(int count, int selected)
    {
        if (console.IsInputRedirected)
        {
            string? line = console.ReadLine();
            if (line is null)
                return FileListChoice.Back();

            string t = line.Trim().ToLowerInvariant();
            if (t is "esc" or "escape" or "q")
                return FileListChoice.Back();
            if (int.TryParse(t, out int number) && number >= 1 && number <= count)
                return FileListChoice.Pick(number - 1);
            return FileListChoice.Stay(selected);
        }

        ConsoleKeyInfo key = ReadKey();
        if (key.Key == ConsoleKey.Escape)
            return FileListChoice.Back();
        if (key.Key == ConsoleKey.UpArrow)
            return FileListChoice.Stay(Math.Max(0, selected - 1));
        if (key.Key == ConsoleKey.DownArrow)
            return FileListChoice.Stay(Math.Min(count - 1, selected + 1));
        if (key.Key == ConsoleKey.Enter)
            return FileListChoice.Pick(selected);
        if (key.KeyChar is >= '1' and <= '9')
        {
            int index = key.KeyChar - '1';
            if (index < count)
                return FileListChoice.Pick(index);
        }

        return FileListChoice.Stay(selected);
    }

    private ConsoleKeyInfo ReadKey()
    {
        if (!console.IsInputRedirected)
            return console.ReadKey(intercept: true);

        string? line = console.ReadLine();
        if (line is null)
            return new ConsoleKeyInfo('\0', ConsoleKey.Escape, false, false, false);

        string t = line.Trim().ToLowerInvariant();
        if (t is "esc" or "escape")
            return new ConsoleKeyInfo('\0', ConsoleKey.Escape, false, false, false);
        if (t is "save")
            return new ConsoleKeyInfo('s', ConsoleKey.S, false, false, true);
        if (t.Length == 1)
            return new ConsoleKeyInfo(t[0], ConsoleKey.Spacebar, false, false, false);
        return new ConsoleKeyInfo('\0', ConsoleKey.NoName, false, false, false);
    }

    private void Pause()
    {
        if (console.IsInputRedirected)
        {
            _ = console.ReadLine();
            return;
        }

        console.ReadKey(intercept: true);
    }

    private static bool IsSave(ConsoleKeyInfo key) =>
        key.Modifiers.HasFlag(ConsoleModifiers.Control) && char.ToLowerInvariant(key.KeyChar) == 's';

    private static bool TryMove(ConsoleKeyInfo key, AnsiPicture picture, ref int cursorX, ref int cursorY)
    {
        if (key.Key == ConsoleKey.LeftArrow)
        {
            cursorX = Math.Max(0, cursorX - 1);
            return true;
        }

        if (key.Key == ConsoleKey.RightArrow)
        {
            if (cursorX + 1 >= picture.Width)
                picture.EnsureSize(picture.Width + 1, picture.Height);
            cursorX = Math.Min(cursorX + 1, picture.Width - 1);
            return true;
        }

        if (key.Key == ConsoleKey.UpArrow)
        {
            cursorY = Math.Max(0, cursorY - 1);
            return true;
        }

        if (key.Key == ConsoleKey.DownArrow)
        {
            if (cursorY + 1 >= picture.Height)
                picture.EnsureSize(picture.Width, picture.Height + 1);
            cursorY = Math.Min(cursorY + 1, picture.Height - 1);
            return true;
        }

        return false;
    }

    private static void Paint(AnsiPicture picture, int x, int y, char glyph, AnsiSwatch swatch)
    {
        AnsiCell cell = picture.Rows[y][x];
        cell.Glyph = glyph;
        cell.ColorCode = swatch.ColorCode;
        cell.Dim = swatch.Dim;
    }

    private static void ClearCell(AnsiPicture picture, int x, int y)
    {
        AnsiCell cell = picture.Rows[y][x];
        cell.Glyph = ' ';
        cell.ColorCode = 0;
        cell.Dim = false;
    }

    private static void KeepCursorVisible(
        AnsiPicture picture,
        int cursorX,
        int cursorY,
        ref int scrollX,
        ref int scrollY)
    {
        if (cursorX < scrollX)
            scrollX = cursorX;
        if (cursorX >= scrollX + CanvasColumns)
            scrollX = cursorX - CanvasColumns + 1;
        if (cursorY < scrollY)
            scrollY = cursorY;
        if (cursorY >= scrollY + CanvasRows)
            scrollY = cursorY - CanvasRows + 1;

        scrollX = Math.Clamp(scrollX, 0, Math.Max(0, picture.Width - 1));
        scrollY = Math.Clamp(scrollY, 0, Math.Max(0, picture.Height - 1));
    }

    private static int PaletteIndex(AnsiCell cell)
    {
        for (int i = 0; i < Palette.Length; i++)
        {
            if (Palette[i].ColorCode == cell.ColorCode && Palette[i].Dim == cell.Dim)
                return i;
        }

        return 0;
    }

    private static IEnumerable<string> ReadLines(string text)
    {
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) is not null)
            yield return line;
    }

    private static readonly AnsiSwatch[] Palette =
    [
        new() { Name = "default", ColorCode = 0, Dim = false },
        new() { Name = "gray", ColorCode = 90, Dim = false },
        new() { Name = "red", ColorCode = 31, Dim = false },
        new() { Name = "bright red", ColorCode = 91, Dim = false },
        new() { Name = "yellow", ColorCode = 33, Dim = false },
        new() { Name = "gold", ColorCode = 93, Dim = false },
        new() { Name = "white", ColorCode = 37, Dim = false },
        new() { Name = "bright white", ColorCode = 97, Dim = false },
        new() { Name = "green", ColorCode = 32, Dim = false },
        new() { Name = "cyan", ColorCode = 36, Dim = false },
        new() { Name = "dim", ColorCode = 0, Dim = true },
    ];

    private class FileListChoice
    {
        public bool Leave { get; init; }
        public int? Move { get; init; }
        public int? Open { get; init; }

        public static FileListChoice Back() => new() { Leave = true };
        public static FileListChoice Stay(int selected) => new() { Move = selected };
        public static FileListChoice Pick(int index) => new() { Open = index };
    }
}

/// <summary>One paint color in the ANSI editor.</summary>
public class AnsiSwatch
{
    public string Name { get; set; } = "";
    public int ColorCode { get; set; }
    public bool Dim { get; set; }
}
