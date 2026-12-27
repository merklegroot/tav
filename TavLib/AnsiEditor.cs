namespace Tav;

/// <summary>Debug editor for the repo's <c>.ans</c> pictures. Saves write the source files.</summary>
public class AnsiEditor(ITerminal terminal, IConsoleWrapper console)
{
    private const int CanvasTop = 1;
    private const int CanvasRows = 11;
    private const int CanvasLeft = 1;
    private const int LayerPanelColumns = 12;
    private const int CanvasColumns = AdventureLayout.ScreenWidth - 2 - LayerPanelColumns;
    private const int LayerPanelLeft = CanvasLeft + CanvasColumns;
    private const int LayerThumbWidth = 24;
    private const int LayerThumbHeight = 12;
    private const int CharRow = 13;
    private const int ColorRow = 18;
    private const int PaletteStep = 4;
    private const int EraserLeft = 14;
    private const int ChartLeft = 21;
    private const string ChartLabel = "chart";
    private const int DropperLeft = 28;
    private const string DropperLabel = "drop";
    private const int SelectLeft = 34;
    private const string SelectLabel = "select";
    private const int AddLeft = 42;
    private const string AddLabel = "add";
    private const int DelLeft = 47;
    private const string DelLabel = "del";
    private const int FillLeft = 52;
    private const string FillLabel = "fill";
    private const int DupLeft = 58;
    private const string DupLabel = "dup";
    private const int ChartTop = 3;
    private const int ChartGlyphLeft = 3;
    private const int ArrowRepeatDelayMs = 320;
    private const int ArrowRepeatIntervalMs = 80;
    private const char EraserStamp = '\u0001';
    private const char DropperStamp = '\u0002';
    private const char SelectStamp = '\u0003';
    private const char FillStamp = '\u0004';
    private const char DefaultFillGlyph = '▒';
    private const string EraserLabel = "erase";

    private readonly AnsiSource _source = new();
    private AnsiClip? _clip;
    private char? _fillGlyph;
    private LayerAxis _axis = LayerAxis.Z;
    private AnsiPicture? _view;
    private int _slice;
    private char? _stampBeforeDropper;
    private int _layerDragFrom = -1;
    private int _layerDragTo = -1;
    private int _layerPanelScroll;

    public void Run(string? startFile = null)
    {
        if (!_source.Available)
        {
            DrawMessage("The ANSI files are not next to this build. Run the game from the repo.");
            Pause();
            return;
        }

        if (!string.IsNullOrWhiteSpace(startFile))
            Edit(startFile);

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
        AnsiPicture document = AnsiPicture.Parse(ReadLines(_source.ReadText(relativePath)));
        EnsureEditorSize(document);
        _axis = LayerAxis.Z;
        _layerDragFrom = -1;
        _layerDragTo = -1;
        _layerPanelScroll = 0;
        int layerIndex = document.LayerCount - 1;
        AnsiPicture picture = LoadView(document, layerIndex);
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
        string savedText = document.ToFileText();
        var undo = new List<AnsiPicture>();
        var redo = new List<AnsiPicture>();
        var clipState = new EditorClipState();

        while (true)
        {
            CommitView(document, layerIndex);
            layerIndex = Math.Clamp(layerIndex, 0, document.SliceCount(_axis) - 1);
            _slice = layerIndex;
            picture = LoadView(document, layerIndex);
            cursorX = Math.Clamp(cursorX, 0, picture.Width - 1);
            cursorY = Math.Clamp(cursorY, 0, picture.Height - 1);
            KeepCursorVisible(picture, cursorX, cursorY, ref scrollX, ref scrollY);
            DrawEditor(relativePath, document, picture, layerIndex, cursorX, cursorY, scrollX, scrollY, palette, sampled, stamp, clipState.Selection, dirty, status);
            console.SetCursorVisible(true);
            status = "";

            if (console.SupportsPointer)
            {
                console.WaitForInput();
                bool handledPointer = false;
                while (console.TryReadPointer() is PointerCell hit)
                {
                    if (hit.Right)
                    {
                        if (LayerPanelIndex(document, hit.Column, hit.Row) < 0)
                            ErasePointer(document, picture, hit, scrollX, scrollY, undo, redo, ref cursorX, ref cursorY, ref painting, ref dirty, clipState);
                        handledPointer = true;
                        continue;
                    }

                    if (hit.Released)
                    {
                        if (_layerDragFrom >= 0)
                            FinishLayerDrag(document, undo, redo, ref layerIndex, ref dirty, ref status, clipState);
                        handledPointer = true;
                        continue;
                    }

                    if (HandleLayerPanel(document, hit, undo, redo, ref layerIndex, ref dirty, ref status, clipState))
                    {
                        handledPointer = true;
                        continue;
                    }

                    if (!hit.Dragging && TryPickChart(hit.Column, hit.Row))
                    {
                        if (PickCp437(stamp) is char chartGlyph)
                            ChooseGlyph(chartGlyph, ref stamp);
                        handledPointer = true;
                        continue;
                    }

                    if (!hit.Dragging && TryPickAxis(relativePath, dirty, hit.Column, hit.Row, out LayerAxis pickedAxis))
                    {
                        if (pickedAxis != _axis)
                        {
                            CommitView(document, layerIndex);
                            SwitchAxis(document, pickedAxis, ref layerIndex, ref cursorX, ref cursorY, clipState);
                            status = AxisName(_axis);
                        }

                        handledPointer = true;
                        continue;
                    }

                    if (!hit.Dragging && TryPickLayer(relativePath, document, dirty, layerIndex, hit.Column, hit.Row, out int pickedLayer))
                    {
                        if (pickedLayer != layerIndex)
                        {
                            CommitView(document, layerIndex);
                            layerIndex = pickedLayer;
                            clipState.Selection = null;
                            status = LayerLabel(document, layerIndex);
                        }

                        handledPointer = true;
                        continue;
                    }

                    if (!hit.Dragging && status.Length == 0 && TryPickHelp(document, hit.Column, hit.Row, out HelpAction helpAction))
                    {
                        ApplyHelpAction(
                            relativePath,
                            document,
                            picture,
                            helpAction,
                            undo,
                            redo,
                            ref layerIndex,
                            ref cursorX,
                            ref cursorY,
                            ref palette,
                            ref sampled,
                            ref stamp,
                            ref dirty,
                            ref status,
                            ref savedText,
                            clipState);
                        handledPointer = true;
                        continue;
                    }

                    if (!hit.Dragging && hit.Row == AdventureLayout.ScreenRows - 1)
                    {
                        ApplyEditorKey(
                            relativePath,
                            document,
                            picture,
                            new ConsoleKeyInfo('\0', ConsoleKey.Escape, false, false, false),
                            undo,
                            redo,
                            ref layerIndex,
                            ref cursorX,
                            ref cursorY,
                            ref palette,
                            ref sampled,
                            ref stamp,
                            ref dirty,
                            ref status,
                            ref savedText,
                            clipState,
                            out bool leaveFromEscClick);
                        if (leaveFromEscClick)
                            return;

                        handledPointer = true;
                        continue;
                    }

                    HandleEditorPointer(
                        document,
                        picture,
                        hit,
                        scrollX,
                        scrollY,
                        undo,
                        redo,
                        ref layerIndex,
                        ref cursorX,
                        ref cursorY,
                        ref palette,
                        ref sampled,
                        ref stamp,
                        ref painting,
                        ref dirty,
                        ref status,
                        clipState);
                    handledPointer = true;
                }

                if (handledPointer)
                    continue;

                if (!console.TryReadKey(out ConsoleKeyInfo pointerKey))
                    continue;

                ApplyEditorKey(
                    relativePath,
                    document,
                    picture,
                    pointerKey,
                    undo,
                    redo,
                    ref layerIndex,
                    ref cursorX,
                    ref cursorY,
                    ref palette,
                    ref sampled,
                    ref stamp,
                    ref dirty,
                    ref status,
                    ref savedText,
                    clipState,
                    out bool leaveFromPointer);
                if (leaveFromPointer)
                    return;
                continue;
            }

            ConsoleKeyInfo key = ReadKey();
            ApplyEditorKey(
                relativePath,
                document,
                picture,
                key,
                undo,
                redo,
                ref layerIndex,
                ref cursorX,
                ref cursorY,
                ref palette,
                ref sampled,
                ref stamp,
                ref dirty,
                ref status,
                ref savedText,
                clipState,
                out bool leave);
            if (leave)
                return;
        }
    }

