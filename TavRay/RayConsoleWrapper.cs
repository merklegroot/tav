using System.Numerics;
using System.Text;
using Raylib_cs;
using Tav;

namespace TavRay;

/// <summary>
/// Raylib-backed implementation of <see cref="IConsoleWrapper"/>. The goal is the same contract as
/// <see cref="ConsoleWrapper"/>—the rest of the game keeps driving the adventure through writes, reads, and
/// terminal width—while output is ultimately shown inside a Raylib window so the experience looks and feels
/// like a classic console app even though there is no real terminal.
/// </summary>
/// <remarks>
/// Game logic may run on a worker thread. On the main thread, call <see cref="DrawPresentedFrame"/> after
/// <c>ClearBackground</c>, then <see cref="CollectInputAfterPresent"/> immediately after <c>EndDrawing</c>.
/// Call <see cref="CollectInputAfterPresent"/> right after <c>EndDrawing</c> (after raylib’s <c>PollInputEvents</c>).
/// Keys are read with <see cref="Raylib.IsKeyPressed"/> the same way Starflight does, plus <see cref="Raylib.GetCharPressed"/>
/// for punctuation and non‑US layouts. (The <c>GetKeyPressed</c> queue is not used; it was unreliable with this host.)
/// Output is accumulated from <see cref="Write"/> / <see cref="WriteLine"/> and committed on <see cref="FlushOutput"/>.
/// <see cref="ReadLine"/> is still a stub (redirected stdin paths).
/// </remarks>
public class RayConsoleWrapper : IConsoleWrapper
{
    private const string HomeClearSequence = "\u001b[H\u001b[2J";

    /// <summary>Raylib order for A–Z; do not assume <c>KEY_B == KEY_A + 1</c> at runtime.</summary>
    private static readonly KeyboardKey[] LetterKeys =
    [
        KeyboardKey.KEY_A, KeyboardKey.KEY_B, KeyboardKey.KEY_C, KeyboardKey.KEY_D, KeyboardKey.KEY_E,
        KeyboardKey.KEY_F, KeyboardKey.KEY_G, KeyboardKey.KEY_H, KeyboardKey.KEY_I, KeyboardKey.KEY_J,
        KeyboardKey.KEY_K, KeyboardKey.KEY_L, KeyboardKey.KEY_M, KeyboardKey.KEY_N, KeyboardKey.KEY_O,
        KeyboardKey.KEY_P, KeyboardKey.KEY_Q, KeyboardKey.KEY_R, KeyboardKey.KEY_S, KeyboardKey.KEY_T,
        KeyboardKey.KEY_U, KeyboardKey.KEY_V, KeyboardKey.KEY_W, KeyboardKey.KEY_X, KeyboardKey.KEY_Y,
        KeyboardKey.KEY_Z,
    ];

    private static readonly KeyboardKey[] DigitKeys =
    [
        KeyboardKey.KEY_ZERO, KeyboardKey.KEY_ONE, KeyboardKey.KEY_TWO, KeyboardKey.KEY_THREE,
        KeyboardKey.KEY_FOUR, KeyboardKey.KEY_FIVE, KeyboardKey.KEY_SIX, KeyboardKey.KEY_SEVEN,
        KeyboardKey.KEY_EIGHT, KeyboardKey.KEY_NINE,
    ];

