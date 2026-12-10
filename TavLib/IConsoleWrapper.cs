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

    void FlushOutput();
}