    private void ApplyEditorKey(
        string relativePath,
        AnsiPicture document,
        AnsiPicture picture,
        ConsoleKeyInfo key,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        ref int layerIndex,
        ref int cursorX,
        ref int cursorY,
        ref int palette,
        ref AnsiSwatch? sampled,
        ref char? stamp,
        ref bool dirty,
        ref string status,
        ref string savedText,
        EditorClipState clipState,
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
                CommitView(document, layerIndex);
                _source.WriteText(relativePath, document.ToFileText());
                leave = true;
            }

            return;
        }

        if (IsUndo(key))
        {
            if (undo.Count == 0)
                return;

            CommitView(document, layerIndex);
            redo.Add(document.Clone());
            document.ReplaceWith(undo[^1]);
            undo.RemoveAt(undo.Count - 1);
            layerIndex = Math.Clamp(layerIndex, 0, document.SliceCount(_axis) - 1);
            picture = LoadView(document, layerIndex);
            cursorX = Math.Min(cursorX, picture.Width - 1);
            cursorY = Math.Min(cursorY, picture.Height - 1);
            clipState.Selection = ClampSelection(clipState.Selection, picture);
            dirty = document.ToFileText() != savedText;
            return;
        }

        if (IsRedo(key))
        {
            if (redo.Count == 0)
                return;

            CommitView(document, layerIndex);
            undo.Add(document.Clone());
            document.ReplaceWith(redo[^1]);
            redo.RemoveAt(redo.Count - 1);
            layerIndex = Math.Clamp(layerIndex, 0, document.SliceCount(_axis) - 1);
            picture = LoadView(document, layerIndex);
            cursorX = Math.Min(cursorX, picture.Width - 1);
            cursorY = Math.Min(cursorY, picture.Height - 1);
            clipState.Selection = ClampSelection(clipState.Selection, picture);
            dirty = document.ToFileText() != savedText;
            return;
        }

        if (IsSave(key))
        {
            CommitView(document, layerIndex);
            savedText = document.ToFileText();
            _source.WriteText(relativePath, savedText);
            dirty = false;
            status = "Saved " + relativePath;
            return;
        }

        if (document.SliceCount(_axis) > 1 && TryLayerStep(key, out int layerStep))
        {
            CommitView(document, layerIndex);
            int next = Math.Clamp(layerIndex + layerStep, 0, document.SliceCount(_axis) - 1);
            if (next == layerIndex)
                return;

            layerIndex = next;
            clipState.Selection = null;
            status = LayerLabel(document, layerIndex);
            return;
        }

        if (document.SliceCount(_axis) > 1 && TryLayerMove(key, out int moveStep))
        {
            MoveLayer(document, undo, redo, moveStep, ref layerIndex, ref dirty, ref status, clipState);
            return;
        }

        if (key.KeyChar == 'v' && !key.Modifiers.HasFlag(ConsoleModifiers.Control))
        {
            CommitView(document, layerIndex);
            LayerAxis next = _axis == LayerAxis.Z ? LayerAxis.X : _axis == LayerAxis.X ? LayerAxis.Y : LayerAxis.Z;
            SwitchAxis(document, next, ref layerIndex, ref cursorX, ref cursorY, clipState);
            status = AxisName(_axis);
            return;
        }

        if (TryAddLayer(key, out bool deeper))
        {
            AddLayer(document, undo, redo, deeper, ref layerIndex, ref cursorX, ref cursorY, ref dirty, ref status, clipState);
            return;
        }

        if (IsDeleteLayer(key))
        {
            DeleteLayer(document, undo, redo, ref layerIndex, ref cursorX, ref cursorY, ref dirty, ref status, clipState);
            return;
        }

        if (IsDuplicateLayer(key))
        {
            DuplicateLayer(document, undo, redo, ref layerIndex, ref cursorX, ref cursorY, ref dirty, ref status, clipState);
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
                ChooseGlyph(chartGlyph, ref stamp);
            return;
        }

        if (IsCopy(key))
        {
            _clip = CopySelection(picture, clipState.Selection, cursorX, cursorY);
            status = "Copied";
            return;
        }

        if (IsCut(key))
        {
            if (clipState.Selection is not AnsiSelection cut)
                return;

            _clip = picture.CopyRect(cut.Left, cut.Top, cut.Width, cut.Height);
            Remember(undo, redo, document);
            picture.ClearRect(cut.Left, cut.Top, cut.Width, cut.Height);
            dirty = true;
            status = "Cut";
            return;
        }

        if (IsPaste(key))
        {
            if (_clip is null)
                return;

            Remember(undo, redo, document);
            picture.PasteClip(cursorX, cursorY, _clip);
            clipState.Selection = AnsiSelection.FromRect(cursorX, cursorY, _clip.Width, _clip.Height);
            dirty = true;
            status = "Pasted";
            return;
        }

        if (key.Modifiers.HasFlag(ConsoleModifiers.Shift) && IsArrow(key))
        {
            clipState.Selection ??= AnsiSelection.Point(cursorX, cursorY);
            TryMove(key, picture, ref cursorX, ref cursorY);
            clipState.Selection.EndX = cursorX;
            clipState.Selection.EndY = cursorY;
            return;
        }

        if (stamp == SelectStamp && clipState.Selection is AnsiSelection moving && IsArrow(key))
        {
            int dx = key.Key == ConsoleKey.LeftArrow ? -1 : key.Key == ConsoleKey.RightArrow ? 1 : 0;
            int dy = key.Key == ConsoleKey.UpArrow ? -1 : key.Key == ConsoleKey.DownArrow ? 1 : 0;
            int destLeft = Math.Max(0, moving.Left + dx);
            int destTop = Math.Max(0, moving.Top + dy);
            if (destLeft == moving.Left && destTop == moving.Top)
                return;

            Remember(undo, redo, document);
            picture.MoveRect(moving.Left, moving.Top, moving.Width, moving.Height, destLeft, destTop);
            clipState.Selection = AnsiSelection.FromRect(destLeft, destTop, moving.Width, moving.Height);
            cursorX = Math.Clamp(cursorX + (destLeft - moving.Left), 0, picture.Width - 1);
            cursorY = Math.Clamp(cursorY + (destTop - moving.Top), 0, picture.Height - 1);
            dirty = true;
            return;
        }

        if (TryMove(key, picture, ref cursorX, ref cursorY))
            return;

        if (key.Key is ConsoleKey.Backspace or ConsoleKey.Delete)
        {
            Remember(undo, redo, document);
            if (clipState.Selection is AnsiSelection clearing)
            {
                picture.ClearRect(clearing.Left, clearing.Top, clearing.Width, clearing.Height);
                dirty = true;
                return;
            }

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

        if (stamp == FillStamp)
        {
            _fillGlyph = glyph;
            return;
        }

        Remember(undo, redo, document);
        Paint(picture, cursorX, cursorY, glyph, CurrentInk(palette, sampled));
        stamp = null;
        _fillGlyph = glyph;
        clipState.Selection = null;
        dirty = true;
        if (cursorX + 1 >= picture.Width)
            picture.EnsureSize(picture.Width + 1, picture.Height);
        cursorX = Math.Min(cursorX + 1, picture.Width - 1);
    }

    private void HandleEditorPointer(
        AnsiPicture document,
        AnsiPicture picture,
        PointerCell hit,
        int scrollX,
        int scrollY,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        ref int layerIndex,
        ref int cursorX,
        ref int cursorY,
        ref int palette,
        ref AnsiSwatch? sampled,
        ref char? stamp,
        ref bool painting,
        ref bool dirty,
        ref string status,
        EditorClipState clipState)
    {
        if (!hit.Dragging)
        {
            painting = false;
            clipState.Moving = false;
            clipState.MoveBase = null;
            clipState.MoveRemembered = false;
        }

        if (!hit.Dragging && TryPickEraser(hit.Column, hit.Row))
        {
            stamp = EraserStamp;
            clipState.Selection = null;
            return;
        }

        if (!hit.Dragging && TryPickDropper(hit.Column, hit.Row))
        {
            _stampBeforeDropper = IsPaintGlyph(stamp) ? stamp : _fillGlyph;
            stamp = DropperStamp;
            return;
        }

        if (!hit.Dragging && TryPickSelect(hit.Column, hit.Row))
        {
            stamp = SelectStamp;
            return;
        }

        if (!hit.Dragging && TryPickAdd(hit.Column, hit.Row))
        {
            AddLayer(document, undo, redo, deeper: true, ref layerIndex, ref cursorX, ref cursorY, ref dirty, ref status, clipState);
            return;
        }

        if (!hit.Dragging && TryPickDel(hit.Column, hit.Row))
        {
            DeleteLayer(document, undo, redo, ref layerIndex, ref cursorX, ref cursorY, ref dirty, ref status, clipState);
            return;
        }

        if (!hit.Dragging && TryPickDup(hit.Column, hit.Row))
        {
            DuplicateLayer(document, undo, redo, ref layerIndex, ref cursorX, ref cursorY, ref dirty, ref status, clipState);
            return;
        }

        if (!hit.Dragging && TryPickFill(hit.Column, hit.Row))
        {
            if (IsPaintGlyph(stamp))
                _fillGlyph = stamp;
            _fillGlyph ??= DefaultFillGlyph;
            stamp = FillStamp;
            clipState.Selection = null;
            return;
        }

        if (!hit.Dragging && TryPickGlyph(hit.Column, hit.Row, out char glyph))
        {
            ChooseGlyph(glyph, ref stamp);
            clipState.Selection = null;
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
        bool selecting = stamp == SelectStamp;
        bool filling = stamp == FillStamp;
        bool canMove = clipState.Selection is AnsiSelection existing
            && existing.Contains(canvasX, canvasY)
            && (selecting || stamp is null);
        if (!erasing && !dropping && (canvasX >= picture.Width || canvasY >= picture.Height))
            picture.EnsureSize(Math.Max(picture.Width, canvasX + 1), Math.Max(picture.Height, canvasY + 1));

        if (canMove || selecting || clipState.Moving)
        {
            HandleSelectPointer(
                document,
                picture,
                hit,
                undo,
                redo,
                canvasX,
                canvasY,
                selecting,
                clipState,
                ref cursorX,
                ref cursorY,
                ref painting,
                ref dirty);
            return;
        }

        if (!hit.Dragging)
            clipState.Selection = null;

        if (filling)
        {
            if (hit.Dragging)
                return;

            AnsiSwatch ink = CurrentInk(palette, sampled);
            char fillGlyph = _fillGlyph ?? DefaultFillGlyph;
            _fillGlyph = fillGlyph;
            CommitView(document, layerIndex);
            AnsiPicture before = document.Clone();
            if (!picture.FloodFill(canvasX, canvasY, fillGlyph, ink.ColorCode, ink.Color256, ink.Dim, recolorOnly: false))
            {
                cursorX = canvasX;
                cursorY = canvasY;
                return;
            }

            undo.Add(before);
            if (undo.Count > 100)
                undo.RemoveAt(0);
            redo.Clear();
            cursorX = canvasX;
            cursorY = canvasY;
            dirty = true;
            status = "Filled";
            return;
        }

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
            if (stamp == DropperStamp)
                stamp = _stampBeforeDropper;
            if (IsPaintGlyph(stamp))
                _fillGlyph = stamp;
            cursorX = canvasX;
            cursorY = canvasY;
            return;
        }

        if (erasing)
        {
            EraseAt(document, picture, hit, canvasX, canvasY, undo, redo, ref cursorX, ref cursorY, ref painting, ref dirty);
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
            Remember(undo, redo, document);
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

    private void ErasePointer(
        AnsiPicture document,
        AnsiPicture picture,
        PointerCell hit,
        int scrollX,
        int scrollY,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        ref int cursorX,
        ref int cursorY,
        ref bool painting,
        ref bool dirty,
        EditorClipState clipState)
    {
        if (!hit.Dragging)
        {
            painting = false;
            clipState.Selection = null;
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

        EraseAt(document, picture, hit, canvasX, canvasY, undo, redo, ref cursorX, ref cursorY, ref painting, ref dirty);
    }

    private void EraseAt(
        AnsiPicture document,
        AnsiPicture picture,
        PointerCell hit,
        int canvasX,
        int canvasY,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        ref int cursorX,
        ref int cursorY,
        ref bool painting,
        ref bool dirty)
    {
        if (canvasX >= picture.Width || canvasY >= picture.Height)
        {
            cursorX = Math.Min(canvasX, picture.Width - 1);
            cursorY = Math.Min(canvasY, picture.Height - 1);
            return;
        }

        if (!hit.Dragging)
        {
            Remember(undo, redo, document);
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

    private void HandleSelectPointer(
        AnsiPicture document,
        AnsiPicture picture,
        PointerCell hit,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        int canvasX,
        int canvasY,
        bool selecting,
        EditorClipState clipState,
        ref int cursorX,
        ref int cursorY,
        ref bool painting,
        ref bool dirty)
    {
        canvasX = Math.Clamp(canvasX, 0, picture.Width - 1);
        canvasY = Math.Clamp(canvasY, 0, picture.Height - 1);

        if (clipState.Moving
            && hit.Dragging
            && clipState.MoveBase is AnsiPicture moveBase
            && clipState.Selection is AnsiSelection moving)
        {
            picture.ReplaceWith(moveBase);
            int destLeft = Math.Max(0, canvasX - clipState.GrabX);
            int destTop = Math.Max(0, canvasY - clipState.GrabY);
            if (!clipState.MoveRemembered
                && (destLeft != clipState.OriginLeft || destTop != clipState.OriginTop))
            {
                Remember(undo, redo, document);
                clipState.MoveRemembered = true;
            }

            picture.MoveRect(clipState.OriginLeft, clipState.OriginTop, moving.Width, moving.Height, destLeft, destTop);
            clipState.Selection = AnsiSelection.FromRect(destLeft, destTop, moving.Width, moving.Height);
            cursorX = canvasX;
            cursorY = canvasY;
            dirty = true;
            return;
        }

        if (!hit.Dragging
            && clipState.Selection is AnsiSelection current
            && current.Contains(canvasX, canvasY))
        {
            clipState.Moving = true;
            clipState.MoveBase = picture.Clone();
            clipState.MoveRemembered = false;
            clipState.OriginLeft = current.Left;
            clipState.OriginTop = current.Top;
            clipState.GrabX = canvasX - current.Left;
            clipState.GrabY = canvasY - current.Top;
            painting = true;
            cursorX = canvasX;
            cursorY = canvasY;
            return;
        }

        if (!selecting)
            return;

        if (!hit.Dragging)
        {
            clipState.Selection = AnsiSelection.Point(canvasX, canvasY);
            painting = true;
            cursorX = canvasX;
            cursorY = canvasY;
            return;
        }

        if (clipState.Selection is not AnsiSelection selectingNow)
            return;

        selectingNow.EndX = canvasX;
        selectingNow.EndY = canvasY;
        cursorX = canvasX;
        cursorY = canvasY;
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
        AnsiPicture document,
        AnsiPicture picture,
        int layerIndex,
        int cursorX,
        int cursorY,
        int scrollX,
        int scrollY,
        int palette,
        AnsiSwatch? sampled,
        char? stamp,
        AnsiSelection? selection,
        bool dirty,
        string status)
    {
        var buffer = ScreenBuffer.ForGameLayout(AdventureLayout.ScreenRows, terminal, console);
        string mark = dirty ? " *" : "";
        string axisText = "  " + AxisStrip();
        string layerText = document.SliceCount(_axis) > 1 ? "  " + LayerStrip(document, layerIndex) : "";
        buffer.DrawText(0, 0, terminal.Title("== ANSI ==") + "  " + terminal.Muted(TitlePath(relativePath) + mark) + axisText + terminal.Muted(layerText));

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
                : stamp == SelectStamp
                    ? "  select"
                    : stamp == FillStamp
                        ? "  fill " + (_fillGlyph ?? DefaultFillGlyph)
                        : stamp is char chosen ? "  stamp " + chosen : "";
        string selectText = selection is null ? "" : $"  {selection.Width}x{selection.Height}";
        string help = HelpText(document);
        buffer.DrawText(
            0,
            AdventureLayout.ScreenRows - 3,
            terminal.Muted($"r{cursorY + 1} c{cursorX + 1}{selectText}  ")
            + PaintSample(swatch)
            + " "
            + terminal.Muted(swatch.Name + stampText));
        buffer.DrawText(0, AdventureLayout.ScreenRows - 2, terminal.Muted(status.Length > 0 ? status : help));
        buffer.DrawText(0, AdventureLayout.ScreenRows - 1, terminal.EscBackHint());
        buffer.RenderToConsole(
            selection: VisibleSelection(selection, scrollX, scrollY),
            layers: VisibleLayers(document, layerIndex, scrollX, scrollY, cursorX, cursorY, picture),
            canvas: new EditorCanvasOverlay
            {
                Column = CanvasLeft,
                Row = CanvasTop,
                Width = CanvasColumns,
                Height = CanvasRows,
            },
            layerPanel: VisibleLayerPanel(document, layerIndex));
    }

    private EditorLayerPanel VisibleLayerPanel(AnsiPicture document, int layerIndex)
    {
        int count = document.SliceCount(_axis);
        int cardRows = LayerCardRows(count);
        SyncLayerPanelScroll(count, cardRows);
        var cards = new LayerPanelCard[count];
        for (int i = 0; i < count; i++)
        {
            AnsiPicture slice = _axis == LayerAxis.Z ? document.LayerAt(i) : document.ExtractSlice(_axis, i);
            cards[i] = new LayerPanelCard
            {
                Name = LayerCardName(count, i),
                ThumbWidth = LayerThumbWidth,
                ThumbHeight = LayerThumbHeight,
                Pixels = SampleThumb(slice),
            };
        }

        return new EditorLayerPanel
        {
            Column = LayerPanelLeft,
            Row = CanvasTop,
            Width = LayerPanelColumns,
            Height = CanvasRows,
            Active = layerIndex,
            DragFrom = _layerDragFrom,
            DragTo = _layerDragTo,
            Scroll = _layerPanelScroll,
            CardRows = cardRows,
            Cards = cards,
        };
    }

    private static int LayerCardRows(int count)
    {
        if (count <= 3)
            return 3;
        if (count <= 5)
            return 2;
        return 1;
    }

    private void SyncLayerPanelScroll(int count, int cardRows)
    {
        int visible = Math.Max(1, CanvasRows / Math.Max(1, cardRows));
        if (_slice < _layerPanelScroll)
            _layerPanelScroll = _slice;
        if (_slice >= _layerPanelScroll + visible)
            _layerPanelScroll = _slice - visible + 1;
        _layerPanelScroll = Math.Clamp(_layerPanelScroll, 0, Math.Max(0, count - visible));
    }

    private string LayerCardName(int count, int index)
    {
        if (index == 0 || index == count - 1)
            return SliceEndName(index, count);
        return (index + 1).ToString();
    }

    private static int[] SampleThumb(AnsiPicture slice)
    {
        var pixels = new int[LayerThumbWidth * LayerThumbHeight];
        int width = Math.Max(1, slice.Width);
        int height = Math.Max(1, slice.Height);
        for (int y = 0; y < LayerThumbHeight; y++)
        {
            int sy = Math.Min(height - 1, y * height / LayerThumbHeight);
            for (int x = 0; x < LayerThumbWidth; x++)
            {
                int sx = Math.Min(width - 1, x * width / LayerThumbWidth);
                pixels[y * LayerThumbWidth + x] = ThumbRgb(slice.Rows[sy][sx]);
            }
        }

        return pixels;
    }

    private static int ThumbRgb(AnsiCell cell)
    {
        if (cell.Glyph == ' ')
            return 0;

        int r;
        int g;
        int b;
        if (cell.Color256 && cell.ColorCode == 130)
        {
            r = 140;
            g = 92;
            b = 52;
        }
        else
        {
            (r, g, b) = AnsiRgb(cell.ColorCode);
        }

        if (cell.Dim)
        {
            r = Math.Max(70, r * 3 / 4);
            g = Math.Max(70, g * 3 / 4);
            b = Math.Max(70, b * 3 / 4);
        }

        return (r << 16) | (g << 8) | b;
    }

    private static (int R, int G, int B) AnsiRgb(int code) => code switch
    {
        30 => (40, 40, 40),
        31 => (170, 40, 40),
        32 => (40, 170, 60),
        33 => (180, 160, 40),
        34 => (50, 80, 180),
        35 => (170, 50, 170),
        36 => (40, 160, 170),
        37 => (190, 190, 190),
        90 => (110, 110, 110),
        91 => (230, 80, 80),
        92 => (80, 220, 100),
        93 => (240, 210, 80),
        94 => (90, 140, 240),
        95 => (230, 100, 230),
        96 => (80, 220, 230),
        97 => (240, 240, 240),
        _ => (200, 200, 200),
    };

    private int LayerPanelIndex(AnsiPicture document, int column, int row)
    {
        if (column < LayerPanelLeft || column >= LayerPanelLeft + LayerPanelColumns)
            return -1;
        if (row < CanvasTop || row >= CanvasTop + CanvasRows)
            return -1;

        int count = document.SliceCount(_axis);
        int cardRows = LayerCardRows(count);
        int visible = Math.Max(1, CanvasRows / cardRows);
        int slot = (row - CanvasTop) / cardRows;
        if (slot >= visible)
            return -1;

        int index = _layerPanelScroll + slot;
        if (index < 0 || index >= count)
            return -1;

        return index;
    }

    private bool HandleLayerPanel(
        AnsiPicture document,
        PointerCell hit,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        ref int layerIndex,
        ref bool dirty,
        ref string status,
        EditorClipState clipState)
    {
        if (_layerDragFrom >= 0 && hit.Dragging)
        {
            int over = LayerPanelIndex(document, Math.Clamp(hit.Column, LayerPanelLeft, LayerPanelLeft + LayerPanelColumns - 1), hit.Row);
            if (over >= 0)
                _layerDragTo = over;
            return true;
        }

        if (hit.Dragging)
            return false;

        int index = LayerPanelIndex(document, hit.Column, hit.Row);
        if (index < 0)
            return false;

        CommitView(document, layerIndex);
        layerIndex = index;
        _slice = index;
        _layerDragFrom = index;
        _layerDragTo = index;
        clipState.Selection = null;
        status = LayerLabel(document, layerIndex);
        return true;
    }

    private void FinishLayerDrag(
        AnsiPicture document,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        ref int layerIndex,
        ref bool dirty,
        ref string status,
        EditorClipState clipState)
    {
        int from = _layerDragFrom;
        int to = _layerDragTo;
        _layerDragFrom = -1;
        _layerDragTo = -1;
        if (from < 0 || to < 0 || from == to)
            return;

        Remember(undo, redo, document);
        layerIndex = document.MoveSlice(_axis, from, to);
        _slice = layerIndex;
        clipState.Selection = null;
        dirty = true;
        status = "Moved slice";
    }

    private EditorLayerOverlay? VisibleLayers(
        AnsiPicture document,
        int layerIndex,
        int scrollX,
        int scrollY,
        int cursorX,
        int cursorY,
        AnsiPicture picture)
    {
        int slices = document.SliceCount(_axis);
        if (slices < 2)
            return null;

        var lines = new string[slices][];
        for (int layer = 0; layer < slices; layer++)
        {
            AnsiPicture plane = _axis == LayerAxis.Z ? document.LayerAt(layer) : document.ExtractSlice(_axis, layer);
            var visible = new string[CanvasRows];
            for (int row = 0; row < CanvasRows; row++)
                visible[row] = plane.RenderLine(scrollY + row, scrollX, CanvasColumns);
            lines[layer] = visible;
        }

        AnsiCell under = picture.Rows[cursorY][cursorX];
        return new EditorLayerOverlay
        {
            Column = CanvasLeft,
            Row = CanvasTop,
            Width = CanvasColumns,
            Height = CanvasRows,
            ActiveLayer = layerIndex,
            LayerLines = lines,
            CursorColumn = cursorX - scrollX,
            CursorRow = cursorY - scrollY,
            CursorGlyph = under.Glyph == ' ' ? "·" : under.Glyph.ToString(),
        };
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
                bool marked = glyph == stamp || (stamp == FillStamp && glyph == (_fillGlyph ?? DefaultFillGlyph));
                string text = marked ? terminal.Accent(glyph.ToString()) : glyph.ToString();
                buffer.DrawText(x, CharRow + row, text);
            }
        }

        string eraser = stamp == EraserStamp ? terminal.Accent(EraserLabel) : terminal.Muted(EraserLabel);
        buffer.DrawText(EraserLeft, CharRow + GlyphRows.Length - 1, eraser);
        buffer.DrawText(ChartLeft, CharRow + GlyphRows.Length - 1, terminal.Muted(ChartLabel));
        string dropper = stamp == DropperStamp ? terminal.Accent(DropperLabel) : terminal.Muted(DropperLabel);
        buffer.DrawText(DropperLeft, CharRow + GlyphRows.Length - 1, dropper);
        string select = stamp == SelectStamp ? terminal.Accent(SelectLabel) : terminal.Muted(SelectLabel);
        buffer.DrawText(SelectLeft, CharRow + GlyphRows.Length - 1, select);
        buffer.DrawText(AddLeft, CharRow + GlyphRows.Length - 1, terminal.Muted(AddLabel));
        buffer.DrawText(DelLeft, CharRow + GlyphRows.Length - 1, terminal.Muted(DelLabel));
        string fill = stamp == FillStamp ? terminal.Accent(FillLabel) : terminal.Muted(FillLabel);
        buffer.DrawText(FillLeft, CharRow + GlyphRows.Length - 1, fill);
        buffer.DrawText(DupLeft, CharRow + GlyphRows.Length - 1, terminal.Muted(DupLabel));
    }

    private static SelectionOverlay? VisibleSelection(AnsiSelection? selection, int scrollX, int scrollY)
    {
        if (selection is null)
            return null;

        int left = Math.Max(selection.Left - scrollX, 0);
        int top = Math.Max(selection.Top - scrollY, 0);
        int right = Math.Min(selection.Right - scrollX, CanvasColumns - 1);
        int bottom = Math.Min(selection.Bottom - scrollY, CanvasRows - 1);
        if (right < left || bottom < top)
            return null;

        return new SelectionOverlay
        {
            Column = CanvasLeft + left,
            Row = CanvasTop + top,
            Width = right - left + 1,
            Height = bottom - top + 1,
        };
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
                    if (hit.Right || hit.Dragging || !TryPickCp437(hit.Column, hit.Row, out int code))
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
        if (stamp is not char glyph || glyph == EraserStamp || glyph == DropperStamp || glyph == SelectStamp || glyph == FillStamp)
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
            var cell = new AnsiCell { Glyph = '█', ColorCode = Palette[i].ColorCode, Color256 = Palette[i].Color256, Dim = Palette[i].Dim };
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
        var cell = new AnsiCell { Glyph = '#', ColorCode = swatch.ColorCode, Color256 = swatch.Color256, Dim = swatch.Dim };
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
            if (console.SupportsPointer)
            {
                console.WaitForInput();
                while (console.TryReadPointer() is PointerCell hit)
                {
                    if (hit.Right || hit.Dragging)
                        continue;
                    if (hit.Row == 4)
                        return 's';
                    if (hit.Row == 5)
                        return 'd';
                    if (hit.Row == AdventureLayout.ScreenRows - 1)
                        return '\0';
                }

                if (!console.TryReadKey(out ConsoleKeyInfo pointerKey))
                    continue;

                if (pointerKey.Key == ConsoleKey.Escape)
                    return '\0';
                char pointerChoice = char.ToLowerInvariant(pointerKey.KeyChar);
                if (pointerChoice is 'd' or 's')
                    return pointerChoice;
                continue;
            }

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

        if (!console.SupportsHeldDirection && !console.SupportsPointer)
            return FileListChoiceFromKey(count, selected, ReadKey());

        while (true)
        {
            if (console.SupportsPointer && console.TryReadPointer() is PointerCell hit && !hit.Right && !hit.Dragging)
            {
                if (hit.Row == AdventureLayout.ScreenRows - 1)
                    return FileListChoice.Back();

                int index = hit.Row - 4;
                if (index >= 0 && index < count && index < 16)
                    return FileListChoice.Pick(index);
            }

            if (console.TryReadKey(out ConsoleKeyInfo key))
            {
                repeat.Direction = ArrowDirection(key);
                repeat.NextAtMs = repeat.Clock.ElapsedMilliseconds + ArrowRepeatDelayMs;
                return FileListChoiceFromKey(count, selected, key);
            }

            if (!console.SupportsHeldDirection)
            {
                console.WaitForInput();
                continue;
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

    private static void EnsureEditorSize(AnsiPicture document)
    {
        document.MatchLayerSizes(8, 4);
    }

    private AnsiPicture LoadView(AnsiPicture document, int slice)
    {
        _slice = slice;
        _view = _axis == LayerAxis.Z
            ? document.LayerAt(slice)
            : document.ExtractSlice(_axis, slice);
        return _view;
    }

    private void CommitView(AnsiPicture document, int slice)
    {
        if (_axis == LayerAxis.Z || _view is null)
            return;

        document.WriteSlice(_axis, slice, _view);
        document.MatchLayerSizes(1, 1);
    }

    private void SwitchAxis(
        AnsiPicture document,
        LayerAxis axis,
        ref int layerIndex,
        ref int cursorX,
        ref int cursorY,
        EditorClipState clipState)
    {
        SlicePlace place = PlaceOnAxis(axis, layerIndex, cursorX, cursorY);
        _axis = axis;
        _layerDragFrom = -1;
        _layerDragTo = -1;
        _layerPanelScroll = 0;
        layerIndex = Math.Clamp(place.Slice, 0, document.SliceCount(_axis) - 1);
        _slice = layerIndex;
        AnsiPicture picture = LoadView(document, layerIndex);
        cursorX = Math.Clamp(place.X, 0, picture.Width - 1);
        cursorY = Math.Clamp(place.Y, 0, picture.Height - 1);
        clipState.Selection = null;
    }

    private SlicePlace PlaceOnAxis(LayerAxis axis, int slice, int cursorX, int cursorY)
    {
        int x = cursorX;
        int y = cursorY;
        int z = slice;
        if (_axis == LayerAxis.X)
        {
            x = slice;
            z = cursorX;
        }
        else if (_axis == LayerAxis.Y)
        {
            y = slice;
            z = cursorY;
        }

        if (axis == LayerAxis.X)
            return new SlicePlace { Slice = x, X = z, Y = y };
        if (axis == LayerAxis.Y)
            return new SlicePlace { Slice = y, X = x, Y = z };

        return new SlicePlace { Slice = z, X = x, Y = y };
    }

    private string FartherName() =>
        _axis == LayerAxis.X ? "left" : _axis == LayerAxis.Y ? "upper" : "deeper";

    private string NearerName() =>
        _axis == LayerAxis.X ? "right" : _axis == LayerAxis.Y ? "lower" : "shallower";

    private string LayerLabel(AnsiPicture document, int layerIndex)
    {
        int shown = layerIndex + 1;
        int count = document.SliceCount(_axis);
        string unit = _axis == LayerAxis.X ? "col" : _axis == LayerAxis.Y ? "row" : "layer";
        if (layerIndex == 0)
            return $"{unit} {shown}/{count} {SliceEndName(0, count)}";
        if (layerIndex == count - 1)
            return $"{unit} {shown}/{count} {SliceEndName(count - 1, count)}";

        return $"{unit} {shown}/{count}";
    }

    private string LayerStrip(AnsiPicture document, int layerIndex)
    {
        int count = document.SliceCount(_axis);
        if (count > 6)
            return $"{layerIndex + 1}/{count}";

        var parts = new List<string>();
        for (int i = 0; i < count; i++)
            parts.Add(LayerStripName(document, layerIndex, i));

        return string.Join(" ", parts);
    }

    private string LayerStripName(AnsiPicture document, int layerIndex, int index)
    {
        int count = document.SliceCount(_axis);
        string name = index == 0 || index == count - 1 ? SliceEndName(index, count) : (index + 1).ToString();
        return index == layerIndex ? "[" + name + "]" : name;
    }

    private string SliceEndName(int index, int count)
    {
        if (_axis == LayerAxis.X)
            return index == 0 ? "left" : "right";
        if (_axis == LayerAxis.Y)
            return index == 0 ? "top" : "bottom";

        return index == 0 ? "far" : "near";
    }

    private string AxisStrip()
    {
        string front = _axis == LayerAxis.Z ? "[front]" : "front";
        string side = _axis == LayerAxis.X ? "[side]" : "side";
        string top = _axis == LayerAxis.Y ? "[top]" : "top";
        return front + " " + side + " " + top;
    }

    private static string AxisName(LayerAxis axis) =>
        axis == LayerAxis.X ? "side" : axis == LayerAxis.Y ? "top" : "front";

    private static string TitlePath(string relativePath) => Path.GetFileName(relativePath);

    private int TitleAxisStart(string relativePath, bool dirty) =>
        "== ANSI ==".Length + 2 + TitlePath(relativePath).Length + (dirty ? 2 : 0) + 2;

    private bool TryPickAxis(string relativePath, bool dirty, int column, int row, out LayerAxis axis)
    {
        axis = _axis;
        if (row != 0)
            return false;

        int start = TitleAxisStart(relativePath, dirty);
        string strip = AxisStrip();
        if (HitsAxis(strip, column - start, "front"))
        {
            axis = LayerAxis.Z;
            return true;
        }

        if (HitsAxis(strip, column - start, "side"))
        {
            axis = LayerAxis.X;
            return true;
        }

        if (HitsAxis(strip, column - start, "top"))
        {
            axis = LayerAxis.Y;
            return true;
        }

        return false;
    }

    private static bool HitsAxis(string strip, int column, string token)
    {
        int start = strip.IndexOf(token, StringComparison.Ordinal);
        return start >= 0 && column >= start && column < start + token.Length;
    }

    private bool TryPickLayer(
        string relativePath,
        AnsiPicture document,
        bool dirty,
        int layerIndex,
        int column,
        int row,
        out int layer)
    {
        layer = -1;
        int count = document.SliceCount(_axis);
        if (row != 0 || count < 2 || count > 6)
            return false;

        int start = TitleAxisStart(relativePath, dirty) + AxisStrip().Length + 2;
        for (int i = 0; i < count; i++)
        {
            string name = LayerStripName(document, layerIndex, i);
            if (column >= start && column < start + name.Length)
            {
                layer = i;
                return true;
            }

            start += name.Length + 1;
        }

        return false;
    }

    private static bool TryLayerStep(ConsoleKeyInfo key, out int step)
    {
        step = 0;
        if (key.Key == ConsoleKey.PageUp || key.KeyChar == ']')
        {
            step = -1;
            return true;
        }

        if (key.Key == ConsoleKey.PageDown || key.KeyChar == '[')
        {
            step = 1;
            return true;
        }

        return false;
    }

    private static bool IsSave(ConsoleKeyInfo key) =>
        key.Modifiers.HasFlag(ConsoleModifiers.Control) && char.ToLowerInvariant(key.KeyChar) == 's';

    private static bool IsCopy(ConsoleKeyInfo key) =>
        key.Modifiers.HasFlag(ConsoleModifiers.Control) && char.ToLowerInvariant(key.KeyChar) == 'c';

    private static bool IsCut(ConsoleKeyInfo key) =>
        key.Modifiers.HasFlag(ConsoleModifiers.Control) && char.ToLowerInvariant(key.KeyChar) == 'x';

    private static bool IsPaste(ConsoleKeyInfo key) =>
        key.Modifiers.HasFlag(ConsoleModifiers.Control) && char.ToLowerInvariant(key.KeyChar) == 'v';

    private static bool IsArrow(ConsoleKeyInfo key) =>
        key.Key is ConsoleKey.LeftArrow or ConsoleKey.RightArrow or ConsoleKey.UpArrow or ConsoleKey.DownArrow;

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

    private void Remember(List<AnsiPicture> undo, List<AnsiPicture> redo, AnsiPicture picture)
    {
        CommitView(picture, _slice);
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

    private static bool TryPickSelect(int column, int row) =>
        row == CharRow + GlyphRows.Length - 1
        && column >= SelectLeft
        && column < SelectLeft + SelectLabel.Length;

    private static bool TryPickAdd(int column, int row) =>
        row == CharRow + GlyphRows.Length - 1
        && column >= AddLeft
        && column < AddLeft + AddLabel.Length + 1;

    private static bool TryPickDel(int column, int row) =>
        row == CharRow + GlyphRows.Length - 1
        && column >= DelLeft
        && column < DelLeft + DelLabel.Length + 1;

    private static bool TryPickFill(int column, int row) =>
        row == CharRow + GlyphRows.Length - 1
        && column >= FillLeft
        && column < FillLeft + FillLabel.Length + 1;

    private static bool TryPickDup(int column, int row) =>
        row == CharRow + GlyphRows.Length - 1
        && column >= DupLeft
        && column < DupLeft + DupLabel.Length + 1;

    private void ChooseGlyph(char glyph, ref char? stamp)
    {
        _fillGlyph = glyph;
        if (stamp != FillStamp)
            stamp = glyph;
    }

    private static bool IsPaintGlyph(char? stamp) =>
        stamp is char glyph
        && glyph != EraserStamp
        && glyph != DropperStamp
        && glyph != SelectStamp
        && glyph != FillStamp;

    private string HelpText(AnsiPicture document) =>
        document.SliceCount(_axis) > 1
            ? "}{ add  ^D dup  ^Del del  ]/[ slice  drag  v axis  Ctrl+Z/Y  Ctrl+S"
            : "} add  ^D dup  v axis  Ctrl+S save";

    private bool TryPickHelp(AnsiPicture document, int column, int row, out HelpAction action)
    {
        action = HelpAction.None;
        if (row != AdventureLayout.ScreenRows - 2)
            return false;

        string help = HelpText(document);
        if (HitsHelp(help, column, "del") || HitsHelp(help, column, "^Del"))
        {
            action = HelpAction.Delete;
            return true;
        }

        if (HitsHelp(help, column, "dup") || HitsHelp(help, column, "^D"))
        {
            action = HelpAction.Duplicate;
            return true;
        }

        if (HitsHelp(help, column, "add") || HitsHelp(help, column, "}{") || HitsHelp(help, column, "} deeper"))
        {
            action = HelpAction.AddDeeper;
            return true;
        }

        if (HitsHelp(help, column, "{ shallower"))
        {
            action = HelpAction.AddShallower;
            return true;
        }

        if (HitsHelp(help, column, "]"))
        {
            action = HelpAction.Deeper;
            return true;
        }

        if (HitsHelp(help, column, "["))
        {
            action = HelpAction.Shallower;
            return true;
        }

        if (HitsHelp(help, column, "<"))
        {
            action = HelpAction.MoveFarther;
            return true;
        }

        if (HitsHelp(help, column, ">"))
        {
            action = HelpAction.MoveNearer;
            return true;
        }

        if (HitsHelp(help, column, "Ctrl+S"))
        {
            action = HelpAction.Save;
            return true;
        }

        if (HitsHelp(help, column, "v axis") || HitsHelp(help, column, "axis"))
        {
            action = HelpAction.Axis;
            return true;
        }

        return false;
    }

    private static bool HitsHelp(string help, int column, string token)
    {
        int start = help.IndexOf(token, StringComparison.Ordinal);
        return start >= 0 && column >= start && column < start + token.Length;
    }

    private void ApplyHelpAction(
        string relativePath,
        AnsiPicture document,
        AnsiPicture picture,
        HelpAction action,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        ref int layerIndex,
        ref int cursorX,
        ref int cursorY,
        ref int palette,
        ref AnsiSwatch? sampled,
        ref char? stamp,
        ref bool dirty,
        ref string status,
        ref string savedText,
        EditorClipState clipState)
    {
        if (action == HelpAction.Delete)
        {
            DeleteLayer(document, undo, redo, ref layerIndex, ref cursorX, ref cursorY, ref dirty, ref status, clipState);
            return;
        }

        if (action == HelpAction.Duplicate)
        {
            DuplicateLayer(document, undo, redo, ref layerIndex, ref cursorX, ref cursorY, ref dirty, ref status, clipState);
            return;
        }

        if (action == HelpAction.AddDeeper)
        {
            AddLayer(document, undo, redo, deeper: true, ref layerIndex, ref cursorX, ref cursorY, ref dirty, ref status, clipState);
            return;
        }

        if (action == HelpAction.AddShallower)
        {
            AddLayer(document, undo, redo, deeper: false, ref layerIndex, ref cursorX, ref cursorY, ref dirty, ref status, clipState);
            return;
        }

        if (action == HelpAction.Deeper || action == HelpAction.Shallower)
        {
            if (document.SliceCount(_axis) <= 1)
                return;

            CommitView(document, layerIndex);
            int step = action == HelpAction.Deeper ? -1 : 1;
            int next = Math.Clamp(layerIndex + step, 0, document.SliceCount(_axis) - 1);
            if (next == layerIndex)
                return;

            layerIndex = next;
            _slice = layerIndex;
            clipState.Selection = null;
            status = LayerLabel(document, layerIndex);
            return;
        }

        if (action == HelpAction.MoveFarther || action == HelpAction.MoveNearer)
        {
            int step = action == HelpAction.MoveFarther ? -1 : 1;
            MoveLayer(document, undo, redo, step, ref layerIndex, ref dirty, ref status, clipState);
            return;
        }

        if (action == HelpAction.Axis)
        {
            CommitView(document, layerIndex);
            LayerAxis next = _axis == LayerAxis.Z ? LayerAxis.X : _axis == LayerAxis.X ? LayerAxis.Y : LayerAxis.Z;
            SwitchAxis(document, next, ref layerIndex, ref cursorX, ref cursorY, clipState);
            status = AxisName(_axis);
            return;
        }

        if (action == HelpAction.Save)
        {
            ApplyEditorKey(
                relativePath,
                document,
                picture,
                new ConsoleKeyInfo('s', ConsoleKey.S, false, false, true),
                undo,
                redo,
                ref layerIndex,
                ref cursorX,
                ref cursorY,
                ref palette,
                ref sampled,
                ref stamp,
                ref dirty,
                ref status,
                ref savedText,
                clipState,
                out _);
        }
    }

    private static bool TryAddLayer(ConsoleKeyInfo key, out bool deeper)
    {
        deeper = false;
        if (key.KeyChar == '}')
        {
            deeper = true;
            return true;
        }

        if (key.KeyChar == '{')
            return true;

        return false;
    }

    private static bool IsDeleteLayer(ConsoleKeyInfo key) =>
        key.Modifiers.HasFlag(ConsoleModifiers.Control)
        && key.Key is ConsoleKey.Delete or ConsoleKey.Backspace;

    private static bool IsDuplicateLayer(ConsoleKeyInfo key) =>
        key.Modifiers.HasFlag(ConsoleModifiers.Control) && char.ToLowerInvariant(key.KeyChar) == 'd';

    private static bool TryLayerMove(ConsoleKeyInfo key, out int step)
    {
        step = 0;
        if (key.Modifiers.HasFlag(ConsoleModifiers.Control))
            return false;

        if (key.KeyChar == '<')
        {
            step = -1;
            return true;
        }

        if (key.KeyChar == '>')
        {
            step = 1;
            return true;
        }

        return false;
    }

    private void MoveLayer(
        AnsiPicture document,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        int step,
        ref int layerIndex,
        ref bool dirty,
        ref string status,
        EditorClipState clipState)
    {
        int count = document.SliceCount(_axis);
        int dest = layerIndex + step;
        if (count <= 1 || dest < 0 || dest >= count)
            return;

        Remember(undo, redo, document);
        layerIndex = document.MoveSlice(_axis, layerIndex, dest);
        _slice = layerIndex;
        clipState.Selection = null;
        dirty = true;
        status = "Moved slice";
    }

    private void DuplicateLayer(
        AnsiPicture document,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        ref int layerIndex,
        ref int cursorX,
        ref int cursorY,
        ref bool dirty,
        ref string status,
        EditorClipState clipState)
    {
        CommitView(document, layerIndex);
        Remember(undo, redo, document);
        layerIndex = document.DuplicateSlice(_axis, layerIndex);
        _slice = layerIndex;
        document.MatchLayerSizes(8, 4);
        AnsiPicture picture = LoadView(document, layerIndex);
        cursorX = Math.Clamp(cursorX, 0, picture.Width - 1);
        cursorY = Math.Clamp(cursorY, 0, picture.Height - 1);
        clipState.Selection = null;
        dirty = true;
        status = "Duplicated slice";
    }

    private void AddLayer(
        AnsiPicture document,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        bool deeper,
        ref int layerIndex,
        ref int cursorX,
        ref int cursorY,
        ref bool dirty,
        ref string status,
        EditorClipState clipState)
    {
        Remember(undo, redo, document);
        int insertAt = deeper ? layerIndex : layerIndex + 1;
        layerIndex = document.InsertSlice(_axis, insertAt);
        _slice = layerIndex;
        document.MatchLayerSizes(8, 4);
        AnsiPicture picture = LoadView(document, layerIndex);
        cursorX = Math.Clamp(cursorX, 0, picture.Width - 1);
        cursorY = Math.Clamp(cursorY, 0, picture.Height - 1);
        clipState.Selection = null;
        dirty = true;
        status = deeper ? "Added " + FartherName() + " slice" : "Added " + NearerName() + " slice";
    }

    private void DeleteLayer(
        AnsiPicture document,
        List<AnsiPicture> undo,
        List<AnsiPicture> redo,
        ref int layerIndex,
        ref int cursorX,
        ref int cursorY,
        ref bool dirty,
        ref string status,
        EditorClipState clipState)
    {
        if (document.SliceCount(_axis) <= 1)
        {
            Remember(undo, redo, document);
            AnsiPicture slice = LoadView(document, layerIndex);
            slice.Clear();
            CommitView(document, layerIndex);
            clipState.Selection = null;
            dirty = true;
            status = "Cleared slice";
            return;
        }

        Remember(undo, redo, document);
        document.TryDeleteSlice(_axis, layerIndex);
        layerIndex = Math.Clamp(layerIndex, 0, document.SliceCount(_axis) - 1);
        _slice = layerIndex;
        document.MatchLayerSizes(8, 4);
        AnsiPicture picture = LoadView(document, layerIndex);
        cursorX = Math.Clamp(cursorX, 0, picture.Width - 1);
        cursorY = Math.Clamp(cursorY, 0, picture.Height - 1);
        clipState.Selection = null;
        dirty = true;
        status = "Deleted slice";
    }

    private static AnsiClip CopySelection(AnsiPicture picture, AnsiSelection? selection, int cursorX, int cursorY)
    {
        if (selection is AnsiSelection current)
            return picture.CopyRect(current.Left, current.Top, current.Width, current.Height);

        return picture.CopyRect(cursorX, cursorY, 1, 1);
    }

    private static AnsiSelection? ClampSelection(AnsiSelection? selection, AnsiPicture picture)
    {
        if (selection is null)
            return null;

        if (selection.Left >= picture.Width || selection.Top >= picture.Height)
            return null;

        selection.AnchorX = Math.Clamp(selection.AnchorX, 0, picture.Width - 1);
        selection.AnchorY = Math.Clamp(selection.AnchorY, 0, picture.Height - 1);
        selection.EndX = Math.Clamp(selection.EndX, 0, picture.Width - 1);
        selection.EndY = Math.Clamp(selection.EndY, 0, picture.Height - 1);
        return selection;
    }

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
        cell.Color256 = swatch.Color256;
        cell.Dim = swatch.Dim;
    }

    private static void ClearCell(AnsiPicture picture, int x, int y)
    {
        AnsiCell cell = picture.Rows[y][x];
        cell.Glyph = ' ';
        cell.ColorCode = 0;
        cell.Color256 = false;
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
            Color256 = cell.Color256,
            Dim = cell.Dim,
        };
    }

    private static AnsiSwatch CurrentInk(int palette, AnsiSwatch? sampled) =>
        sampled ?? Palette[palette];

    private static int PaletteMatch(AnsiCell cell) =>
        PaletteMatch(cell.ColorCode, cell.Color256, cell.Dim);

    private static int PaletteMatch(AnsiSwatch swatch) =>
        PaletteMatch(swatch.ColorCode, swatch.Color256, swatch.Dim);

    private static int PaletteMatch(int colorCode, bool color256, bool dim)
    {
        for (int i = 0; i < Palette.Length; i++)
        {
            if (Palette[i].ColorCode == colorCode && Palette[i].Color256 == color256 && Palette[i].Dim == dim)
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
        new() { Name = "brown", ColorCode = 130, Color256 = true, Dim = false },
        new() { Name = "white", ColorCode = 37, Dim = false },
        new() { Name = "bright white", ColorCode = 97, Dim = false },
        new() { Name = "green", ColorCode = 32, Dim = false },
        new() { Name = "cyan", ColorCode = 36, Dim = false },
        new() { Name = "dim", ColorCode = 0, Dim = true },
    ];

    private class EditorClipState
    {
        public AnsiSelection? Selection { get; set; }
        public bool Moving { get; set; }
        public int GrabX { get; set; }
        public int GrabY { get; set; }
        public int OriginLeft { get; set; }
        public int OriginTop { get; set; }
        public AnsiPicture? MoveBase { get; set; }
        public bool MoveRemembered { get; set; }
    }

    private class AnsiSelection
    {
        public int AnchorX { get; set; }
        public int AnchorY { get; set; }
        public int EndX { get; set; }
        public int EndY { get; set; }
        public int Left => Math.Min(AnchorX, EndX);
        public int Top => Math.Min(AnchorY, EndY);
        public int Right => Math.Max(AnchorX, EndX);
        public int Bottom => Math.Max(AnchorY, EndY);
        public int Width => Right - Left + 1;
        public int Height => Bottom - Top + 1;

        public bool Contains(int x, int y) =>
            x >= Left && x <= Right && y >= Top && y <= Bottom;

        public static AnsiSelection Point(int x, int y) => new()
        {
            AnchorX = x,
            AnchorY = y,
            EndX = x,
            EndY = y,
        };

        public static AnsiSelection FromRect(int left, int top, int width, int height) => new()
        {
            AnchorX = left,
            AnchorY = top,
            EndX = left + Math.Max(1, width) - 1,
            EndY = top + Math.Max(1, height) - 1,
        };
    }

    private class SlicePlace
    {
        public int Slice { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
    }

    private class FileListRepeat
    {
        public int Direction { get; set; }
        public long NextAtMs { get; set; }
        public System.Diagnostics.Stopwatch Clock { get; } = System.Diagnostics.Stopwatch.StartNew();
    }

    private enum HelpAction
    {
        None,
        AddDeeper,
        AddShallower,
        Delete,
        Duplicate,
        Deeper,
        Shallower,
        Save,
        Axis,
        MoveFarther,
        MoveNearer,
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
    public bool Color256 { get; set; }
    public bool Dim { get; set; }
}