    private readonly object _ioLock = new();
    private readonly object _keyLock = new();
    private readonly StringBuilder _buffer = new();
    private string _presented = "";
    private volatile int _cachedScreenWidth = 720;
    private readonly Queue<ConsoleKeyInfo> _keys = new();
    private readonly Queue<PointerCell> _clicks = new();
    private bool _pointerHeld;
    private int _lastPointerColumn = -1;
    private int _lastPointerRow = -1;
    private bool _rightPointerHeld;
    private int _lastRightPointerColumn = -1;
    private int _lastRightPointerRow = -1;
    private float _contentX = 16f;
    private float _contentY = 16f;
    private float _cellWidth = 8f;
    private float _lineHeight = 16f;
    private int _heldDirDx;
    private int _heldDirDy;
    private int _heldArrowDy;
    private SmoothScrollRegion _pendingScroll;
    private SmoothScrollRegion _pendingScroll2;
    private SmoothScrollRegion _presentedScroll;
    private SmoothScrollRegion _presentedScroll2;
    private ScaledPicture[] _pendingPictures = [];
    private ScaledPicture[] _presentedPictures = [];
    private PortraitNudge? _pendingNudge;
    private PortraitNudge? _presentedNudge;
    private SelectionOverlay? _pendingSelection;
    private SelectionOverlay? _presentedSelection;
    private EditorLayerOverlay? _pendingLayers;
    private EditorLayerOverlay? _presentedLayers;
    private EditorCanvasOverlay? _pendingCanvas;
    private EditorCanvasOverlay? _presentedCanvas;
    private EditorLayerPanel? _pendingLayerPanel;
    private EditorLayerPanel? _presentedLayerPanel;
    private readonly ViewCamera _view = new();

    public ViewCamera View => _view;

    public RayConsoleWrapper()
    {
        ViewCamera.Current = _view;
    }

    public bool IsOutputRedirected => false;

    public bool IsInputRedirected => false;

    public bool SupportsHeldDirection => true;

    public bool SupportsSubCellScroll => true;

    public bool SupportsPointer => true;

    private double _cellHeightToWidthRatio = 2.0;

    public double CellHeightToWidthRatio => Volatile.Read(ref _cellHeightToWidthRatio);

    public int WindowWidth
    {
        get
        {
            int w = _cachedScreenWidth;
            return w > 0 ? w : AdventureLayout.ScreenWidth + 1;
        }
    }

    public void SetCursorVisible(bool visible)
    {
        // The pixel host uses the system mouse pointer. Keep it visible.
    }

    public void Write(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return;

        lock (_ioLock)
            AppendWithClearReset(value);
    }

    public void WriteLine(string? value)
    {
        lock (_ioLock)
        {
            AppendWithClearReset(value ?? "");
            _buffer.Append('\n');
        }
    }

    public void WriteLine()
    {
        lock (_ioLock)
            _buffer.Append('\n');
    }

    public string? ReadLine() => null;

    public ConsoleKeyInfo ReadKey(bool intercept)
    {
        lock (_keyLock)
        {
            while (_keys.Count == 0)
            {
                // Direct console.Write paths (e.g. inventory) never call FlushOutput; the real terminal
                // shows writes immediately. Mirror that by publishing the buffer before we block for input.
                lock (_ioLock)
                    PublishLocked();

                Monitor.Wait(_keyLock);
            }

            lock (_ioLock)
                PublishLocked();

            return _keys.Dequeue();
        }
    }

    public bool TryReadKey(out ConsoleKeyInfo key)
    {
        lock (_keyLock)
        {
            if (_keys.Count == 0)
            {
                key = default;
                return false;
            }

            key = _keys.Dequeue();
            return true;
        }
    }

    public PointerCell? TryReadPointer()
    {
        lock (_keyLock)
        {
            if (_clicks.Count == 0)
                return null;

            return _clicks.Dequeue();
        }
    }

    public void WaitForInput()
    {
        lock (_keyLock)
        {
            while (_keys.Count == 0 && _clicks.Count == 0)
            {
                lock (_ioLock)
                    PublishLocked();

                Monitor.Wait(_keyLock);
            }

            lock (_ioLock)
                PublishLocked();
        }
    }

    public bool TryGetHeldDirection(out int dx, out int dy)
    {
        lock (_keyLock)
        {
            dx = _heldDirDx;
            dy = _heldDirDy;
            return dx != 0 || dy != 0;
        }
    }

    public int HeldVerticalArrow()
    {
        lock (_keyLock)
            return _heldArrowDy;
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
        lock (_ioLock)
        {
            _pendingScroll = new SmoothScrollRegion
            {
                FirstRow = firstRow,
                RowCount = rowCount,
                OffsetRows = (float)Math.Clamp(offsetRows, 0, 1),
                FirstColumn = firstColumn,
                ColumnCount = columnCount,
                OffsetColumns = (float)Math.Clamp(offsetColumns, 0, 1),
                RestoreOverflowRule = restoreOverflowRule,
                Fade = (float)Math.Clamp(fade, 0, 1),
                FadeLines = fadeLines ?? [],
                FadeShrinks = fadeShrinks,
            };
        }
    }

