using System.IO;
using Raylib_cs;

namespace TavRay;

/// <summary>
/// Loads Anonymous Pro for terminal-style rendering.
/// License: <c>Fonts/AnonymousPro-OFL.txt</c>; summary: <c>Fonts/ATTRIBUTION.txt</c>.
/// </summary>
/// <remarks>
/// Raylib’s <c>LoadFontEx(..., null, 0)</c> only builds an atlas for codepoints 32–126. TavLib uses
/// Unicode box drawing (e.g. ┌─│), block elements (e.g. █ health bars), Latin-1 punctuation (·), and general punctuation (— …), so we pass an explicit set.
/// </remarks>
public static class RayMonoFont
{
    private static Font _font;
    private static bool _customLoaded;

    private const int AtlasFontSize = 128;

    /// <summary>CP437 glyphs Anonymous Pro contains that the older atlas left out.</summary>
    private static readonly int[] Cp437FontCodepoints =
    [
        0x0192, 0x03A3, 0x03A6, 0x03A9, 0x0393, 0x0398,
        0x03B1, 0x03B4, 0x03B5, 0x03C0, 0x03C3, 0x03C4, 0x03C6,
        0x2022, 0x221A, 0x221E, 0x2248, 0x2264, 0x2265,
    ];

    /// <summary>Glyphs needed for the in-game terminal surface (ASCII, Latin-1, box drawing, block elements, common dashes/ellipsis).</summary>
    private static readonly int[] TerminalCodepoints = BuildTerminalCodepoints();

    public static Font Font => _font;

    private static int[] BuildTerminalCodepoints()
    {
        const int asciiFirst = 32;
        const int asciiLast = 126;
        const int latin1First = 0xA0;
        const int latin1Last = 0xFF;
        const int boxFirst = 0x2500;
        const int boxLast = 0x257F;
        const int blockFirst = 0x2580;
        const int blockLast = 0x259F;
        int count = (asciiLast - asciiFirst + 1)
            + (latin1Last - latin1First + 1)
            + (boxLast - boxFirst + 1)
            + (blockLast - blockFirst + 1)
            + 3
            + Cp437FontCodepoints.Length;

        var codepoints = new int[count];
        int i = 0;
        for (int cp = asciiFirst; cp <= asciiLast; cp++)
            codepoints[i++] = cp;

        for (int cp = latin1First; cp <= latin1Last; cp++)
            codepoints[i++] = cp;

        for (int cp = boxFirst; cp <= boxLast; cp++)
            codepoints[i++] = cp;

        for (int cp = blockFirst; cp <= blockLast; cp++)
            codepoints[i++] = cp;

        codepoints[i++] = 0x2013;
        codepoints[i++] = 0x2014;
        codepoints[i++] = 0x2026;
        foreach (int cp in Cp437FontCodepoints)
            codepoints[i++] = cp;
        return codepoints;
    }

    public static void Load()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fonts", "AnonymousPro.ttf");
        if (File.Exists(path))
        {
            _font = Raylib.LoadFontEx(path, AtlasFontSize, TerminalCodepoints, TerminalCodepoints.Length);
            Raylib.SetTextureFilter(_font.Texture, TextureFilter.TEXTURE_FILTER_BILINEAR);
            _customLoaded = true;
        }
        else
        {
            _font = Raylib.GetFontDefault();
            _customLoaded = false;
        }
    }

    public static void Unload()
    {
        if (!_customLoaded)
            return;

        Raylib.UnloadFont(_font);
        _customLoaded = false;
        _font = default;
    }
}
