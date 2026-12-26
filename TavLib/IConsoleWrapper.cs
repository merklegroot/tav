namespace Tav;

/// <summary>Abstraction over <see cref="System.Console"/> for I/O and terminal geometry.</summary>
public interface IConsoleWrapper
{
    bool IsOutputRedirected { get; }

    bool IsInputRedirected { get; }

    int WindowWidth { get; }

    /// <summary>
    /// True when the host samples physical key-down each frame (e.g. Raylib).
    /// When false, callers should use discrete <see cref="ReadKey"/> / <see cref="TryReadKey"/> for movement.
    /// </summary>
    bool SupportsHeldDirection { get; }

    /// <summary>True when <see cref="SetSmoothScrollRegion"/> draws sub-cell offsets (pixel hosts).</summary>
    bool SupportsSubCellScroll { get; }

    /// <summary>On-screen height of one text row divided by the width of one column (≈2 for typical terminals).</summary>
    double CellHeightToWidthRatio { get; }

    void SetCursorVisible(bool visible);

    void Write(string? value);

    void WriteLine(string? value);

    void WriteLine();

    string? ReadLine();

    ConsoleKeyInfo ReadKey(bool intercept);

    /// <summary>Non-blocking key read. Returns false when the queue is empty.</summary>
    bool TryReadKey(out ConsoleKeyInfo key);

    /// <summary>
    /// Latest held pan direction in map/WASD space (<c>dx</c>/<c>dy</c> each in -1..1).
    /// Meaningful when <see cref="SupportsHeldDirection"/> is true; otherwise always returns false with zeros.
    /// </summary>
    bool TryGetHeldDirection(out int dx, out int dy);

    /// <summary>Up or down arrow while it is held: -1, 1, or 0. Hosts that only see key presses return 0.</summary>
    int HeldVerticalArrow() => 0;

    /// <summary>
    /// Asks a pixel-capable host to draw the rectangle of rows <paramref name="firstRow"/>..+<paramref name="rowCount"/>
    /// and columns <paramref name="firstColumn"/>..+<paramref name="columnCount"/> (each inclusive of one extra overflow
    /// row/column) shifted up by <paramref name="offsetRows"/> and left by <paramref name="offsetColumns"/> (each 0..1 of a
    /// cell), clipped to the region. Applies to the next flushed frame. Pass zeros to clear. Text consoles ignore it.
    /// </summary>
    void SetSmoothScrollRegion(
        int firstRow,
        int rowCount,
        double offsetRows,
        int firstColumn,
        int columnCount,
        double offsetColumns,
        bool restoreOverflowRule = false,
        double fade = 0,
        string[]? fadeLines = null,
        bool fadeShrinks = false);

    /// <summary>A second region, same rules as <see cref="SetSmoothScrollRegion"/>. Used so the room card and mini-map can glide on one frame.</summary>
    void SetSecondarySmoothScrollRegion(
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
    }

    /// <summary>
    /// Pictures scaled into cell rectangles on the next flushed frame. Text consoles ignore them.
    /// A new frame (the home-and-clear sequence) drops pictures set for the previous one.
    /// Pass them again after that clear, before the flush. They stay up while the frame waits for a key.
    /// </summary>
    void SetScaledPictures(IReadOnlyList<ScaledPicture> pictures)
    {
    }

    /// <summary>
    /// Shifts a portrait rectangle on the next flushed frame. Pass null to draw it in place.
    /// Text consoles ignore it. A frame that does not set a nudge draws the portrait still.
    /// </summary>
    void SetPortraitNudge(PortraitNudge? nudge)
    {
    }

    /// <summary>
    /// Draws a selection highlight on the next flushed frame. Pass null to clear it.
    /// Text consoles ignore it. A frame that does not set an overlay draws none.
    /// </summary>
    void SetSelectionOverlay(SelectionOverlay? overlay)
    {
    }

    /// <summary>
    /// Draws every editor layer on the next flushed frame. The active layer stays solid.
    /// Text consoles ignore it. A frame that does not set an overlay draws none.
    /// </summary>
    void SetEditorLayerOverlay(EditorLayerOverlay? overlay)
    {
    }

    /// <summary>
    /// Draws the editor canvas border and grid on the next flushed frame. Pass null to clear it.
    /// Text consoles ignore it. A frame that does not set an overlay draws none.
    /// </summary>
    void SetEditorCanvasOverlay(EditorCanvasOverlay? overlay)
    {
    }

    /// <summary>
    /// Draws the editor's graphical layer stack on the next flushed frame. Pass null to clear it.
    /// Text consoles ignore it. A frame that does not set an overlay draws none.
    /// </summary>
    void SetEditorLayerPanel(EditorLayerPanel? panel)
    {
    }

    void FlushOutput();

    /// <summary>True when the host can report a click as a text cell.</summary>
    bool SupportsPointer => false;

    /// <summary>Takes the next pointer cell, if one is waiting. Null when the queue is empty.</summary>
    PointerCell? TryReadPointer() => null;

    /// <summary>Blocks until a key or a click is waiting. The caller then reads whichever arrived.</summary>
    void WaitForInput()
    {
    }
}

/// <summary>A mouse cell. <see cref="Dragging"/> is set while the button stays down after the press.</summary>
public class PointerCell
{
    public int Column { get; init; }
    public int Row { get; init; }
    public bool Dragging { get; init; }
    public bool Right { get; init; }

    /// <summary>True for the single event sent when the button is released.</summary>
    public bool Released { get; init; }
}