    public void SetSecondarySmoothScrollRegion(
        int firstRow,
        int rowCount,
        double offsetRows,
        int firstColumn,
        int columnCount,
        double offsetColumns,
        string? restoreOverflowLine = null,
        string? overflowLine = null,
        double fade = 0,
        string[]? fadeLines = null,
        bool fadeShrinks = false)
    {
        lock (_ioLock)
        {
            _pendingScroll2 = new SmoothScrollRegion
            {
                FirstRow = firstRow,
                RowCount = rowCount,
                OffsetRows = (float)Math.Clamp(offsetRows, 0, 1),
                FirstColumn = firstColumn,
                ColumnCount = columnCount,
                OffsetColumns = (float)Math.Clamp(offsetColumns, 0, 1),
                RestoreOverflowLine = restoreOverflowLine ?? "",
                OverflowLine = overflowLine ?? "",
                Fade = (float)Math.Clamp(fade, 0, 1),
                FadeLines = fadeLines ?? [],
                FadeShrinks = fadeShrinks,
            };
        }
    }

    public void SetScaledPictures(IReadOnlyList<ScaledPicture> pictures)
    {
        var copy = new ScaledPicture[pictures.Count];
        for (int i = 0; i < pictures.Count; i++)
            copy[i] = pictures[i];

        lock (_ioLock)
            _pendingPictures = copy;
    }

    public void SetPortraitNudge(PortraitNudge? nudge)
    {
        lock (_ioLock)
            _pendingNudge = nudge;
    }

    public void SetSelectionOverlay(SelectionOverlay? overlay)
    {
        lock (_ioLock)
            _pendingSelection = overlay;
    }

    public void SetEditorLayerOverlay(EditorLayerOverlay? overlay)
    {
        lock (_ioLock)
            _pendingLayers = overlay;
    }

    public void SetEditorCanvasOverlay(EditorCanvasOverlay? overlay)
    {
        lock (_ioLock)
            _pendingCanvas = overlay;
    }

    public void SetEditorLayerPanel(EditorLayerPanel? panel)
    {
        lock (_ioLock)
            _pendingLayerPanel = panel;
    }

    public void FlushOutput()
    {
        lock (_ioLock)
            PublishLocked();
    }

    private void PublishLocked()
    {
        _presented = _buffer.ToString();
        _presentedScroll = _pendingScroll;
        _presentedScroll2 = _pendingScroll2;
        _presentedPictures = _pendingPictures;
        _presentedNudge = _pendingNudge;
        _presentedSelection = _pendingSelection;
        _presentedLayers = _pendingLayers;
        _presentedCanvas = _pendingCanvas;
        _presentedLayerPanel = _pendingLayerPanel;
    }

    /// <summary>Last flushed screen text (ANSI), for CI snapshot dumps.</summary>
    public string GetPresentedText()
    {
        lock (_ioLock)
            return _presented.Length > 0 ? _presented : _buffer.ToString();
    }

    /// <summary>Main-thread only: call right after <c>EndDrawing</c> (after raylib’s internal <c>PollInputEvents</c>).</summary>
    public void CollectInputAfterPresent()
    {
        if (Raylib.IsWindowReady())
            _cachedScreenWidth = Raylib.GetScreenWidth();

        EnqueueKeyboardInput();
        EnqueuePointerInput();
    }

