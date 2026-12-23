namespace Tav;

/// <summary>Debug editor for the repo's <c>.ans</c> pictures. Saves write the source files.</summary>
public class AnsiEditor(ITerminal terminal, IConsoleWrapper console)
{
    private const int CanvasTop = 1;
    private const int CanvasRows = 11;
    private const int CanvasLeft = 1;
    private const int CanvasColumns = AdventureLayout.ScreenWidth - 2;
    private const int CharRow = 13;
    private const int ColorRow = 18;
    private const int PaletteStep = 4;
    private const int EraserLeft = 14;
    private const int ChartLeft = 21;
    private const string ChartLabel = "chart";
    private const int DropperLeft = 28;
    private const string DropperLabel = "drop";
    private const int ChartTop = 3;
    private const int ChartGlyphLeft = 3;
    private const int ArrowRepeatDelayMs = 320;
    private const int ArrowRepeatIntervalMs = 80;
    private const char EraserStamp = '\u0001';
    private const char DropperStamp = '\u0002';
    private const string EraserLabel = "erase";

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
        List<string> categories = Categories(files);
        int categorySelected = 0;
        var fileSelected = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var repeat = new FileListRepeat();
        while (true)
        {
            DrawFileList("Categories", categories, categorySelected);
            FileListChoice categoryChoice = ReadFileListChoice(categories.Count, categorySelected, repeat);
            if (categoryChoice.Leave)
                return;

            if (categoryChoice.Move is int categoryMove)
            {
                categorySelected = Math.Clamp(categoryMove, 0, Math.Max(0, categories.Count - 1));
                continue;
            }

            if (categoryChoice.Open is not int categoryOpen || categoryOpen < 0 || categoryOpen >= categories.Count)
                continue;

            categorySelected = categoryOpen;
            string category = categories[categoryOpen];
            List<string> categoryFiles = FilesIn(files, category);
            if (!fileSelected.TryGetValue(category, out int selected))
                selected = 0;
            selected = Math.Clamp(selected, 0, Math.Max(0, categoryFiles.Count - 1));
            repeat.Direction = 0;

            while (true)
            {
                List<string> labels = categoryFiles.Select(file => Path.GetFileName(file)).ToList();
                DrawFileList(category, labels, selected);
                FileListChoice choice = ReadFileListChoice(categoryFiles.Count, selected, repeat);
                if (choice.Leave)
                    break;

                if (choice.Move is int move)
                {
                    selected = Math.Clamp(move, 0, Math.Max(0, categoryFiles.Count - 1));
                    fileSelected[category] = selected;
                    continue;
                }

                if (choice.Open is int open && open >= 0 && open < categoryFiles.Count)
                {
                    selected = open;
                    fileSelected[category] = selected;
                    Edit(categoryFiles[open]);
                    repeat.Direction = 0;
                }
            }

            repeat.Direction = 0;
        }
    }

    private static List<string> Categories(IReadOnlyList<string> files)
    {
        var categories = new List<string>();
        foreach (string file in files)
        {
            string category = CategoryOf(file);
            if (!categories.Contains(category, StringComparer.OrdinalIgnoreCase))
                categories.Add(category);
        }

        categories.Sort(StringComparer.OrdinalIgnoreCase);
        return categories;
    }

    private static List<string> FilesIn(IReadOnlyList<string> files, string category) =>
        files.Where(file => string.Equals(CategoryOf(file), category, StringComparison.OrdinalIgnoreCase)).ToList();

    private static string CategoryOf(string relativePath)
    {
        int slash = relativePath.IndexOf('/');
        if (slash < 0)
            return Path.GetFileNameWithoutExtension(relativePath);

        return relativePath[..slash];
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
        AnsiSwatch? sampled = null;
        char? stamp = null;
        bool dirty = false;
        bool painting = false;
        string status = "";
        string savedText = picture.ToFileText();
        var undo = new List<AnsiPicture>();
        var redo = new List<AnsiPicture>();

        while (true)
        {
            KeepCursorVisible(picture, cursorX, cursorY, ref scrollX, ref scrollY);
            DrawEditor(relativePath, picture, cursorX, cursorY, scrollX, scrollY, palette, sampled, stamp, dirty, status);
            console.SetCursorVisible(true);
            status = "";

            if (console.SupportsPointer)
            {
                console.WaitForInput();
                bool handledPointer = false;
                while (console.TryReadPointer() is PointerCell hit)
                {
                    if (!hit.Dragging && TryPickChart(hit.Column, hit.Row))
                    {
                        if (PickCp437(stamp) is char chartGlyph)
                            stamp = chartGlyph;
                        handledPointer = true;
                        continue;
                    }

                    HandleEditorPointer(
                        picture,
                        hit,
                        scrollX,
                        scrollY,
                        undo,
                        redo,
                        ref cursorX,
                        ref cursorY,
                        ref palette,
                        ref sampled,
                        ref stamp,
                        ref painting,
                        ref dirty);
                    handledPointer = true;
                }

                if (handledPointer)
                    continue;

                if (!console.TryReadKey(out ConsoleKeyInfo pointerKey))
                    continue;

                ApplyEditorKey(
                    relativePath,
                    picture,
                    pointerKey,
                    undo,
                    redo,
                    ref cursorX,
                    ref cursorY,
                    ref palette,
                    ref sampled,
                    ref stamp,
                    ref dirty,
                    ref status,
                    ref savedText,
                    out bool leaveFromPointer);
                if (leaveFromPointer)
                    return;
                continue;
            }

            ConsoleKeyInfo key = ReadKey();
            ApplyEditorKey(
                relativePath,
                picture,
                key,
                undo,
                redo,
                ref cursorX,
                ref cursorY,
                ref palette,
                ref sampled,
                ref stamp,
                ref dirty,
                ref status,
                ref savedText,
                out bool leave);
            if (leave)
                return;
        }
    }

    private void ApplyEditorKey(
        string relativePath,
        AnsiPicture picture,
        ConsoleKeyInfo key,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        ref int cursorX,
        ref int cursorY,
        ref int palette,
        ref AnsiSwatch? sampled,
        ref char? stamp,
        ref bool dirty,
        ref string status,
        ref string savedText,
        out bool leave)
    {
        leave = false;
        if (key.Key == ConsoleKey.Escape)
        {
            if (!dirty)
            {
                leave = true;
                return;
            }

            char choice = ConfirmLeave();
            if (choice == 'd')
            {
                leave = true;
                return;
            }

            if (choice == 's')
            {
                _source.WriteText(relativePath, picture.ToFileText());
                leave = true;
            }

            return;
        }

        if (IsUndo(key))
        {
            if (undo.Count == 0)
                return;

            redo.Add(picture.Clone());
            picture.ReplaceWith(undo[^1]);
            undo.RemoveAt(undo.Count - 1);
            cursorX = Math.Min(cursorX, picture.Width - 1);
            cursorY = Math.Min(cursorY, picture.Height - 1);
            dirty = picture.ToFileText() != savedText;
            return;
        }

        if (IsRedo(key))
        {
            if (redo.Count == 0)
                return;

            undo.Add(picture.Clone());
            picture.ReplaceWith(redo[^1]);
            redo.RemoveAt(redo.Count - 1);
            cursorX = Math.Min(cursorX, picture.Width - 1);
            cursorY = Math.Min(cursorY, picture.Height - 1);
            dirty = picture.ToFileText() != savedText;
            return;
        }

        if (IsSave(key))
        {
            savedText = picture.ToFileText();
            _source.WriteText(relativePath, savedText);
            dirty = false;
            status = "Saved " + relativePath;
            return;
        }

        if (key.Key == ConsoleKey.Tab)
        {
            sampled = null;
            palette = key.Modifiers.HasFlag(ConsoleModifiers.Shift)
                ? (palette + Palette.Length - 1) % Palette.Length
                : (palette + 1) % Palette.Length;
            return;
        }

        if (key.Modifiers.HasFlag(ConsoleModifiers.Control) && char.ToLowerInvariant(key.KeyChar) == 'g')
        {
            SampleColor(picture.Rows[cursorY][cursorX], ref palette, ref sampled);
            return;
        }

        if (key.Modifiers.HasFlag(ConsoleModifiers.Control) && char.ToLowerInvariant(key.KeyChar) == 't')
        {
            if (PickCp437(stamp) is char chartGlyph)
                stamp = chartGlyph;
            return;
        }

        if (TryMove(key, picture, ref cursorX, ref cursorY))
            return;

        if (key.Key is ConsoleKey.Backspace or ConsoleKey.Delete)
        {
            Remember(undo, redo, picture);
            ClearCell(picture, cursorX, cursorY);
            dirty = true;
            if (key.Key == ConsoleKey.Backspace && cursorX > 0)
                cursorX--;
            return;
        }

        if (key.Key == ConsoleKey.Enter)
        {
            cursorX = 0;
            if (cursorY + 1 >= picture.Height)
                picture.EnsureSize(picture.Width, picture.Height + 1);
            cursorY = Math.Min(cursorY + 1, picture.Height - 1);
            return;
        }

        char glyph = key.KeyChar;
        if (glyph < ' ' || glyph == '\t' || glyph == '\r')
            return;

        Remember(undo, redo, picture);
        Paint(picture, cursorX, cursorY, glyph, CurrentInk(palette, sampled));
        stamp = null;
        dirty = true;
        if (cursorX + 1 >= picture.Width)
            picture.EnsureSize(picture.Width + 1, picture.Height);
        cursorX = Math.Min(cursorX + 1, picture.Width - 1);
    }

    private void HandleEditorPointer(
        AnsiPicture picture,
        PointerCell hit,
        int scrollX,
        int scrollY,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        ref int cursorX,
        ref int cursorY,
        ref int palette,
        ref AnsiSwatch? sampled,
        ref char? stamp,
        ref bool painting,
        ref bool dirty)
    {
        if (!hit.Dragging)
            painting = false;

        if (!hit.Dragging && TryPickEraser(hit.Column, hit.Row))
        {
            stamp = EraserStamp;
            return;
        }

        if (!hit.Dragging && TryPickDropper(hit.Column, hit.Row))
        {
            stamp = DropperStamp;
            return;
        }

        if (!hit.Dragging && TryPickGlyph(hit.Column, hit.Row, out char glyph))
        {
            stamp = glyph;
            return;
        }

        if (!hit.Dragging && TryPickColor(hit.Column, hit.Row, out int picked))
        {
            palette = picked;
            sampled = null;
            return;
        }

        if (hit.Dragging && !painting)
            return;

        int canvasX = hit.Column - CanvasLeft + scrollX;
        int canvasY = hit.Row - CanvasTop + scrollY;
        if (hit.Row < CanvasTop || hit.Row >= CanvasTop + CanvasRows)
            return;
        if (hit.Column < CanvasLeft || hit.Column >= CanvasLeft + CanvasColumns)
            return;
        if (canvasY < 0 || canvasX < 0)
            return;

        bool erasing = stamp == EraserStamp;
        bool dropping = stamp == DropperStamp;
        if (!erasing && !dropping && (canvasX >= picture.Width || canvasY >= picture.Height))
            picture.EnsureSize(Math.Max(picture.Width, canvasX + 1), Math.Max(picture.Height, canvasY + 1));

        if (dropping)
        {
            if (canvasX >= picture.Width || canvasY >= picture.Height)
            {
                cursorX = Math.Min(canvasX, picture.Width - 1);
                cursorY = Math.Min(canvasY, picture.Height - 1);
                return;
            }

            if (hit.Dragging)
                return;

            SampleCell(picture.Rows[canvasY][canvasX], ref palette, ref sampled, ref stamp);
            cursorX = canvasX;
            cursorY = canvasY;
            return;
        }

        if (erasing)
        {
            if (canvasX >= picture.Width || canvasY >= picture.Height)
            {
                cursorX = Math.Min(canvasX, picture.Width - 1);
                cursorY = Math.Min(canvasY, picture.Height - 1);
                return;
            }

            if (!hit.Dragging)
            {
                Remember(undo, redo, picture);
                ClearCell(picture, canvasX, canvasY);
                cursorX = canvasX;
                cursorY = canvasY;
                painting = true;
                dirty = true;
                return;
            }

            EraseLine(picture, cursorX, cursorY, canvasX, canvasY);
            cursorX = canvasX;
            cursorY = canvasY;
            dirty = true;
            return;
        }

        if (stamp is not char paint)
        {
            cursorX = canvasX;
            cursorY = canvasY;
            return;
        }

        if (!hit.Dragging)
        {
            Remember(undo, redo, picture);
            Paint(picture, canvasX, canvasY, paint, CurrentInk(palette, sampled));
            cursorX = canvasX;
            cursorY = canvasY;
            painting = true;
            dirty = true;
            return;
        }

        PaintLine(picture, cursorX, cursorY, canvasX, canvasY, paint, CurrentInk(palette, sampled));
        cursorX = canvasX;
        cursorY = canvasY;
        dirty = true;
    }

    private static void PaintLine(
        AnsiPicture picture,
        int x0,
        int y0,
        int x1,
        int y1,
        char glyph,
        AnsiSwatch swatch)
    {
        int dx = Math.Abs(x1 - x0);
        int dy = Math.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1;
        int sy = y0 < y1 ? 1 : -1;
        int err = dx - dy;
        int x = x0;
        int y = y0;
        while (true)
        {
            if (x >= 0 && y >= 0 && x < picture.Width && y < picture.Height)
                Paint(picture, x, y, glyph, swatch);

            if (x == x1 && y == y1)
                return;

            int twice = err * 2;
            if (twice > -dy)
            {
                err -= dy;
                x += sx;
            }

            if (twice < dx)
            {
                err += dx;
                y += sy;
            }
        }
    }

    private static void EraseLine(AnsiPicture picture, int x0, int y0, int x1, int y1)
    {
        int dx = Math.Abs(x1 - x0);
        int dy = Math.Abs(y1 - y0);
        int sx = x0 < x1 ? 1 : -1;
        int sy = y0 < y1 ? 1 : -1;
        int err = dx - dy;
        int x = x0;
        int y = y0;
        while (true)
        {
            if (x >= 0 && y >= 0 && x < picture.Width && y < picture.Height)
                ClearCell(picture, x, y);

            if (x == x1 && y == y1)
                return;

            int twice = err * 2;
            if (twice > -dy)
            {
                err -= dy;
                x += sx;
            }

            if (twice < dx)
            {
                err += dx;
                y += sy;
            }
        }
    }

    private void DrawFileList(string heading, IReadOnlyList<string> labels, int selected)
    {
        var buffer = ScreenBuffer.ForGameLayout(AdventureLayout.ScreenRows, terminal, console);
        buffer.DrawText(0, 0, terminal.Title("== ANSI =="));
        buffer.DrawText(0, 2, terminal.Muted(heading));
        for (int i = 0; i < labels.Count && i < 16; i++)
        {
            string label = (i == selected ? "> " : "  ") + labels[i];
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
        AnsiSwatch? sampled,
        char? stamp,
        bool dirty,
        string status)
    {
        var buffer = ScreenBuffer.ForGameLayout(AdventureLayout.ScreenRows, terminal, console);
        string mark = dirty ? " *" : "";
        buffer.DrawText(0, 0, terminal.Title("== ANSI ==") + "  " + terminal.Muted(relativePath + mark));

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

        DrawGlyphPalette(buffer, stamp);
        int highlight = sampled is null ? palette : PaletteMatch(sampled);
        DrawColorPalette(buffer, highlight);

        AnsiSwatch swatch = CurrentInk(palette, sampled);
        string stampText = stamp == EraserStamp
            ? "  eraser"
            : stamp == DropperStamp
                ? "  dropper"
                : stamp is char chosen ? "  stamp " + chosen : "";
        string help = "Ctrl+Z undo  Ctrl+Y redo  glyph/color/erase/drop  Ctrl+S save";
        buffer.DrawText(
            0,
            AdventureLayout.ScreenRows - 3,
            terminal.Muted($"r{cursorY + 1} c{cursorX + 1}  ")
            + PaintSample(swatch)
            + " "
            + terminal.Muted(swatch.Name + stampText));
        buffer.DrawText(0, AdventureLayout.ScreenRows - 2, terminal.Muted(status.Length > 0 ? status : help));
        buffer.DrawText(0, AdventureLayout.ScreenRows - 1, terminal.EscBackHint());
        buffer.RenderToConsole();
    }

    private void DrawGlyphPalette(ScreenBuffer buffer, char? stamp)
    {
        for (int row = 0; row < GlyphRows.Length; row++)
        {
            string glyphs = GlyphRows[row];
            for (int i = 0; i < glyphs.Length; i++)
            {
                char glyph = glyphs[i];
                int x = 1 + i * 2;
                string text = glyph == stamp ? terminal.Accent(glyph.ToString()) : glyph.ToString();
                buffer.DrawText(x, CharRow + row, text);
            }
        }

        string eraser = stamp == EraserStamp ? terminal.Accent(EraserLabel) : terminal.Muted(EraserLabel);
        buffer.DrawText(EraserLeft, CharRow + GlyphRows.Length - 1, eraser);
        buffer.DrawText(ChartLeft, CharRow + GlyphRows.Length - 1, terminal.Muted(ChartLabel));
        string dropper = stamp == DropperStamp ? terminal.Accent(DropperLabel) : terminal.Muted(DropperLabel);
        buffer.DrawText(DropperLeft, CharRow + GlyphRows.Length - 1, dropper);
    }

    private char? PickCp437(char? stamp)
    {
        int selected = IndexOfCp437(stamp);
        while (true)
        {
            DrawCp437(selected);
            console.SetCursorVisible(false);

            if (console.SupportsPointer)
            {
                console.WaitForInput();
                bool handledPointer = false;
                while (console.TryReadPointer() is PointerCell hit)
                {
                    handledPointer = true;
                    if (hit.Dragging || !TryPickCp437(hit.Column, hit.Row, out int code))
                        continue;

                    return Cp437.Glyph(code);
                }

                if (handledPointer)
                    continue;

                if (!console.TryReadKey(out ConsoleKeyInfo pointerKey))
                    continue;

                if (ApplyCp437Key(pointerKey, ref selected, out char? picked))
                    return picked;
                continue;
            }

            if (ApplyCp437Key(ReadKey(), ref selected, out char? keyPick))
                return keyPick;
        }
    }

    private bool ApplyCp437Key(ConsoleKeyInfo key, ref int selected, out char? picked)
    {
        picked = null;
        if (key.Key == ConsoleKey.Escape)
            return true;

        if (key.Key == ConsoleKey.Enter)
        {
            picked = Cp437.Glyph(selected);
            return true;
        }

        if (key.Key == ConsoleKey.LeftArrow)
            selected = (selected + 255) % 256;
        else if (key.Key == ConsoleKey.RightArrow)
            selected = (selected + 1) % 256;
        else if (key.Key == ConsoleKey.UpArrow)
            selected = (selected + 240) % 256;
        else if (key.Key == ConsoleKey.DownArrow)
            selected = (selected + 16) % 256;

        return false;
    }

    private void DrawCp437(int selected)
    {
        var buffer = ScreenBuffer.ForGameLayout(AdventureLayout.ScreenRows, terminal, console);
        buffer.DrawText(0, 0, terminal.Title("== CP437 =="));
        buffer.DrawText(ChartGlyphLeft, ChartTop - 1, terminal.Muted("0 1 2 3 4 5 6 7 8 9 A B C D E F"));
        for (int row = 0; row < 16; row++)
        {
            buffer.DrawText(0, ChartTop + row, terminal.Muted(row.ToString("X")));
            for (int col = 0; col < 16; col++)
            {
                int code = row * 16 + col;
                char glyph = Cp437.Glyph(code);
                string shown = glyph == ' ' ? " " : glyph.ToString();
                if (code == selected)
                    shown = glyph == ' ' ? "·" : glyph.ToString();
                string text = code == selected ? terminal.Accent(shown) : shown;
                buffer.DrawText(ChartGlyphLeft + col * 2, ChartTop + row, text);
            }
        }

        char chosen = Cp437.Glyph(selected);
        string sample = chosen == ' ' ? "space" : chosen.ToString();
        buffer.DrawText(0, ChartTop + 16, terminal.Muted($"{selected:X2}  ") + sample);
        buffer.DrawText(0, AdventureLayout.ScreenRows - 2, terminal.Muted("arrows move  Enter selects"));
        buffer.DrawText(0, AdventureLayout.ScreenRows - 1, terminal.EscBackHint());
        buffer.RenderToConsole();
    }

    private static int IndexOfCp437(char? stamp)
    {
        if (stamp is not char glyph || glyph == EraserStamp || glyph == DropperStamp)
            return 0;

        for (int code = 0; code < 256; code++)
        {
            if (Cp437.Glyph(code) == glyph)
                return code;
        }

        return 0;
    }

    private static bool TryPickChart(int column, int row) =>
        row == CharRow + GlyphRows.Length - 1
        && column >= ChartLeft
        && column < ChartLeft + ChartLabel.Length;

    private static bool TryPickCp437(int column, int row, out int code)
    {
        code = 0;
        int chartRow = row - ChartTop;
        int chartCol = (column - ChartGlyphLeft) / 2;
        if (chartRow < 0 || chartRow >= 16 || column < ChartGlyphLeft || chartCol < 0 || chartCol >= 16)
            return false;

        code = chartRow * 16 + chartCol;
        return true;
    }

    private void DrawColorPalette(ScreenBuffer buffer, int palette)
    {
        for (int i = 0; i < Palette.Length; i++)
        {
            var cell = new AnsiCell { Glyph = '█', ColorCode = Palette[i].ColorCode, Dim = Palette[i].Dim };
            string open = cell.OpenAnsi();
            string block = !terminal.UseAnsi
                ? "##"
                : (open.Length > 0 ? open + "██" + "\x1b[0m" : "██");
            if (!terminal.UseAnsi)
                block = i == palette ? "[]" : "##";
            else if (i == palette)
                block = "\x1b[38;5;214m[\x1b[0m" + block + "\x1b[38;5;214m]\x1b[0m";
            else
                block = " " + block + " ";

            buffer.DrawText(1 + i * PaletteStep, ColorRow, block);
        }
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

    private FileListChoice ReadFileListChoice(int count, int selected, FileListRepeat repeat)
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

        if (!console.SupportsHeldDirection)
            return FileListChoiceFromKey(count, selected, ReadKey());

        while (true)
        {
            if (console.TryReadKey(out ConsoleKeyInfo key))
            {
                repeat.Direction = ArrowDirection(key);
                repeat.NextAtMs = repeat.Clock.ElapsedMilliseconds + ArrowRepeatDelayMs;
                return FileListChoiceFromKey(count, selected, key);
            }

            int held = console.HeldVerticalArrow();
            if (held == 0)
                repeat.Direction = 0;
            else if (held == repeat.Direction && repeat.Clock.ElapsedMilliseconds >= repeat.NextAtMs)
            {
                int next = held < 0
                    ? Math.Max(0, selected - 1)
                    : Math.Min(Math.Max(0, count - 1), selected + 1);
                repeat.NextAtMs = repeat.Clock.ElapsedMilliseconds + ArrowRepeatIntervalMs;
                if (next != selected)
                    return FileListChoice.Stay(next);
            }

            Thread.Sleep(16);
        }
    }

    private static FileListChoice FileListChoiceFromKey(int count, int selected, ConsoleKeyInfo key)
    {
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

    private static int ArrowDirection(ConsoleKeyInfo key)
    {
        if (key.Key == ConsoleKey.UpArrow)
            return -1;
        if (key.Key == ConsoleKey.DownArrow)
            return 1;
        return 0;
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

    private static bool IsUndo(ConsoleKeyInfo key) =>
        key.Modifiers.HasFlag(ConsoleModifiers.Control)
        && !key.Modifiers.HasFlag(ConsoleModifiers.Shift)
        && char.ToLowerInvariant(key.KeyChar) == 'z';

    private static bool IsRedo(ConsoleKeyInfo key)
    {
        if (!key.Modifiers.HasFlag(ConsoleModifiers.Control))
            return false;

        char c = char.ToLowerInvariant(key.KeyChar);
        if (c == 'y')
            return true;

        return c == 'z' && key.Modifiers.HasFlag(ConsoleModifiers.Shift);
    }

    private static void Remember(List<AnsiPicture> undo, List<AnsiPicture> redo, AnsiPicture picture)
    {
        undo.Add(picture.Clone());
        if (undo.Count > 100)
            undo.RemoveAt(0);
        redo.Clear();
    }

    private static bool TryPickEraser(int column, int row) =>
        row == CharRow + GlyphRows.Length - 1
        && column >= EraserLeft
        && column < EraserLeft + EraserLabel.Length;

    private static bool TryPickDropper(int column, int row) =>
        row == CharRow + GlyphRows.Length - 1
        && column >= DropperLeft
        && column < DropperLeft + DropperLabel.Length;

    private static bool TryPickGlyph(int column, int row, out char glyph)
    {
        glyph = '\0';
        int paletteRow = row - CharRow;
        if (paletteRow < 0 || paletteRow >= GlyphRows.Length)
            return false;

        int index = (column - 1) / 2;
        string glyphs = GlyphRows[paletteRow];
        if (column < 1 || index < 0 || index >= glyphs.Length)
            return false;

        glyph = glyphs[index];
        return true;
    }

    private static bool TryPickColor(int column, int row, out int palette)
    {
        palette = 0;
        if (row != ColorRow || column < 1)
            return false;

        int index = (column - 1) / PaletteStep;
        if (index < 0 || index >= Palette.Length)
            return false;

        palette = index;
        return true;
    }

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

    private static void SampleCell(AnsiCell cell, ref int palette, ref AnsiSwatch? sampled, ref char? stamp)
    {
        SampleColor(cell, ref palette, ref sampled);
        if (cell.Glyph != ' ')
            stamp = cell.Glyph;
    }

    private static void SampleColor(AnsiCell cell, ref int palette, ref AnsiSwatch? sampled)
    {
        int match = PaletteMatch(cell);
        if (match >= 0)
        {
            palette = match;
            sampled = null;
            return;
        }

        sampled = new AnsiSwatch
        {
            Name = "sampled",
            ColorCode = cell.ColorCode,
            Dim = cell.Dim,
        };
    }

    private static AnsiSwatch CurrentInk(int palette, AnsiSwatch? sampled) =>
        sampled ?? Palette[palette];

    private static int PaletteMatch(AnsiCell cell) =>
        PaletteMatch(cell.ColorCode, cell.Dim);

    private static int PaletteMatch(AnsiSwatch swatch) =>
        PaletteMatch(swatch.ColorCode, swatch.Dim);

    private static int PaletteMatch(int colorCode, bool dim)
    {
        for (int i = 0; i < Palette.Length; i++)
        {
            if (Palette[i].ColorCode == colorCode && Palette[i].Dim == dim)
                return i;
        }

        return -1;
    }

    private static IEnumerable<string> ReadLines(string text)
    {
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) is not null)
            yield return line;
    }

    private static readonly string[] GlyphRows =
    [
        "─│┌┐└┘├┤┬┴┼",
        "═║╔╗╚╝╠╣╦╩╬",
        "·•–—…°×÷∩∪uU«»",
        "´¡¿±§¶²³¼½¾▀▄▌▐☺",
        "░▒▓█▲▼",
    ];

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

    private class FileListRepeat
    {
        public int Direction { get; set; }
        public long NextAtMs { get; set; }
        public System.Diagnostics.Stopwatch Clock { get; } = System.Diagnostics.Stopwatch.StartNew();
    }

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
