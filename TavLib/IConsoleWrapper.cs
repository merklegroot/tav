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
}