    /// <summary>Main-thread only: after <c>ClearBackground</c>, apply cursor requests and draw the last flushed screen.</summary>
    public void DrawPresentedFrame(Rectangle contentArea)
    {
        if (Raylib.IsWindowReady())
            Raylib.ShowCursor();

        string surface;
        SmoothScrollRegion scroll;
        SmoothScrollRegion scroll2;
        ScaledPicture[] pictures;
        PortraitNudge? nudge;
        SelectionOverlay? selection;
        EditorLayerOverlay? layers;
        EditorCanvasOverlay? canvas;
        EditorLayerPanel? layerPanel;
        lock (_ioLock)
        {
            surface = _presented;
            scroll = _presentedScroll;
            scroll2 = _presentedScroll2;
            pictures = _presentedPictures;
            nudge = _presentedNudge;
            selection = _presentedSelection;
            layers = _presentedLayers;
            canvas = _presentedCanvas;
            layerPanel = _presentedLayerPanel;
        }

        float ratio = AnsiConsoleRenderer.DrawScreen(surface, RayMonoFont.Font, contentArea, scroll, scroll2, pictures, nudge);
        AnsiConsoleRenderer.DrawEditorLayerOverlay(RayMonoFont.Font, contentArea, layers);
        AnsiConsoleRenderer.DrawEditorCanvasOverlay(RayMonoFont.Font, contentArea, canvas);
        AnsiConsoleRenderer.DrawSelectionOverlay(RayMonoFont.Font, contentArea, selection);
        AnsiConsoleRenderer.DrawEditorLayerPanel(RayMonoFont.Font, contentArea, layerPanel);
        if (ratio > 0f)
            Volatile.Write(ref _cellHeightToWidthRatio, ratio);

        AnsiConsoleRenderer.MeasureGrid(RayMonoFont.Font, contentArea, out float cellWidth, out float lineHeight);
        lock (_ioLock)
        {
            _contentX = contentArea.X;
            _contentY = contentArea.Y;
            _cellWidth = cellWidth;
            _lineHeight = lineHeight;
        }
    }

    private void AppendWithClearReset(string value)
    {
        while (true)
        {
            int idx = value.IndexOf(HomeClearSequence, StringComparison.Ordinal);
            if (idx < 0)
            {
                _buffer.Append(value);
                return;
            }

            _buffer.Clear();
            _pendingPictures = [];
            _pendingSelection = null;
            _pendingLayers = null;
            _pendingCanvas = null;
            value = string.Concat(value.AsSpan(0, idx), value.AsSpan(idx + HomeClearSequence.Length));
            if (value.Length == 0)
                return;
        }
    }

