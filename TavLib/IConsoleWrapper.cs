namespace Tav;

/// <summary>Abstraction over <see cref="System.Console"/> for I/O and terminal geometry.</summary>
public interface IConsoleWrapper
{
    bool IsOutputRedirected { get; }

    bool IsInputRedirected { get; }

    int WindowWidth { get; }

    void SetCursorVisible(bool visible);

    void Write(string? value);

    void WriteLine(string? value);

    void WriteLine();

    string? ReadLine();

    ConsoleKeyInfo ReadKey(bool intercept);

    /// <summary>Returns a queued key when one is available; does not block.</summary>
    ConsoleKeyInfo? TryReadKey(bool intercept);

    /// <summary>Adds movement keys that are currently held down (W/A/S/D).</summary>
    void MergeHeldMovementKeys(HashSet<char> heldKeys);

    void FlushOutput();

    /// <summary>
    /// True for hosts that can draw the action-rpg player at a fractional (sub-character-cell) pixel offset.
    /// When true, the renderer should leave the player's map cell empty in the text and let the host
    /// draw a smooth overlay glyph instead. Classic text terminals return false and get the baked '@'.
    /// </summary>
    bool SupportsSubCellPlayer { get; }

    /// <summary>
    /// Provides the live floating-point player coordinates and arena layout so a graphical host can
    /// render the player glyph at a precise sub-cell location. Call with null player coordinates to clear
    /// the overlay (e.g. when leaving action-rpg mode). <paramref name="arenaLeft"/> is the leading-space
    /// indent used to center the arena block in the text surface.
    /// </summary>
    void SetActionRpgOverlay(float? playerX, float? playerY, int arenaWidth, int arenaHeight, int arenaLeft);
}