    private void EnqueueKeyboardInput()
    {
        bool shift = Raylib.IsKeyDown(KeyboardKey.KEY_LEFT_SHIFT) ||
                     Raylib.IsKeyDown(KeyboardKey.KEY_RIGHT_SHIFT);
        bool ctrl = Raylib.IsKeyDown(KeyboardKey.KEY_LEFT_CONTROL) ||
                    Raylib.IsKeyDown(KeyboardKey.KEY_RIGHT_CONTROL) ||
                    Raylib.IsKeyDown(KeyboardKey.KEY_LEFT_SUPER) ||
                    Raylib.IsKeyDown(KeyboardKey.KEY_RIGHT_SUPER);
        bool alt = Raylib.IsKeyDown(KeyboardKey.KEY_LEFT_ALT) ||
                   Raylib.IsKeyDown(KeyboardKey.KEY_RIGHT_ALT);

        bool capsLock = Raylib.IsKeyDown(KeyboardKey.KEY_CAPS_LOCK);

        void Press(KeyboardKey kb, ConsoleKeyInfo ki)
        {
            if (Raylib.IsKeyPressed(kb))
                EnqueueKey(ki);
        }

        bool escapePressed = Raylib.IsKeyPressed(KeyboardKey.KEY_ESCAPE);
        if (escapePressed)
            EnqueueKey(new ConsoleKeyInfo('\u001b', ConsoleKey.Escape, shift, alt, ctrl));
        Press(KeyboardKey.KEY_ENTER, new ConsoleKeyInfo('\r', ConsoleKey.Enter, shift, alt, ctrl));
        Press(KeyboardKey.KEY_KP_ENTER, new ConsoleKeyInfo('\r', ConsoleKey.Enter, shift, alt, ctrl));
        Press(KeyboardKey.KEY_TAB, new ConsoleKeyInfo('\t', ConsoleKey.Tab, shift, alt, ctrl));
        Press(KeyboardKey.KEY_BACKSPACE, new ConsoleKeyInfo('\0', ConsoleKey.Backspace, shift, alt, ctrl));
        Press(KeyboardKey.KEY_UP, new ConsoleKeyInfo('\0', ConsoleKey.UpArrow, shift, alt, ctrl));
        Press(KeyboardKey.KEY_DOWN, new ConsoleKeyInfo('\0', ConsoleKey.DownArrow, shift, alt, ctrl));
        Press(KeyboardKey.KEY_LEFT, new ConsoleKeyInfo('\0', ConsoleKey.LeftArrow, shift, alt, ctrl));
        Press(KeyboardKey.KEY_RIGHT, new ConsoleKeyInfo('\0', ConsoleKey.RightArrow, shift, alt, ctrl));
        Press(KeyboardKey.KEY_DELETE, new ConsoleKeyInfo('\0', ConsoleKey.Delete, shift, alt, ctrl));
        Press(KeyboardKey.KEY_HOME, new ConsoleKeyInfo('\0', ConsoleKey.Home, shift, alt, ctrl));
        Press(KeyboardKey.KEY_END, new ConsoleKeyInfo('\0', ConsoleKey.End, shift, alt, ctrl));
        Press(KeyboardKey.KEY_PAGE_UP, new ConsoleKeyInfo('\0', ConsoleKey.PageUp, shift, alt, ctrl));
        Press(KeyboardKey.KEY_PAGE_DOWN, new ConsoleKeyInfo('\0', ConsoleKey.PageDown, shift, alt, ctrl));
        Press(KeyboardKey.KEY_SPACE, new ConsoleKeyInfo(' ', ConsoleKey.Spacebar, shift, alt, ctrl));

        for (int i = 0; i < LetterKeys.Length; i++)
        {
            if (!Raylib.IsKeyPressed(LetterKeys[i]))
                continue;

            char upper = (char)('A' + i);
            bool wantUpper = shift ^ capsLock;
            char keyChar = wantUpper ? upper : char.ToLowerInvariant(upper);
            EnqueueKey(new ConsoleKeyInfo(keyChar, (ConsoleKey)upper, shift, alt, ctrl));
        }

        for (int i = 0; i < DigitKeys.Length; i++)
        {
            if (!Raylib.IsKeyPressed(DigitKeys[i]))
                continue;

            char d = (char)('0' + i);
            EnqueueKey(new ConsoleKeyInfo(d, (ConsoleKey)d, shift, alt, ctrl));
        }

        int ch;
        while ((ch = Raylib.GetCharPressed()) != 0)
        {
            if (ch is '\r' or '\n')
            {
                EnqueueKey(new ConsoleKeyInfo('\r', ConsoleKey.Enter, shift, alt, ctrl));
                continue;
            }

            if (ch == '\b')
            {
                EnqueueKey(new ConsoleKeyInfo('\0', ConsoleKey.Backspace, shift, alt, ctrl));
                continue;
            }

            if (ch == '\t')
            {
                EnqueueKey(new ConsoleKeyInfo('\t', ConsoleKey.Tab, shift, alt, ctrl));
                continue;
            }

            if (ch == 27)
            {
                if (!escapePressed)
                    EnqueueKey(new ConsoleKeyInfo('\u001b', ConsoleKey.Escape, shift, alt, ctrl));
                continue;
            }

            if (ch < 32)
                continue;

            if (ch > char.MaxValue)
                continue;

            char c = (char)ch;
            if (char.IsAsciiLetter(c) || char.IsAsciiDigit(c))
                continue;
            if (ctrl && c is '+' or '-' or '=' or '0')
                continue;

            EnqueueKey(new ConsoleKeyInfo(c, KeyFromChar(c), shift, alt, ctrl));
        }

        // Sample held pan on the main thread; game code reads via TryGetHeldDirection.
        int heldDx = 0;
        int heldDy = 0;
        if (Raylib.IsKeyDown(KeyboardKey.KEY_LEFT) || Raylib.IsKeyDown(KeyboardKey.KEY_A))
            heldDx--;
        if (Raylib.IsKeyDown(KeyboardKey.KEY_RIGHT) || Raylib.IsKeyDown(KeyboardKey.KEY_D)
            || Raylib.IsKeyDown(KeyboardKey.KEY_E))
            heldDx++;
        if (Raylib.IsKeyDown(KeyboardKey.KEY_UP) || Raylib.IsKeyDown(KeyboardKey.KEY_W)
            || Raylib.IsKeyDown(KeyboardKey.KEY_N))
            heldDy--;
        if (Raylib.IsKeyDown(KeyboardKey.KEY_DOWN) || Raylib.IsKeyDown(KeyboardKey.KEY_S))
            heldDy++;

        int heldArrowDy = 0;
        if (Raylib.IsKeyDown(KeyboardKey.KEY_UP))
            heldArrowDy--;
        if (Raylib.IsKeyDown(KeyboardKey.KEY_DOWN))
            heldArrowDy++;

        lock (_keyLock)
        {
            _heldDirDx = heldDx;
            _heldDirDy = heldDy;
            _heldArrowDy = heldArrowDy;
        }
    }

    private static ConsoleKey KeyFromChar(char ch)
    {
        if (ch is >= 'a' and <= 'z')
            return (ConsoleKey)char.ToUpperInvariant(ch);
        if (ch is >= 'A' and <= 'Z')
            return (ConsoleKey)ch;
        if (ch is >= '0' and <= '9')
            return (ConsoleKey)ch;
        if (ch == ' ')
            return ConsoleKey.Spacebar;

        return ConsoleKey.Spacebar;
    }

    private void EnqueuePointerInput()
    {
        EnqueuePointerButton(MouseButton.MOUSE_BUTTON_LEFT, right: false);
        EnqueuePointerButton(MouseButton.MOUSE_BUTTON_RIGHT, right: true);
    }

    private void EnqueuePointerButton(MouseButton button, bool right)
    {
        bool pressed = Raylib.IsMouseButtonPressed(button);
        bool held = Raylib.IsMouseButtonDown(button);
        if (!held)
        {
            if (right)
            {
                _rightPointerHeld = false;
                _lastRightPointerColumn = -1;
                _lastRightPointerRow = -1;
                return;
            }

            if (_pointerHeld)
            {
                lock (_keyLock)
                {
                    _clicks.Enqueue(new PointerCell
                    {
                        Column = Math.Max(0, _lastPointerColumn),
                        Row = Math.Max(0, _lastPointerRow),
                        Released = true,
                    });
                    Monitor.PulseAll(_keyLock);
                }
            }

            _pointerHeld = false;
            _lastPointerColumn = -1;
            _lastPointerRow = -1;
            return;
        }

        float cellWidth;
        float lineHeight;
        float contentX;
        float contentY;
        lock (_ioLock)
        {
            cellWidth = _cellWidth;
            lineHeight = _lineHeight;
            contentX = _contentX;
            contentY = _contentY;
        }

        if (cellWidth < 1f || lineHeight < 1f)
            return;

        Vector2 mouse = Raylib.GetMousePosition();
        int column = (int)MathF.Floor((mouse.X - contentX) / cellWidth);
        int row = (int)MathF.Floor((mouse.Y - contentY) / lineHeight);
        if (column < 0 || row < 0)
            return;

        int lastColumn = right ? _lastRightPointerColumn : _lastPointerColumn;
        int lastRow = right ? _lastRightPointerRow : _lastPointerRow;
        bool heldFlag = right ? _rightPointerHeld : _pointerHeld;
        if (!pressed && column == lastColumn && row == lastRow)
            return;

        bool dragging = heldFlag && !pressed;
        if (right)
        {
            _rightPointerHeld = true;
            _lastRightPointerColumn = column;
            _lastRightPointerRow = row;
        }
        else
        {
            _pointerHeld = true;
            _lastPointerColumn = column;
            _lastPointerRow = row;
        }

        lock (_keyLock)
        {
            _clicks.Enqueue(new PointerCell { Column = column, Row = row, Dragging = dragging, Right = right });
            Monitor.PulseAll(_keyLock);
        }
    }

    private void EnqueueKey(ConsoleKeyInfo ki)
    {
        lock (_keyLock)
        {
            _keys.Enqueue(ki);
            Monitor.PulseAll(_keyLock);
        }
    }
}
