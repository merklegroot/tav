using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Raylib_cs;

namespace TavRay;

/// <summary>
/// The text in rows <see cref="FirstRow"/>..+<see cref="RowCount"/> and columns <see cref="FirstColumn"/>..+<see cref="ColumnCount"/>
/// (each inclusive of one extra overflow row/column) is drawn shifted up by <see cref="OffsetRows"/> of a line and left by
/// <see cref="OffsetColumns"/> of a column, clipped to the region. Text outside those columns is drawn in place.
/// </summary>
public struct SmoothScrollRegion
{
    public int FirstRow { get; init; }
    public int RowCount { get; init; }
    public float OffsetRows { get; init; }
    public int FirstColumn { get; init; }
    public int ColumnCount { get; init; }
    public float OffsetColumns { get; init; }

    /// <summary>After the shift, repaint a gray └─┘ on the overflow row so a map frame stays put.</summary>
    public bool RestoreOverflowRule { get; init; }

    /// <summary>Redraw this text on the overflow row after the shift clears it.</summary>
    public string RestoreOverflowLine { get; init; }

    /// <summary>Next room-card row, drawn on the overflow row instead of replacing restored text.</summary>
    public string OverflowLine { get; init; }

    /// <summary>How much of <see cref="FadeLines"/> covers the room card. The card stays put.</summary>
    public float Fade { get; init; }

    /// <summary>The floor fading in over the room card already on screen.</summary>
    public string[] FadeLines { get; init; }

    /// <summary>The floor you are leaving shrinks as it fades. Otherwise it grows.</summary>
    public bool FadeShrinks { get; init; }

    public readonly bool IsActive =>
        RowCount > 0 && ColumnCount > 0 && (OffsetRows > 0f || OffsetColumns > 0f || Fade > 0f);
}

/// <summary>Parses common ANSI SGR sequences and draws text with the font supplied by <see cref="RayMonoFont"/>.</summary>
internal static class AnsiConsoleRenderer
{
    private const int FullBlockCodepoint = 0x2588;
    private const int UpperHalfBlockCodepoint = 0x2580;
    private const int LowerHalfBlockCodepoint = 0x2584;
    private const int LeftHalfBlockCodepoint = 0x258C;
    private const int RightHalfBlockCodepoint = 0x2590;
    private const int LightShadeCodepoint = 0x2591;
    private const int MediumShadeCodepoint = 0x2592;
    private const int DarkShadeCodepoint = 0x2593;
    private const int SmileyCodepoint = 0x263A;
    private const int LockCodepoint = 0x26BF;
    private const int UpTriangleCodepoint = 0x25B2;
    private const int DownTriangleCodepoint = 0x25BC;
    private const int IntersectionCodepoint = 0x2229;
    private const int UnionCodepoint = 0x222A;
    private const int RiseDiagonalCodepoint = 0x2571;
    private const int FallDiagonalCodepoint = 0x2572;

    /// <summary>
    /// Font size is the largest that fits this grid. Taller or wider screens keep the same size;
    /// room descriptions are shortened instead of shrinking the type.
    /// </summary>
    private const int ReferenceRows = Tav.AdventureLayout.ScreenRows;
    private const int ReferenceColumns = Tav.AdventureLayout.ScreenWidth;

    private static readonly Color DefaultFg = new((byte)228, (byte)228, (byte)228, (byte)255);

    /// <summary>Alpha applied while an upright room picture fades on a stair.</summary>
    private static byte _glyphAlpha = 255;

    /// <summary>A room name lifted off the tilted map so the letters stay upright.</summary>
    private class MapLabel
    {
        public string Text { get; init; } = "";
        public float X { get; init; }
        public float Y { get; init; }
        public float Width { get; init; }
        public float Height { get; init; }
        public Color Color { get; init; }
    }

    /// <summary>Near-black sampled from the adventure-screen shots.</summary>
    internal static readonly Color Background = new((byte)20, (byte)20, (byte)20, (byte)255);

    /// <summary>Room card, rasterized once per frame so its walls stay put while the panel clips them.</summary>
    private static RenderTexture2D _roomMap;
    private static int _roomMapW;
    private static int _roomMapH;
    private static bool _roomMapReady;

    /// <summary>Visible room-map window, copied so the tilt shader can sample a 0–1 image.</summary>
    private static RenderTexture2D _mapView;
    private static int _mapViewW;
    private static int _mapViewH;
    private static bool _mapViewReady;

    private static Shader _mapTilt;
    private static bool _mapTiltTried;
    private static bool _mapTiltReady;
    private static int _mapTiltFarLoc;

    private static RenderTexture2D _floorPicture;
    private static int _floorPictureW;
    private static int _floorPictureH;
    private static bool _floorPictureReady;
    private static Shader _floorTilt;
    private static bool _floorTiltTried;
    private static bool _floorTiltReady;
    private static int _floorTiltFarLoc;

    /// <summary>Yaw of a room picture, in radians. Mouse drag turns it.</summary>
    private static float _pictureYaw;

    /// <summary>Pitch of a room picture, in radians. Mouse drag turns it.</summary>
    private static float _picturePitch;

    private static bool _pictureDragging;
    private static Vector2 _pictureDragLast;
    private static bool _pictureOrbitHeld;
    private static string _pictureSettledRoomId = "";
    private static bool _pictureTraveling;
    private static float _pictureSavedYaw;
    private static float _pictureSavedPitch;
    private static bool _pictureOrbitPushed;

    /// <summary>Camera distance used when a layered picture is turned.</summary>
    private const float PictureOrbitFocal = 520f;

    /// <summary>Pitch stops short of flipping the picture upside down.</summary>
    private const float PictureOrbitPitchLimit = 1.15f;

    /// <summary>Far edge of the tilted map, as a fraction of the near edge.</summary>
    private const float MapTiltFarScale = 0.62f;

    /// <summary>Rasterize the tilted map larger than the screen so thin walls survive the warp.</summary>
    private const int MapTiltRaster = 3;

    private const string MapTiltFragment = """
        #version 330
        in vec2 fragTexCoord;
        in vec4 fragColor;
        uniform sampler2D texture0;
        uniform vec4 colDiffuse;
        uniform float farScale;
        out vec4 finalColor;

        vec4 sampleMap(vec2 uv)
        {
            vec2 size = vec2(textureSize(texture0, 0));
            vec2 coord = uv * size - 0.5;
            vec2 f = fract(coord);
            vec2 texel = 1.0 / size;
            vec2 base = (floor(coord) + 0.5) * texel;
            vec4 c00 = texture(texture0, base);
            vec4 c10 = texture(texture0, base + vec2(texel.x, 0.0));
            vec4 c01 = texture(texture0, base + vec2(0.0, texel.y));
            vec4 c11 = texture(texture0, base + texel);
            return mix(mix(c00, c10, f.x), mix(c01, c11, f.x), f.y);
        }

        void main()
        {
            // The near edge stays full width. The far edge narrows, and rows compress toward it.
            float v = fragTexCoord.y;
            float srcY = (v * farScale) / max(0.0001, 1.0 - v * (1.0 - farScale));
            float width = farScale / max(0.0001, farScale + (1.0 - farScale) * srcY);
            float srcX = (fragTexCoord.x - 0.5) / width + 0.5;
            if (srcX < 0.0 || srcX > 1.0 || srcY < 0.0 || srcY > 1.0)
                discard;

            // Thicken strokes by a couple of source texels so corner joins survive the warp.
            // The radius stays small enough that door gaps and stair steps remain open.
            vec2 uv = vec2(srcX, srcY);
            vec2 texel = 1.0 / vec2(textureSize(texture0, 0));
            vec3 ground = vec3(20.0 / 255.0);
            vec4 best = sampleMap(uv);
            float bestInk = length(best.rgb - ground);
            for (int iy = -2; iy <= 2; iy++)
            {
                for (int ix = -2; ix <= 2; ix++)
                {
                    if (ix == 0 && iy == 0)
                        continue;

                    vec4 c = sampleMap(uv + vec2(float(ix), float(iy)) * texel);
                    float ink = length(c.rgb - ground);
                    if (ink > bestInk)
                    {
                        bestInk = ink;
                        best = c;
                    }
                }
            }

            finalColor = best * colDiffuse * fragColor;
        }
        """;

    private const string FloorTiltFragment = """
        #version 330
        in vec2 fragTexCoord;
        in vec4 fragColor;
        uniform sampler2D texture0;
        uniform vec4 colDiffuse;
        uniform float farScale;
        out vec4 finalColor;

        vec4 sampleMap(vec2 uv)
        {
            vec2 size = vec2(textureSize(texture0, 0));
            vec2 coord = uv * size - 0.5;
            vec2 f = fract(coord);
            vec2 texel = 1.0 / size;
            vec2 base = (floor(coord) + 0.5) * texel;
            vec4 c00 = texture(texture0, base);
            vec4 c10 = texture(texture0, base + vec2(texel.x, 0.0));
            vec4 c01 = texture(texture0, base + vec2(0.0, texel.y));
            vec4 c11 = texture(texture0, base + texel);
            return mix(mix(c00, c10, f.x), mix(c01, c11, f.x), f.y);
        }

        void main()
        {
            float v = fragTexCoord.y;
            float srcY = (v * farScale) / max(0.0001, 1.0 - v * (1.0 - farScale));
            float width = farScale / max(0.0001, farScale + (1.0 - farScale) * srcY);
            float srcX = (fragTexCoord.x - 0.5) / width + 0.5;
            if (srcX < 0.0 || srcX > 1.0 || srcY < 0.0 || srcY > 1.0)
                discard;

            vec4 best = sampleMap(vec2(srcX, srcY));
            if (best.a < 0.04)
                discard;

            finalColor = best * colDiffuse * fragColor;
        }
        """;

    /// <summary>
    /// Draws a multi-line snapshot with margins; clips to the given area.
    /// Returns the drawn cell height-to-width ratio, or 0 when nothing was drawn.
    /// </summary>
    public static float DrawScreen(
        string surface,
        Font font,
        Rectangle contentArea,
        SmoothScrollRegion scroll = default,
        SmoothScrollRegion scroll2 = default,
        IReadOnlyList<Tav.ScaledPicture>? pictures = null,
        Tav.PortraitNudge? nudge = null)
    {
        if (string.IsNullOrEmpty(surface))
            return 0f;

        UpdatePictureOrbit(pictures);

        string[] lines = surface.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int used = lines.Length;
        while (used > 1 && lines[used - 1].Length == 0)
            used--;
        if (used < lines.Length)
            lines = lines[..used];

        float spacing = 1f;
        float fontSize = ComputeFontSize(font, contentArea, spacing);
        MeasureGrid(font, contentArea, out float cellWidth, out float lineHeight);
        float ratio = cellWidth > 0f ? lineHeight / cellWidth : 0f;

        int maxLines = Math.Max(1, (int)Math.Floor(contentArea.Height / lineHeight));
        int startLine = 0;
        float bottom = contentArea.Y + contentArea.Height;
        float RowY(int li) => contentArea.Y + (li - startLine) * lineHeight;

        bool anyScroll = scroll.IsActive || scroll2.IsActive;
        int mapFirst = Tav.AdventureLayout.AdventureBodyStartRow + Tav.AdventureLayout.MainViewRightColumnLeadRows;
        int mapLast = mapFirst + Tav.AdventureLayout.MainViewRoomViewportRows - 1;
        bool tiltMap = false;
        for (int li = 0; li < lines.Length; li++)
        {
            if (!lines[li].Contains(Tav.AdventureLayout.GridSnapMark, StringComparison.Ordinal))
                continue;

            tiltMap = MapTiltReady();
            break;
        }
        var slack = new float[lines.Length];
        var halfRow = new bool[lines.Length];
        float runningSlack = 0f;
        for (int li = 0; li < lines.Length; li++)
        {
            string line = lines[li];
            bool lift = line.Contains(Tav.AdventureLayout.LiftRowMark, StringComparison.Ordinal);

            // Half a line, not a full one: the room's halls already take a line.
            // The mini-map mark stays on the text grid because the right column is drawn unshifted.
            // Clearing the room's slack here opened a gap in the wall and shortened the south hall.
            slack[li] = lift ? 0.5f : runningSlack;
            halfRow[li] = line.Contains(Tav.AdventureLayout.HalfRowMark, StringComparison.Ordinal);
            if (halfRow[li] && !lift)
                runningSlack += 0.5f;
        }

        bool Hits(SmoothScrollRegion region, int li)
        {
            if (!region.IsActive || li < region.FirstRow)
                return false;

            // The extra row is the mini-map frame sliding under its border. Restored text on that
            // row stays put; its incoming room text is drawn separately.
            // The room map's next row is the common menu, so that row stays on the text grid.
            int last = region.FirstRow + region.RowCount - 1;
            bool roomMap = region.FirstColumn == 0
                && region.ColumnCount == Tav.AdventureLayout.MainRoomOuterWidth;
            if (!roomMap && region.OffsetRows > 0f && string.IsNullOrEmpty(region.RestoreOverflowLine))
                last++;
            return li <= last;
        }

        bool RegionPacked(SmoothScrollRegion region)
        {
            int end = region.FirstRow + region.RowCount;
            for (int r = region.FirstRow; r <= end; r++)
            {
                if (r >= 0 && r < lines.Length && (halfRow[r] || slack[r] != 0f))
                    return true;
            }

            return false;
        }

        float TopOf(int li) =>
            li >= 0 && li < lines.Length ? RowY(li) - slack[li] * lineHeight : RowY(Math.Max(0, li));

        float SlotOf(int li) =>
            li >= 0 && li < lines.Length && halfRow[li] ? lineHeight * 0.5f : lineHeight;

        float ShiftY(SmoothScrollRegion region)
        {
            // The row leaving through the top. A hall is half a line; shifting a full line
            // makes the neighbor wall jump when that hall crosses the viewport.
            return region.OffsetRows * SlotOf(region.FirstRow);
        }

        for (int li = startLine; li < lines.Length; li++)
        {
            float y = RowY(li);
            if (y + lineHeight > bottom)
                break;

            SmoothScrollRegion region = default;
            bool hit = Hits(scroll, li);
            if (hit)
                region = scroll;
            if (!hit && Hits(scroll2, li))
            {
                region = scroll2;
                hit = true;
            }

            bool packedLine = halfRow[li] || slack[li] != 0f;
            // Full-map halls fill the gap row and meet the walls. They do not pull the rows below them up.
            bool fillHall = lines[li].Contains(Tav.AdventureLayout.MapHallMark, StringComparison.Ordinal);
            float bar = halfRow[li] ? lineHeight * 0.5f : 0f;
            if (fillHall)
                bar = lineHeight;
            if (!hit)
            {
                if (fillHall)
                {
                    DrawLine(font, lines[li], new Vector2(contentArea.X, y), fontSize, spacing, contentArea, bar);
                    continue;
                }

                if (!packedLine)
                {
                    if (tiltMap && li >= mapFirst && li <= mapLast)
                    {
                        string[] mapParts = SplitColumns(lines[li], 0, Tav.AdventureLayout.MainRoomOuterWidth);
                        DrawLine(
                            font,
                            mapParts[2],
                            new Vector2(contentArea.X + Tav.AdventureLayout.MainRoomOuterWidth * cellWidth, y),
                            fontSize,
                            spacing,
                            contentArea);
                        continue;
                    }

                    DrawLine(font, lines[li], new Vector2(contentArea.X, y), fontSize, spacing, contentArea);
                    continue;
                }

                int panelX = 0;
                int panelW = Tav.AdventureLayout.MainRoomOuterWidth;
                string[] parts = SplitColumns(lines[li], panelX, panelX + panelW);
                DrawLine(font, parts[0], new Vector2(contentArea.X, y), fontSize, spacing, contentArea);
                float rightY = TopOf(li);
                // Tilted rooms redraw the viewport. Rows under it, including the common menu, stay on the text grid.
                bool tiltViewportRow = tiltMap && li >= mapFirst && li <= mapLast;
                if (!tiltViewportRow)
                {
                    float leftY = tiltMap ? y : rightY;
                    float leftBar = tiltMap ? 0f : bar;
                    DrawLine(font, parts[1], new Vector2(contentArea.X + panelX * cellWidth, leftY), fontSize, spacing, contentArea, leftBar);
                }
                DrawLine(font, parts[2], new Vector2(contentArea.X + (panelX + panelW) * cellWidth, y), fontSize, spacing, contentArea);
                continue;
            }

            bool pinFrame = region.RestoreOverflowRule && region.OffsetColumns <= 0.001f;
            int colStart = region.FirstColumn;
            int colEnd = colStart + region.ColumnCount + (pinFrame ? 0 : 1);
            bool packedRegion = RegionPacked(region);
            float shiftY = ShiftY(region);
            float shiftX = region.OffsetColumns * cellWidth;
            float regionLeft = contentArea.X + colStart * cellWidth;
            float regionRight = regionLeft + region.ColumnCount * cellWidth;
            float drawY = packedRegion ? TopOf(li) : y;
            string[] pieces = SplitColumns(lines[li], colStart, colEnd);
            DrawLine(font, pieces[0], new Vector2(contentArea.X, y), fontSize, spacing, contentArea);
            // The menu and mini-map stay on the text grid. Packed TopOf is only for the sliding room.
            DrawLine(font, pieces[2], new Vector2(contentArea.X + colEnd * cellWidth, y), fontSize, spacing, contentArea);
            // The room card and a fading mini-map are one image each, clipped to their panel.
            if (region.Fade > 0.001f && region.FadeLines is { Length: > 0 })
                continue;
            if (scroll2.IsActive && region.FirstRow == scroll2.FirstRow && region.FirstColumn == scroll2.FirstColumn)
                continue;

            // Clip the sliding panel to its own rectangle. A later background wipe on the cell
            // boundary was erasing the neighbor wall, which sits on that edge.
            bool clipScroll = shiftX > 0f || shiftY > 0f;
            if (clipScroll)
            {
                int sx = shiftX > 0f ? (int)MathF.Floor(regionLeft) : (int)MathF.Floor(contentArea.X);
                int sr = shiftX > 0f ? (int)MathF.Ceiling(regionRight) : (int)MathF.Ceiling(contentArea.X + contentArea.Width);
                int sy = shiftY > 0f ? (int)MathF.Floor(RowY(region.FirstRow)) : (int)MathF.Floor(contentArea.Y);
                int sb = (int)MathF.Ceiling(contentArea.Y + contentArea.Height);
                Raylib.BeginScissorMode(sx, sy, Math.Max(1, sr - sx), Math.Max(1, sb - sy));
            }

            DrawLine(
                font,
                pieces[1],
                new Vector2(regionLeft - shiftX, drawY - shiftY),
                fontSize,
                spacing,
                contentArea,
                bar);
            if (clipScroll)
                Raylib.EndScissorMode();
        }

        if (anyScroll)
        {
            if (scroll.Fade > 0.001f && scroll.FadeLines is { Length: > 0 })
                DrawRoomFade(scroll);
            else
                MaskScroll(scroll);
            if (scroll2.Fade > 0.001f && scroll2.FadeLines is { Length: > 0 })
                DrawRoomFade(scroll2);
            else if (scroll2.IsActive)
                DrawRoomMap(scroll2);
            else
                MaskScroll(scroll2);
        }

        if (tiltMap && !scroll2.IsActive)
            DrawRoomMap(SettledRoomMap());

        DrawScaledPictures();
        DrawPortraitNudge();
        return ratio;

        SmoothScrollRegion SettledRoomMap()
        {
            return new SmoothScrollRegion
            {
                FirstRow = Tav.AdventureLayout.AdventureBodyStartRow + Tav.AdventureLayout.MainViewRightColumnLeadRows,
                RowCount = Tav.AdventureLayout.MainViewRoomViewportRows,
                FirstColumn = 0,
                ColumnCount = Tav.AdventureLayout.MainRoomOuterWidth,
            };
        }

        void MaskScroll(SmoothScrollRegion region)
        {
            if (!region.IsActive)
                return;

            int regionFirst = region.FirstRow;
            int regionLast = region.FirstRow + region.RowCount;
            int colStart = region.FirstColumn;
            bool pinFrame = region.RestoreOverflowRule && region.OffsetColumns <= 0.001f;
            int colEnd = colStart + region.ColumnCount + (pinFrame ? 0 : 1);
            float shiftY = region.OffsetRows * lineHeight;
            float regionLeft = contentArea.X + colStart * cellWidth;
            float regionWidth = region.ColumnCount * cellWidth;

            int above = regionFirst - 1;
            if (shiftY > 0f && above >= startLine && above < lines.Length)
            {
                float y = RowY(above);
                if (pinFrame)
                {
                    float left = contentArea.X + (colStart - 1) * cellWidth;
                    float width = (region.ColumnCount + 2) * cellWidth;
                    Raylib.DrawRectangleRec(new Rectangle(left, y, width, lineHeight), Background);
                    string frame = SplitColumns(lines[above], Math.Max(0, colStart - 1), colStart + region.ColumnCount + 1)[1];
                    DrawLine(font, frame, new Vector2(left, y), fontSize, spacing, contentArea);
                }
                else
                {
                    // Stop at the viewport's first pixel. The neighbor's wall stroke sits on that line.
                    float clearH = MathF.Floor(RowY(regionFirst)) - y;
                    if (clearH > 0f)
                        Raylib.DrawRectangleRec(new Rectangle(regionLeft - cellWidth, y, regionWidth + 2 * cellWidth, clearH), Background);
                    string aboveInside = SplitColumns(lines[above], Math.Max(0, colStart - 1), colEnd)[1];
                    int titleClipY = (int)MathF.Floor(y);
                    int titleClipH = Math.Max(1, (int)MathF.Floor(RowY(regionFirst)) - titleClipY);
                    Raylib.BeginScissorMode(
                        (int)MathF.Floor(contentArea.X),
                        titleClipY,
                        Math.Max(1, (int)MathF.Ceiling(contentArea.Width)),
                        titleClipH);
                    DrawLine(
                        font,
                        aboveInside,
                        new Vector2(contentArea.X + Math.Max(0, colStart - 1) * cellWidth, y),
                        fontSize,
                        spacing,
                        contentArea);
                    Raylib.EndScissorMode();
                }
            }

            bool roomMap = region.FirstColumn == 0
                && region.ColumnCount == Tav.AdventureLayout.MainRoomOuterWidth;
            if (!roomMap && region.OffsetRows > 0f && regionLast >= startLine && regionLast < lines.Length)
            {
                float y = RowY(regionLast);
                if (y + lineHeight <= bottom && pinFrame)
                    DrawPinnedFrameBottom(font, contentArea, colStart, region.ColumnCount, y, fontSize, spacing, cellWidth, lineHeight);
                else if (y + lineHeight <= bottom && string.IsNullOrEmpty(region.RestoreOverflowLine))
                {
                    bool packed = RegionPacked(region);
                    float clearY = packed ? TopOf(regionLast) : y;
                    float clearH = packed ? SlotOf(regionLast) : lineHeight;
                    Raylib.DrawRectangleRec(new Rectangle(regionLeft, clearY, regionWidth + cellWidth, clearH), Background);
                }
                else if (y + lineHeight <= bottom && !string.IsNullOrEmpty(region.OverflowLine))
                {
                    bool packed = RegionPacked(region);
                    float clearY = packed ? TopOf(regionLast) : y;
                    float shift = ShiftY(region);
                    if (shift > 0.5f)
                    {
                        bool half = region.OverflowLine.Contains(Tav.AdventureLayout.HalfRowMark, StringComparison.Ordinal);
                        int clipX = (int)MathF.Floor(regionLeft);
                        int clipY = (int)MathF.Floor(clearY - shift);
                        int clipW = Math.Max(1, (int)MathF.Ceiling(regionWidth));
                        int clipH = Math.Max(1, (int)MathF.Ceiling(clearY) - clipY);
                        Raylib.BeginScissorMode(clipX, clipY, clipW, clipH);
                        DrawLine(
                            font,
                            region.OverflowLine,
                            new Vector2(regionLeft, clearY - shift),
                            fontSize,
                            spacing,
                            contentArea,
                            half ? lineHeight * 0.5f : 0f);
                        Raylib.EndScissorMode();
                    }
                }
            }

        }

        // Half-size glyphs. The debug list scales the fight portrait instead of keeping it on the cell grid.
        // A facade picture stays upright. A floor picture lies on the tilted ground.
        void DrawScaledPictures()
        {
            if (pictures is null || pictures.Count == 0)
                return;

            ViewCamera.Current?.Begin();
            foreach (Tav.ScaledPicture picture in pictures)
            {
                if (!picture.UprightInRoom)
                    continue;
                if (picture.Lines.Length == 0 || picture.CellWidth < 1 || picture.CellHeight < 1)
                    continue;

                PushPictureOrbit(picture);
                DrawUprightRoomPicture(picture);
                PopPictureOrbit();
            }

            ViewCamera.Current?.End();
            foreach (Tav.ScaledPicture picture in pictures)
            {
                string[] src = picture.Lines;
                if (src.Length == 0 || picture.CellWidth < 1 || picture.CellHeight < 1)
                    continue;
                if (picture.UprightInRoom)
                    continue;

                int srcCols = Tav.AdventureLayout.PortraitCardOuterWidth;
                float fullW = srcCols * cellWidth;
                if (fullW <= 0f)
                    continue;

                float originX = contentArea.X + picture.Column * cellWidth;
                float originY = TopOf(picture.Row);
                float scale = picture.CellWidth * cellWidth / fullW;
                float step = lineHeight * scale;
                var cardClip = new Rectangle(
                    originX - 1f,
                    originY - 1f,
                    picture.CellWidth * cellWidth + 2f,
                    picture.CellHeight * lineHeight + 2f);
                for (int i = 0; i < src.Length; i++)
                    DrawLine(font, src[i], new Vector2(originX, originY + i * step), fontSize * scale, spacing * scale, cardClip);
            }
        }

        void DrawUprightRoomPicture(Tav.ScaledPicture picture)
        {
            int srcCols = Math.Max(1, picture.SourceColumns);
            int srcRows = picture.Lines.Length;
            if (cellWidth <= 0f || lineHeight <= 0f)
                return;

            if (picture.FloorInRoom && tiltMap && FloorTiltReady())
            {
                DrawFloorRoomPicture(picture);
                return;
            }

            int first = picture.Row;
            int last = first + picture.CellHeight - 1;
            // Pictured rooms have no half-row halls. Placement stays on the settled grid
            // even while a walk is sliding a neighbor that does use those halls.
            float viewTop = RowY(first);
            float viewBottom = last + 1 < lines.Length ? RowY(last + 1) : RowY(last) + lineHeight;
            float viewLeft = contentArea.X + picture.Column * cellWidth;
            float viewW = picture.CellWidth * cellWidth;
            float viewH = viewBottom - viewTop;
            if (viewW < 1f || viewH < 1f)
                return;

            float srcU = 0.5f;
            float srcV = 0.5f;
            float screenU = srcU;
            float screenV = srcV;
            float persp = 1f;
            if (tiltMap)
                MapTiltPoint(srcU, srcV, out screenU, out screenV, out persp);

            // Fit inside the room walls at this depth, with a margin so the moat stays off the jambs.
            float fitCols = Math.Max(1f, (picture.CellWidth - 6) * persp);
            float fitRows = Math.Max(1f, Tav.AdventureLayout.MainViewRoomPanelRows - 4);
            float centerCol = picture.CenterColumn >= 0 ? (float)picture.CenterColumn : srcCols * 0.5f;
            float halfCols = Math.Max(centerCol, srcCols - centerCol);
            float scale = Math.Min(1f, Math.Min(fitCols / Math.Max(1f, halfCols * 2f), fitRows / srcRows));
            if (scale <= 0f)
                return;

            int titleCount = 0;
            if (!string.IsNullOrEmpty(picture.Title))
                titleCount = Math.Clamp(picture.Title.Split('\n').Length, 1, 2);

            float titleGap = lineHeight * 0.25f;
            float titleH = titleCount * lineHeight;
            int panelRows = Math.Max(2, picture.CellHeight - (Tav.AdventureLayout.MainViewNeighborPeekRows + Tav.AdventureLayout.RoomHallRows) * 2);
            int cardTop = Tav.AdventureLayout.MainViewNeighborPeekRows + Tav.AdventureLayout.RoomHallRows;
            int cardBottom = cardTop + panelRows - 1;
            float topLimit = RowY(Math.Min(lines.Length - 1, first + cardTop)) + lineHeight;
            // The title stays on this row even when the picture is short or tall.
            // The tilted south arrow sits higher than its flat row, so the title stays above that arrow.
            float southSrcV = (cardBottom + 0.5f) / Math.Max(1, picture.CellHeight);
            float southScreenV = southSrcV;
            if (tiltMap)
                MapTiltPoint(0.5f, southSrcV, out _, out southScreenV, out _);
            float southArrowTop = viewTop + southScreenV * viewH - ExitArrowHeight(lineHeight) * 0.5f;
            float titleTopSettled = southArrowTop - lineHeight * 0.2f - titleH;
            int groundRow = picture.GroundRow >= 0 && picture.GroundRow < srcRows
                ? picture.GroundRow
                : srcRows - 1;
            int rowsBelowGround = srcRows - groundRow - 1;
            // Two rows of room art can hang below the ground, as the keep moat and inn bench do.
            float groundLine = titleTopSettled - titleGap - lineHeight * 2f;
            float aboveH = (groundRow + 1) * lineHeight * scale;
            float belowH = rowsBelowGround * lineHeight * scale;
            float availAbove = groundLine - topLimit;
            float availBelow = titleTopSettled - titleGap - groundLine;
            if (availAbove > 1f && aboveH > availAbove)
                scale *= availAbove / aboveH;
            belowH = rowsBelowGround * lineHeight * scale;
            if (availBelow > 1f && belowH > availBelow)
                scale *= availBelow / belowH;

            float stepSettled = lineHeight * scale;
            float settledX = viewLeft + screenU * viewW - centerCol * cellWidth * scale;
            float settledY = groundLine - (groundRow + 1) * stepSettled;
            if (settledY < topLimit)
                settledY = topLimit;

            // Travel offsets stay outside the settled clamp so a leaving picture can slide off the map.
            float originX = settledX + (float)picture.OffsetColumns * cellWidth;
            float originY = settledY + (float)picture.OffsetRows * lineHeight;
            float titleTop = titleTopSettled + (float)picture.OffsetRows * lineHeight;
            float titleCenterX = viewLeft + screenU * viewW + (float)picture.OffsetColumns * cellWidth;

            float step = lineHeight * scale;
            var clip = new Rectangle(viewLeft, viewTop, viewW, viewH);
            byte previousAlpha = _glyphAlpha;
            _glyphAlpha = (byte)Math.Clamp((int)MathF.Round((float)picture.Opacity * 255f), 0, 255);
            if (_glyphAlpha == 0)
            {
                _glyphAlpha = previousAlpha;
                return;
            }

            BeginPictureScissor(clip);
            string[][] layers = picture.Layers.Length > 1 ? picture.Layers : [picture.Lines];
            float pictureCenterX = viewLeft + screenU * viewW + (float)picture.OffsetColumns * cellWidth;
            bool orbit = picture.UprightInRoom && PictureOrbitActive();
            float pivotY = originY + (groundRow + 1) * stepSettled * 0.5f;
            int[] layerOrder = new int[layers.Length];
            for (int i = 0; i < layerOrder.Length; i++)
                layerOrder[i] = i;
            // Match the extruded character depth so neighboring planes meet.
            float layerDepth = MeasureGlyphWidth(font, "M", fontSize * scale, spacing);
            if (orbit)
            {
                Array.Sort(layerOrder, (a, b) =>
                {
                    float za = ProjectOrbitPoint3(
                        pictureCenterX,
                        pivotY,
                        (layers.Length - 1 - a) * layerDepth,
                        pictureCenterX,
                        pivotY).Z;
                    float zb = ProjectOrbitPoint3(
                        pictureCenterX,
                        pivotY,
                        (layers.Length - 1 - b) * layerDepth,
                        pictureCenterX,
                        pivotY).Z;
                    return zb.CompareTo(za);
                });
            }

            foreach (int layer in layerOrder)
            {
                string[] plane = layers[layer];
                if (plane.Length == 0)
                    continue;

                bool near = layer == layers.Length - 1;
                int behind = layers.Length - 1 - layer;
                // Each plane's back meets the next plane, so the stack has no gap.
                float z = behind * layerDepth;
                float layerScale = scale;
                float layerStep = step;
                float layerX = originX;
                float layerY = originY;

                byte layerAlpha = _glyphAlpha;
                if (!near)
                    _glyphAlpha = (byte)Math.Clamp((int)MathF.Round(layerAlpha * 0.96f), 0, 255);

                if (orbit)
                {
                    DrawOrbitingLayer(
                        font,
                        plane,
                        layerX,
                        layerY,
                        layerScale,
                        layerStep,
                        fontSize,
                        spacing,
                        cellWidth,
                        viewLeft,
                        viewTop,
                        viewW,
                        viewH,
                        pictureCenterX,
                        pivotY,
                        z);
                }
                else
                {
                    DrawRoomPicturePlane(
                        font,
                        plane,
                        layerX,
                        layerY,
                        fontSize * layerScale,
                        spacing * layerScale,
                        layerStep,
                        clip);
                    DrawPictureCubes3D(
                        font,
                        plane,
                        layerX,
                        layerY,
                        fontSize * layerScale,
                        spacing * layerScale,
                        layerStep,
                        clip,
                        new PictureCubeView
                        {
                            PivotX = pictureCenterX,
                            PivotY = pivotY,
                            LayerZ = z,
                        });
                }

                _glyphAlpha = layerAlpha;
            }

            DrawRoomPictureTitle(picture, font, fontSize, spacing, titleCenterX, titleTop, clip);
            Raylib.EndScissorMode();
            _glyphAlpha = previousAlpha;
        }

        void DrawFloorRoomPicture(Tav.ScaledPicture picture)
        {
            int srcCols = Math.Max(1, picture.SourceColumns);
            int srcRows = picture.Lines.Length;
            int first = picture.Row;
            int last = first + picture.CellHeight - 1;
            float viewTop = RowY(first);
            float viewBottom = last + 1 < lines.Length ? RowY(last + 1) : RowY(last) + lineHeight;
            float viewLeft = contentArea.X + picture.Column * cellWidth;
            float viewW = picture.CellWidth * cellWidth;
            float viewH = viewBottom - viewTop;
            if (viewW < 1f || viewH < 1f)
                return;

            float fitCols = Math.Max(1f, picture.CellWidth - 6);
            float fitRows = Math.Max(1f, Tav.AdventureLayout.MainViewRoomPanelRows - 4);
            float centerCol = picture.CenterColumn >= 0 ? (float)picture.CenterColumn : srcCols * 0.5f;
            float halfCols = Math.Max(centerCol, srcCols - centerCol);
            float scale = Math.Min(1f, Math.Min(fitCols / Math.Max(1f, halfCols * 2f), fitRows / srcRows));
            if (scale <= 0f)
                return;

            int titleCount = 0;
            if (!string.IsNullOrEmpty(picture.Title))
                titleCount = Math.Clamp(picture.Title.Split('\n').Length, 1, 2);

            float titleGap = lineHeight * 0.25f;
            float titleH = titleCount * lineHeight;
            int panelRows = Math.Max(2, picture.CellHeight - (Tav.AdventureLayout.MainViewNeighborPeekRows + Tav.AdventureLayout.RoomHallRows) * 2);
            int cardTop = Tav.AdventureLayout.MainViewNeighborPeekRows + Tav.AdventureLayout.RoomHallRows;
            int cardBottom = cardTop + panelRows - 1;
            float topLimit = RowY(Math.Min(lines.Length - 1, first + cardTop)) + lineHeight;
            float southSrcV = (cardBottom + 0.5f) / Math.Max(1, picture.CellHeight);
            float southScreenV = southSrcV;
            MapTiltPoint(0.5f, southSrcV, out _, out southScreenV, out _);
            float southArrowTop = viewTop + southScreenV * viewH - ExitArrowHeight(lineHeight) * 0.5f;
            float titleTopSettled = southArrowTop - lineHeight * 0.2f - titleH;
            int groundRow = picture.GroundRow >= 0 && picture.GroundRow < srcRows
                ? picture.GroundRow
                : srcRows - 1;
            int rowsBelowGround = srcRows - groundRow - 1;
            float groundScreenY = titleTopSettled - titleGap - lineHeight * 2f;
            float groundScreenV = Math.Clamp((groundScreenY - viewTop) / viewH, 0.02f, 0.98f);
            float groundFlatV = FlatSrcVFromScreenV(groundScreenV);
            float groundLine = viewTop + groundFlatV * viewH;
            float topFlatV = FlatSrcVFromScreenV(Math.Clamp((topLimit - viewTop) / viewH, 0.02f, 0.98f));
            float topFlat = viewTop + topFlatV * viewH;
            float aboveH = (groundRow + 1) * lineHeight * scale;
            float belowH = rowsBelowGround * lineHeight * scale;
            float availAbove = groundLine - topFlat;
            float titleFlatV = FlatSrcVFromScreenV(Math.Clamp((titleTopSettled - titleGap - viewTop) / viewH, 0.02f, 0.98f));
            float titleFlat = viewTop + titleFlatV * viewH;
            float availBelow = titleFlat - groundLine;
            if (availAbove > 1f && aboveH > availAbove)
                scale *= availAbove / aboveH;
            belowH = rowsBelowGround * lineHeight * scale;
            if (availBelow > 1f && belowH > availBelow)
                scale *= availBelow / belowH;

            float stepSettled = lineHeight * scale;
            float settledX = viewLeft + 0.5f * viewW - centerCol * cellWidth * scale;
            float settledY = groundLine - (groundRow + 1) * stepSettled;
            if (settledY < topFlat)
                settledY = topFlat;

            float originX = settledX + (float)picture.OffsetColumns * cellWidth;
            float originY = settledY + (float)picture.OffsetRows * lineHeight;
            float titleTop = titleTopSettled + (float)picture.OffsetRows * lineHeight;
            float titleCenterX = viewLeft + 0.5f * viewW + (float)picture.OffsetColumns * cellWidth;
            var clip = new Rectangle(viewLeft, viewTop, viewW, viewH);
            byte alpha = (byte)Math.Clamp((int)MathF.Round((float)picture.Opacity * 255f), 0, 255);
            if (alpha == 0)
                return;

            if (PictureOrbitActive())
            {
                DrawOrbitingFloorPicture(
                    picture,
                    font,
                    fontSize,
                    spacing,
                    cellWidth,
                    lineHeight,
                    scale,
                    originX,
                    originY,
                    centerCol,
                    srcRows,
                    viewLeft,
                    viewTop,
                    viewW,
                    viewH,
                    titleCenterX,
                    titleTop,
                    clip,
                    alpha);
                return;
            }

            int sx = (int)MathF.Floor(viewLeft);
            int sy = (int)MathF.Floor(viewTop);
            int sw = Math.Max(1, (int)MathF.Ceiling(viewLeft + viewW) - sx);
            int sh = Math.Max(1, (int)MathF.Floor(viewBottom) - sy);
            int raster = MapTiltRaster;
            int tw = sw * raster;
            int th = sh * raster;
            FramebufferState caller = FramebufferState.Save();
            Rlgl.DrawRenderBatchActive();
            RenderTexture2D target = FloorPictureTarget(tw, th);
            caller.Restore();
            if (!Raylib.IsRenderTextureReady(target))
                return;

            FramebufferState previous = FramebufferState.Save();
            Raylib.BeginTextureMode(target);
            Raylib.ClearBackground(new Color((byte)0, (byte)0, (byte)0, (byte)0));
            var texClip = new Rectangle(0, 0, tw, th);
            float step = lineHeight * scale * raster;
            DrawRoomPicturePlane(
                font,
                picture.Lines,
                (originX - sx) * raster,
                (originY - sy) * raster,
                fontSize * scale * raster,
                spacing * scale * raster,
                step,
                texClip);

            Raylib.EndTextureMode();
            previous.Restore();

            var dest = new Rectangle(sx, sy, sw, sh);
            // Nested framebuffers keep the caller scissor, so tilt the picture before clipping the title.
            BlitFloorPicture(
                target,
                tw,
                th,
                dest,
                new Color((byte)255, (byte)255, (byte)255, alpha));
            BeginPictureScissor(clip);
            DrawPictureCubes3D(
                font,
                picture.Lines,
                originX,
                originY,
                fontSize * scale,
                spacing * scale,
                lineHeight * scale,
                clip,
                new PictureCubeView
                {
                    Floor = true,
                    ViewLeft = viewLeft,
                    ViewTop = viewTop,
                    ViewW = viewW,
                    ViewH = viewH,
                });
            DrawRoomPictureTitle(picture, font, fontSize, spacing, titleCenterX, titleTop, clip);
            Raylib.EndScissorMode();
        }

        // The monster card shifts sideways for its attack. The rest of the screen stays put.
        void DrawPortraitNudge()
        {
            if (nudge is null || nudge.RowCount <= 0 || nudge.ColumnCount <= 0)
                return;
            if (Math.Abs(nudge.OffsetColumns) < 0.001)
                return;

            int first = nudge.Row;
            if (first < 0 || first >= lines.Length)
                return;

            int limit = Math.Min(lines.Length - 1, first + nudge.RowCount - 1);
            float dx = (float)nudge.OffsetColumns * cellWidth;
            float left = contentArea.X + nudge.Column * cellWidth;
            float top = TopOf(first);
            float width = nudge.ColumnCount * cellWidth;
            float bottom = TopOf(limit) + SlotOf(limit);
            float lift = lineHeight * 0.5f;
            float padX = MathF.Abs(dx) + 2f;
            int sx = (int)MathF.Floor(left - padX);
            int sy = (int)MathF.Floor(top - lift);
            int sw = Math.Max(1, (int)MathF.Ceiling(left + width + padX) - sx);
            int sh = Math.Max(1, (int)MathF.Ceiling(bottom + 2f) - sy);
            Raylib.DrawRectangle(sx, sy, sw, sh, Background);
            Raylib.BeginScissorMode(sx, sy, sw, sh);
            int colEnd = nudge.Column + nudge.ColumnCount;
            for (int r = first; r <= limit; r++)
            {
                string piece = SplitColumns(lines[r], nudge.Column, colEnd)[1];
                DrawLine(font, piece, new Vector2(left + dx, TopOf(r)), fontSize, spacing, contentArea);
            }

            Raylib.EndScissorMode();
        }

        // The sliding room card, including the row or column just entering the panel.
        // Rasterize it in its own coordinates, then show only the panel rectangle.
        void DrawRoomMap(SmoothScrollRegion region)
        {
            int colStart = region.FirstColumn;
            int extra = region.OffsetColumns > 0.001f ? 1 : 0;
            int colEnd = colStart + region.ColumnCount + extra;
            int first = region.FirstRow;
            int count = region.RowCount;
            if (first < 0 || count <= 0 || first >= lines.Length)
                return;

            int limit = Math.Min(lines.Length - 1, first + count - 1);
            float viewTop = TopOf(first);
            float viewLeft = contentArea.X + colStart * cellWidth;
            float viewW = region.ColumnCount * cellWidth;
            bool hasOverflow = region.OffsetRows > 0.001f && !string.IsNullOrEmpty(region.OverflowLine);
            float overflowSlot = 0f;
            if (hasOverflow)
            {
                overflowSlot = region.OverflowLine.Contains(Tav.AdventureLayout.HalfRowMark, StringComparison.Ordinal)
                    ? lineHeight * 0.5f
                    : lineHeight;
            }

            float mapBottom = TopOf(limit) + SlotOf(limit) + overflowSlot;
            int overflowRow = first + count;
            float viewBottom = overflowRow >= 0 && overflowRow < lines.Length ? TopOf(overflowRow) : mapBottom;
            if (viewBottom <= viewTop)
                viewBottom = mapBottom;

            int sx = (int)MathF.Floor(viewLeft);
            int sy = (int)MathF.Floor(viewTop);
            int sw = (int)MathF.Ceiling(viewLeft + viewW) - sx;
            int sh = (int)MathF.Floor(viewBottom) - sy;
            if (sw < 1 || sh < 1)
                return;

            // Draw in the same pixel grid as the settled card. An odd offset makes Round()
            // pick the other pixel, so a wall sits one pixel higher while the picture is moving.
            int gridX = sx & ~1;
            int gridY = sy & ~1;
            const int pad = 8;
            int maxShiftX = (int)MathF.Ceiling(cellWidth) + 2;
            int maxShiftY = (int)MathF.Ceiling(lineHeight) + 2;
            int contentRight = pad + (int)MathF.Ceiling(viewLeft + (colEnd - colStart) * cellWidth - gridX) + 4;
            int contentBottom = pad + (int)MathF.Ceiling(mapBottom - gridY) + 4;
            int raster = tiltMap ? MapTiltRaster : 1;
            int tw = raster * Math.Max(contentRight, pad + (sx - gridX) + maxShiftX + sw);
            int th = raster * Math.Max(contentBottom, pad + (sy - gridY) + maxShiftY + sh);
            FramebufferState caller = FramebufferState.Save();
            Rlgl.DrawRenderBatchActive();
            RenderTexture2D target = RoomMapTarget(tw, th);
            caller.Restore();
            if (!Raylib.IsRenderTextureReady(target))
                return;

            int Snap(float v) => (int)MathF.Floor(v + 0.5f);
            float originX = raster * (pad + (viewLeft - gridX));
            float RowYInTexture(float screenY) => raster * (pad + (screenY - gridY));
            float drawSize = fontSize * raster;
            float drawSpacing = spacing * raster;
            FramebufferState previous = FramebufferState.Save();
            Raylib.BeginTextureMode(target);
            Raylib.ClearBackground(Background);
            var texClip = new Rectangle(0, 0, tw, th);
            var labels = new List<MapLabel>();
            for (int li = first; li <= limit; li++)
            {
                string panel = SplitColumns(lines[li], colStart, colEnd)[1];
                float rowY = RowYInTexture(TopOf(li));
                if (tiltMap)
                {
                    panel = LiftMapLabels(panel, font, drawSize, drawSpacing, originX, rowY, labels);
                    panel = LiftMapArrows(panel, font, drawSize, drawSpacing, originX, rowY, labels);
                }
                float bar = halfRow[li] ? lineHeight * 0.5f * raster : 0f;
                DrawLine(font, panel, new Vector2(originX, rowY), drawSize, drawSpacing, texClip, bar);
            }

            if (hasOverflow)
            {
                float bar = overflowSlot < lineHeight ? lineHeight * 0.5f * raster : lineHeight * raster;
                float rowY = RowYInTexture(TopOf(limit) + SlotOf(limit));
                string overflow = region.OverflowLine;
                if (tiltMap)
                {
                    overflow = LiftMapLabels(overflow, font, drawSize, drawSpacing, originX, rowY, labels);
                    overflow = LiftMapArrows(overflow, font, drawSize, drawSpacing, originX, rowY, labels);
                }
                DrawLine(
                    font,
                    overflow,
                    new Vector2(originX, rowY),
                    drawSize,
                    drawSpacing,
                    texClip,
                    bar);
            }

            Raylib.EndTextureMode();
            previous.Restore();

            int srcX = raster * (pad + (sx - gridX) + Math.Clamp(Snap(region.OffsetColumns * cellWidth), 0, maxShiftX));
            int srcY = raster * (pad + (sy - gridY) + Math.Clamp(Snap(ShiftY(region)), 0, maxShiftY));
            var dest = new Rectangle(sx, sy, sw, sh);
            BlitRoomMap(
                target,
                srcX,
                srcY,
                sw * raster,
                sh * raster,
                dest,
                new Color((byte)255, (byte)255, (byte)255, (byte)255),
                tiltMap);
            if (tiltMap)
                DrawUprightMapLabels(labels, font, fontSize, spacing, srcX, srcY, sw * raster, sh * raster, dest, sh, 255);
        }

        // The floor you are leaving fades. Going down it grows; going up it shrinks. The next floor fades in at the same size.
        void DrawRoomFade(SmoothScrollRegion region)
        {
            int colStart = region.FirstColumn;
            int colEnd = colStart + region.ColumnCount;
            int first = region.FirstRow;
            int count = region.RowCount;
            if (first < 0 || count <= 0 || first >= lines.Length)
                return;

            int limit = Math.Min(lines.Length - 1, first + count - 1);
            float viewTop = TopOf(first);
            float viewLeft = contentArea.X + colStart * cellWidth;
            float viewW = region.ColumnCount * cellWidth;
            int overflowRow = first + count;
            float viewBottom = overflowRow >= 0 && overflowRow < lines.Length
                ? TopOf(overflowRow)
                : TopOf(limit) + SlotOf(limit);
            if (viewBottom <= viewTop)
                viewBottom = TopOf(limit) + SlotOf(limit);

            int sx = (int)MathF.Floor(viewLeft);
            int sy = (int)MathF.Floor(viewTop);
            int sw = (int)MathF.Ceiling(viewLeft + viewW) - sx;
            int sh = (int)MathF.Floor(viewBottom) - sy;
            if (sw < 1 || sh < 1)
                return;

            int gridX = sx & ~1;
            int gridY = sy & ~1;
            const int pad = 8;
            bool tilt = tiltMap && region.FirstColumn == 0;
            int raster = tilt ? MapTiltRaster : 1;
            int tw = raster * (pad + (int)MathF.Ceiling(viewLeft + viewW - gridX) + 4);
            int th = raster * (pad + (int)MathF.Ceiling(viewBottom - gridY) + 4);
            FramebufferState caller = FramebufferState.Save();
            Rlgl.DrawRenderBatchActive();
            RenderTexture2D target = RoomMapTarget(tw, th);
            caller.Restore();
            if (!Raylib.IsRenderTextureReady(target))
                return;

            float originX = raster * (pad + (viewLeft - gridX));
            float RowYInTexture(float screenY) => raster * (pad + (screenY - gridY));
            float drawSize = fontSize * raster;
            float drawSpacing = spacing * raster;
            var texClip = new Rectangle(0, 0, tw, th);
            var labels = new List<MapLabel>();
            bool hideLabels = tilt;

            void Paint(bool incoming)
            {
                labels.Clear();
                FramebufferState previous = FramebufferState.Save();
                Raylib.BeginTextureMode(target);
                Raylib.ClearBackground(Background);
                int rows = incoming ? Math.Min(count, region.FadeLines.Length) : limit - first + 1;
                for (int i = 0; i < rows; i++)
                {
                    int li = first + i;
                    if (li < 0 || li >= lines.Length)
                        break;
                    string panel = incoming
                        ? region.FadeLines[i]
                        : SplitColumns(lines[li], colStart, colEnd)[1];
                    float rowY = RowYInTexture(TopOf(li));
                    if (hideLabels)
                    {
                        panel = LiftMapLabels(panel, font, drawSize, drawSpacing, originX, rowY, labels);
                        panel = LiftMapArrows(panel, font, drawSize, drawSpacing, originX, rowY, labels);
                    }
                    float bar = halfRow[li] ? lineHeight * 0.5f * raster : 0f;
                    DrawLine(font, panel, new Vector2(originX, rowY), drawSize, drawSpacing, texClip, bar);
                }

                Raylib.EndTextureMode();
                previous.Restore();
            }

            void Blit(byte alpha, float scale)
            {
                int srcX = raster * (pad + (sx - gridX));
                int srcY = raster * (pad + (sy - gridY));
                float dw = sw * scale;
                float dh = sh * scale;
                float dx = sx - (dw - sw) * 0.5f;
                float dy = sy - (dh - sh) * 0.5f;
                var dest = new Rectangle(dx, dy, dw, dh);
                BlitRoomMap(
                    target,
                    srcX,
                    srcY,
                    sw * raster,
                    sh * raster,
                    dest,
                    new Color((byte)255, (byte)255, (byte)255, alpha),
                    tilt);
                if (tilt)
                    DrawUprightMapLabels(labels, font, fontSize, spacing, srcX, srcY, sw * raster, sh * raster, dest, sh, alpha);
            }

            float t = Math.Clamp(region.Fade, 0f, 1f);
            float leaveScale = region.FadeShrinks ? 1f - t * 0.6f : 1f + t * 0.6f;
            Paint(incoming: true);
            Blit((byte)MathF.Round(t * 255f), 1f);

            Paint(incoming: false);
            Raylib.BeginScissorMode(sx, sy, Math.Max(1, sw), Math.Max(1, sh));
            Blit((byte)MathF.Round((1f - t) * 255f), leaveScale);
            Raylib.EndScissorMode();
        }
    }

    /// <summary>OpenGL framebuffer and viewport, so a nested room-map pass can return to the caller's target.</summary>
    private struct FramebufferState
    {
        public int Id { get; init; }
        public int X { get; init; }
        public int Y { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }

        public static FramebufferState Save()
        {
            if (!Gl.Ready)
                return default;

            int[] fbo = new int[1];
            int[] viewport = new int[4];
            Gl.GetIntegerv(0x8CA6, fbo);
            Gl.GetIntegerv(0x0BA2, viewport);
            return new FramebufferState
            {
                Id = fbo[0],
                X = viewport[0],
                Y = viewport[1],
                Width = viewport[2],
                Height = viewport[3],
            };
        }

        public readonly void Restore()
        {
            if (!Gl.Ready || Width <= 0 || Height <= 0)
                return;

            Gl.BindFramebuffer(0x8D40, (uint)Id);
            Rlgl.Viewport(X, Y, Width, Height);
            ViewCamera.Current?.Reapply();
        }
    }

    private static class Gl
    {
        private static readonly bool Loaded;
        private static readonly GetIntegervFn? GetIntegervProc;
        private static readonly BindFramebufferFn? BindFramebufferProc;

        public static bool Ready => Loaded;

        static Gl()
        {
            string[] names = RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? ["/System/Library/Frameworks/OpenGL.framework/OpenGL"]
                : RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                    ? ["opengl32.dll"]
                    : ["libGL.so.1", "libGL.so"];
            foreach (string name in names)
            {
                if (!NativeLibrary.TryLoad(name, out IntPtr lib))
                    continue;
                if (!NativeLibrary.TryGetExport(lib, "glGetIntegerv", out IntPtr get)
                    || !NativeLibrary.TryGetExport(lib, "glBindFramebuffer", out IntPtr bind))
                    continue;

                GetIntegervProc = Marshal.GetDelegateForFunctionPointer<GetIntegervFn>(get);
                BindFramebufferProc = Marshal.GetDelegateForFunctionPointer<BindFramebufferFn>(bind);
                Loaded = true;
                return;
            }
        }

        public static void GetIntegerv(int name, int[] values) => GetIntegervProc!(name, values);

        public static void BindFramebuffer(int target, uint framebuffer) => BindFramebufferProc!(target, framebuffer);

        private delegate void GetIntegervFn(int name, int[] values);

        private delegate void BindFramebufferFn(int target, uint framebuffer);
    }

    /// <summary>Take lettered room names out of a map row and remember where they sat.</summary>
    private static string LiftMapLabels(
        string panel,
        Font font,
        float fontSize,
        float spacing,
        float originX,
        float rowY,
        List<MapLabel> labels)
    {
        if (string.IsNullOrEmpty(panel) || !panel.Contains("\x1b[210;", StringComparison.Ordinal))
            return panel;

        var blanked = new System.Text.StringBuilder(panel.Length);
        Color fg = DefaultFg;
        bool dim = false;
        int fadeMilli = 1000;
        float cellW = MeasureGlyphWidth(font, "M", fontSize, spacing);
        float lineH = MeasureCellHeight(font, fontSize, spacing);
        float x = originX;
        int i = 0;
        while (i < panel.Length)
        {
            int at = i;
            if (TryConsumeCsi(panel, ref i, out char final, out ReadOnlySpan<char> paramSpan))
            {
                blanked.Append(panel, at, i - at);
                if (final == 'm' && TryBeginLabelCenter(paramSpan, font, panel, i, fontSize, spacing, out float dx, out float dy, out int nameLen))
                {
                    int textAt = i;
                    int taken = 0;
                    var text = new System.Text.StringBuilder();
                    while (i < panel.Length && taken < nameLen)
                    {
                        int before = i;
                        if (TryConsumeCsi(panel, ref i, out char innerFinal, out ReadOnlySpan<char> innerParam))
                        {
                            // A repeated color mark can reopen CSI 210 after the name has already ended.
                            // Stop at CSI 211 so the door jambs after the name stay on the wall.
                            if (innerFinal == 'm' && innerParam.SequenceEqual("211".AsSpan()))
                            {
                                i = before;
                                break;
                            }

                            if (innerFinal == 'm')
                                ApplySgr(innerParam, ref fg, ref dim, ref fadeMilli);
                            continue;
                        }

                        int adv = char.IsSurrogatePair(panel, i) ? 2 : 1;
                        text.Append(panel, i, adv);
                        blanked.Append(' ', adv);
                        i += adv;
                        taken++;
                    }

                    string label = text.ToString();
                    if (label.Any(char.IsLetter))
                    {
                        labels.Add(new MapLabel
                        {
                            Text = label,
                            X = x + dx,
                            Y = rowY + dy,
                            Width = Math.Max(cellW, Math.Max(taken, 1) * cellW),
                            Height = lineH,
                            Color = FadeTowardBackground(dim ? DimColor(fg) : fg, fadeMilli),
                        });
                    }
                    else
                    {
                        // A lock or other mark stays in the tilted drawing.
                        blanked.Length -= taken;
                        blanked.Append(panel, textAt, i - textAt);
                    }

                    x += taken * cellW;
                    continue;
                }

                if (final == 'm')
                    ApplySgr(paramSpan, ref fg, ref dim, ref fadeMilli);
                continue;
            }

            int step = char.IsSurrogatePair(panel, i) ? 2 : 1;
            blanked.Append(panel, i, step);
            x += cellW;
            i += step;
        }

        return blanked.ToString();
    }

    /// <summary>Take exit arrows out of a map row so they can be drawn upright on the tilted map.</summary>
    private static string LiftMapArrows(
        string panel,
        Font font,
        float fontSize,
        float spacing,
        float originX,
        float rowY,
        List<MapLabel> labels)
    {
        if (string.IsNullOrEmpty(panel))
            return panel;

        bool any = false;
        foreach (char ch in panel)
        {
            if (ch is '↑' or '↓' or '←' or '→' || ch == LockCodepoint)
            {
                any = true;
                break;
            }
        }

        if (!any)
            return panel;

        var blanked = new System.Text.StringBuilder(panel.Length);
        Color fg = DefaultFg;
        bool dim = false;
        int fadeMilli = 1000;
        float cellW = MeasureGlyphWidth(font, "M", fontSize, spacing);
        float lineH = MeasureCellHeight(font, fontSize, spacing);
        float x = originX;
        int i = 0;
        while (i < panel.Length)
        {
            int at = i;
            if (TryConsumeCsi(panel, ref i, out char final, out ReadOnlySpan<char> paramSpan))
            {
                blanked.Append(panel, at, i - at);
                if (final == 'm')
                    ApplySgr(paramSpan, ref fg, ref dim, ref fadeMilli);
                continue;
            }

            char ch = panel[i];
            if (ch is '↑' or '↓' or '←' or '→' || ch == LockCodepoint)
            {
                labels.Add(new MapLabel
                {
                    Text = ch.ToString(),
                    X = x,
                    Y = rowY,
                    Width = cellW,
                    Height = lineH,
                    Color = FadeTowardBackground(dim ? DimColor(fg) : fg, fadeMilli),
                });
                blanked.Append(' ');
                x += cellW;
                i++;
                continue;
            }

            int step = char.IsSurrogatePair(panel, i) ? 2 : 1;
            blanked.Append(panel, i, step);
            x += cellW;
            i += step;
        }

        return blanked.ToString();
    }

    /// <summary>Scissor a room picture. When the picture is zoomed, the clip follows the camera.</summary>
    private static void BeginPictureScissor(Rectangle clip)
    {
        float x = clip.X;
        float y = clip.Y;
        float w = clip.Width;
        float h = clip.Height;
        if (ViewCamera.Current is { Active: true } view)
        {
            Vector2 topLeft = Raylib.GetWorldToScreen2D(new Vector2(clip.X, clip.Y), view.Camera);
            Vector2 bottomRight = Raylib.GetWorldToScreen2D(
                new Vector2(clip.X + clip.Width, clip.Y + clip.Height),
                view.Camera);
            x = MathF.Min(topLeft.X, bottomRight.X);
            y = MathF.Min(topLeft.Y, bottomRight.Y);
            w = MathF.Abs(bottomRight.X - topLeft.X);
            h = MathF.Abs(bottomRight.Y - topLeft.Y);
        }

        Raylib.BeginScissorMode(
            (int)MathF.Floor(x),
            (int)MathF.Floor(y),
            Math.Max(1, (int)MathF.Ceiling(w)),
            Math.Max(1, (int)MathF.Ceiling(h)));
    }

    /// <summary>Room title, upright and centered in the room, on a fixed row under the picture area.</summary>
    private static void DrawRoomPictureTitle(
        Tav.ScaledPicture picture,
        Font font,
        float fontSize,
        float spacing,
        float centerX,
        float titleTop,
        Rectangle clip)
    {
        if (string.IsNullOrEmpty(picture.Title))
            return;

        string[] titleLines = picture.Title.Split('\n');
        float lineH = MeasureCellHeight(font, fontSize, spacing);
        for (int i = 0; i < titleLines.Length; i++)
        {
            string line = titleLines[i];
            if (string.IsNullOrEmpty(line))
                continue;

            string plain = VisibleAnsiText(line);
            Vector2 ink = Raylib.MeasureTextEx(font, plain, fontSize, spacing);
            float drawX = centerX - ink.X * 0.5f;
            DrawLine(font, line, new Vector2(drawX, titleTop + i * lineH), fontSize, spacing, clip);
        }
    }

    private static string VisibleAnsiText(string line)
    {
        if (string.IsNullOrEmpty(line) || !line.Contains('\x1b'))
            return line;

        var plain = new System.Text.StringBuilder(line.Length);
        int i = 0;
        while (i < line.Length)
        {
            if (TryConsumeCsi(line, ref i, out _, out _))
                continue;

            int step = char.IsSurrogatePair(line, i) ? 2 : 1;
            plain.Append(line, i, step);
            i += step;
        }

        return plain.ToString();
    }

    /// <summary>Map a flat point in the room window to its place on the tilted map.</summary>
    private static void MapTiltPoint(float srcU, float srcV, out float screenU, out float screenV, out float width)
    {
        // The view texture is drawn flipped, so fragTexCoord.y is 1 at the top of the window.
        float texY = 1f - srcV;
        float v = texY / (MapTiltFarScale + texY * (1f - MapTiltFarScale));
        screenV = 1f - v;
        width = MapTiltFarScale / (MapTiltFarScale + (1f - MapTiltFarScale) * texY);
        screenU = 0.5f + (srcU - 0.5f) * width;
    }

    /// <summary>Flat room V that lands on <paramref name="screenV"/> after the map tilt.</summary>
    private static float FlatSrcVFromScreenV(float screenV)
    {
        float v = 1f - screenV;
        float texY = (v * MapTiltFarScale) / Math.Max(0.0001f, 1f - v * (1f - MapTiltFarScale));
        return 1f - texY;
    }

    /// <summary>Pictured-room exit arrows are drawn larger than a text cell.</summary>
    private static float ExitArrowHeight(float lineHeight) => Math.Max(24f, lineHeight * 1.55f);

    /// <summary>Filled exit arrow. The tip points toward the neighboring room.</summary>
    private static void DrawExitArrow(char direction, float cx, float cy, float height, Color color, Rectangle clip)
    {
        float halfH = height * 0.5f;
        float halfW = height * 0.42f;
        if (direction is '←' or '→')
        {
            halfH = height * 0.42f;
            halfW = height * 0.5f;
        }

        cx = Math.Clamp(cx, clip.X + halfW + 1f, clip.X + clip.Width - halfW - 1f);
        cy = Math.Clamp(cy, clip.Y + halfH + 1f, clip.Y + clip.Height - halfH - 1f);

        Color outline = Background;
        outline.A = color.A;
        DrawExitArrowShape(direction, cx, cy, height + 3f, outline);
        DrawExitArrowShape(direction, cx, cy, height, color);
    }

    private static void DrawExitArrowShape(char direction, float cx, float cy, float height, Color color)
    {
        float head = height * 0.52f;
        float shaft = height * 0.34f;
        if (direction == '↑')
        {
            float tipY = cy - height * 0.5f;
            float baseY = tipY + head;
            Raylib.DrawTriangle(
                new Vector2(cx, tipY),
                new Vector2(cx - height * 0.42f, baseY),
                new Vector2(cx + height * 0.42f, baseY),
                color);
            Raylib.DrawRectangleRec(new Rectangle(cx - shaft * 0.5f, baseY - 1f, shaft, height - head + 1f), color);
            return;
        }

        if (direction == '↓')
        {
            float tipY = cy + height * 0.5f;
            float baseY = tipY - head;
            Raylib.DrawTriangle(
                new Vector2(cx, tipY),
                new Vector2(cx + height * 0.42f, baseY),
                new Vector2(cx - height * 0.42f, baseY),
                color);
            Raylib.DrawRectangleRec(new Rectangle(cx - shaft * 0.5f, cy - height * 0.5f, shaft, height - head + 1f), color);
            return;
        }

        if (direction == '←')
        {
            float tipX = cx - height * 0.5f;
            float baseX = tipX + head;
            Raylib.DrawTriangle(
                new Vector2(tipX, cy),
                new Vector2(baseX, cy + height * 0.42f),
                new Vector2(baseX, cy - height * 0.42f),
                color);
            Raylib.DrawRectangleRec(new Rectangle(baseX - 1f, cy - shaft * 0.5f, height - head + 1f, shaft), color);
            return;
        }

        if (direction != '→')
            return;

        float eastTip = cx + height * 0.5f;
        float eastBase = eastTip - head;
        Raylib.DrawTriangle(
            new Vector2(eastTip, cy),
            new Vector2(eastBase, cy - height * 0.42f),
            new Vector2(eastBase, cy + height * 0.42f),
            color);
        Raylib.DrawRectangleRec(new Rectangle(cx - height * 0.5f, cy - shaft * 0.5f, height - head + 1f, shaft), color);
    }

    /// <summary>Draw room names upright on the tilted map, at the perspective position of their flat centers.</summary>
    private static void DrawUprightMapLabels(
        List<MapLabel> labels,
        Font font,
        float fontSize,
        float spacing,
        int srcX,
        int srcY,
        int sw,
        int sh,
        Rectangle dest,
        float screenHeight,
        byte alpha)
    {
        if (labels.Count == 0 || sw < 1 || sh < 1 || screenHeight < 1f)
            return;

        float scale = dest.Height / screenHeight;
        int clipX = (int)MathF.Floor(dest.X);
        int clipY = (int)MathF.Floor(dest.Y);
        int clipW = Math.Max(1, (int)MathF.Ceiling(dest.Width));
        int clipH = Math.Max(1, (int)MathF.Ceiling(dest.Height));
        var clip = new Rectangle(clipX, clipY, clipW, clipH);
        Raylib.BeginScissorMode(clipX, clipY, clipW, clipH);
        foreach (MapLabel label in labels)
        {
            bool arrow = label.Text.Length == 1 && label.Text[0] is '↑' or '↓' or '←' or '→';
            float srcU = (label.X + label.Width * 0.5f - srcX) / sw;
            float srcV = (label.Y + label.Height * 0.5f - srcY) / sh;
            if (srcU < -0.05f || srcU > 1.05f || srcV < -0.05f || srcV > 1.05f)
                continue;

            MapTiltPoint(srcU, srcV, out float screenU, out float screenV, out _);
            float size = fontSize * scale;
            float gap = spacing * scale;
            Color color = label.Color;
            color.A = alpha;
            if (arrow)
            {
                float arrowH = ExitArrowHeight(size);
                float cx = dest.X + screenU * dest.Width;
                float cy = dest.Y + screenV * dest.Height;
                DrawExitArrow(label.Text[0], cx, cy, arrowH, color, clip);
                continue;
            }

            if (label.Text.Length == 1 && label.Text[0] == LockCodepoint)
            {
                float lockH = ExitArrowHeight(size);
                float cx = dest.X + screenU * dest.Width;
                float cy = dest.Y + screenV * dest.Height;
                DrawLockIcon(cx, cy, lockH, color, clip);
                continue;
            }

            Vector2 ink = Raylib.MeasureTextEx(font, label.Text, size, gap);
            float nameX = dest.X + screenU * dest.Width - ink.X * 0.5f;
            float nameY = dest.Y + screenV * dest.Height - ink.Y * 0.5f;
            Raylib.DrawTextEx(font, label.Text, new Vector2(nameX, nameY), size, gap, color);
        }

        Raylib.EndScissorMode();
    }

    /// <summary>The adventure main screen marks the mini-map with <see cref="Tav.AdventureLayout.GridSnapMark"/>.</summary>
    private static bool MapTiltReady()
    {
        if (_mapTiltTried)
            return _mapTiltReady;

        _mapTiltTried = true;
        FramebufferState previous = FramebufferState.Save();
        _mapTilt = Raylib.LoadShaderFromMemory(null, MapTiltFragment);
        previous.Restore();
        _mapTiltReady = Raylib.IsShaderReady(_mapTilt);
        if (!_mapTiltReady)
            return false;

        _mapTiltFarLoc = Raylib.GetShaderLocation(_mapTilt, "farScale");
        return true;
    }

    /// <summary>Copy a room-map window to the screen, optionally tilted back in perspective.</summary>
    private static void BlitRoomMap(
        RenderTexture2D source,
        int srcX,
        int srcY,
        int sw,
        int sh,
        Rectangle dest,
        Color tint,
        bool tilted)
    {
        if (sw < 1 || sh < 1)
            return;

        // Render textures are stored bottom-up. Negative height flips this window right-side up.
        float sourceY = source.Texture.Height - srcY - sh;
        var sourceRect = new Rectangle(srcX, sourceY, sw, -sh);
        if (!tilted || !MapTiltReady())
        {
            Raylib.DrawTexturePro(source.Texture, sourceRect, dest, Vector2.Zero, 0f, tint);
            return;
        }

        FramebufferState caller = FramebufferState.Save();
        Rlgl.DrawRenderBatchActive();
        RenderTexture2D view = MapViewTarget(sw, sh);
        caller.Restore();
        if (!Raylib.IsRenderTextureReady(view))
        {
            Raylib.DrawTexturePro(source.Texture, sourceRect, dest, Vector2.Zero, 0f, tint);
            return;
        }

        FramebufferState previous = FramebufferState.Save();
        Raylib.BeginTextureMode(view);
        Raylib.ClearBackground(Background);
        Raylib.DrawTexturePro(
            source.Texture,
            sourceRect,
            new Rectangle(0, 0, sw, sh),
            Vector2.Zero,
            0f,
            new Color((byte)255, (byte)255, (byte)255, (byte)255));
        Raylib.EndTextureMode();
        previous.Restore();

        float viewY = view.Texture.Height - sh;
        Raylib.SetTextureFilter(view.Texture, TextureFilter.TEXTURE_FILTER_BILINEAR);
        Raylib.SetShaderValue(_mapTilt, _mapTiltFarLoc, MapTiltFarScale, ShaderUniformDataType.SHADER_UNIFORM_FLOAT);
        Raylib.BeginShaderMode(_mapTilt);
        Raylib.DrawTexturePro(
            view.Texture,
            new Rectangle(0, viewY, sw, -sh),
            dest,
            Vector2.Zero,
            0f,
            tint);
        Raylib.EndShaderMode();
        Raylib.SetTextureFilter(view.Texture, TextureFilter.TEXTURE_FILTER_POINT);
    }

    /// <summary>Warp a flat floor picture onto the tilted ground. Empty pixels stay clear.</summary>
    private static void BlitFloorPicture(
        RenderTexture2D source,
        int sw,
        int sh,
        Rectangle dest,
        Color tint)
    {
        if (sw < 1 || sh < 1 || !FloorTiltReady())
            return;

        float sourceY = source.Texture.Height - sh;
        var sourceRect = new Rectangle(0, sourceY, sw, -sh);
        FramebufferState caller = FramebufferState.Save();
        Rlgl.DrawRenderBatchActive();
        RenderTexture2D view = MapViewTarget(sw, sh);
        caller.Restore();
        if (!Raylib.IsRenderTextureReady(view))
            return;

        FramebufferState previous = FramebufferState.Save();
        Raylib.BeginTextureMode(view);
        Raylib.ClearBackground(new Color((byte)0, (byte)0, (byte)0, (byte)0));
        Raylib.DrawTexturePro(
            source.Texture,
            sourceRect,
            new Rectangle(0, 0, sw, sh),
            Vector2.Zero,
            0f,
            new Color((byte)255, (byte)255, (byte)255, (byte)255));
        Raylib.EndTextureMode();
        previous.Restore();

        float viewY = view.Texture.Height - sh;
        Raylib.SetTextureFilter(view.Texture, TextureFilter.TEXTURE_FILTER_BILINEAR);
        Raylib.SetShaderValue(_floorTilt, _floorTiltFarLoc, MapTiltFarScale, ShaderUniformDataType.SHADER_UNIFORM_FLOAT);
        Raylib.BeginShaderMode(_floorTilt);
        Raylib.DrawTexturePro(
            view.Texture,
            new Rectangle(0, viewY, sw, -sh),
            dest,
            Vector2.Zero,
            0f,
            tint);
        Raylib.EndShaderMode();
        Raylib.SetTextureFilter(view.Texture, TextureFilter.TEXTURE_FILTER_POINT);
    }

    /// <summary>Hold a yaw and pitch for a dump. Mouse drag takes over again after <see cref="ClearPictureOrbit"/>.</summary>
    public static void SetPictureOrbit(float yaw, float pitch)
    {
        _pictureYaw = WrapPictureYaw(yaw);
        _picturePitch = Math.Clamp(pitch, -PictureOrbitPitchLimit, PictureOrbitPitchLimit);
        _pictureOrbitHeld = true;
        _pictureDragging = false;
    }

    /// <summary>Return the layered picture to the mouse.</summary>
    public static void ClearPictureOrbit()
    {
        _pictureOrbitHeld = false;
        _pictureYaw = 0f;
        _picturePitch = 0f;
        _pictureDragging = false;
    }

    private static bool PictureOrbitActive() =>
        MathF.Abs(_pictureYaw) > 0.001f || MathF.Abs(_picturePitch) > 0.001f;

    /// <summary>Drag turns a room picture, including a floor picture. Other screens leave the orbit alone until the picture is gone.</summary>
    private static void UpdatePictureOrbit(IReadOnlyList<Tav.ScaledPicture>? pictures)
    {
        _pictureTraveling = RoomPicturesTraveling(pictures);
        if (!_pictureTraveling)
        {
            string settledId = SettledRoomPictureId(pictures);
            if (settledId != _pictureSettledRoomId)
            {
                _pictureSettledRoomId = settledId;
                if (!_pictureOrbitHeld)
                {
                    _pictureYaw = 0f;
                    _picturePitch = 0f;
                }

                _pictureDragging = false;
                ViewCamera.Current?.ResetView();
            }
        }
        else
            _pictureDragging = false;

        bool orbitable = _pictureTraveling || _pictureSettledRoomId.Length > 0;
        if (!orbitable)
        {
            if (!_pictureOrbitHeld)
            {
                _pictureYaw = 0f;
                _picturePitch = 0f;
            }

            _pictureDragging = false;
            return;
        }

        if (_pictureTraveling || _pictureOrbitHeld || !Raylib.IsWindowReady())
            return;

        bool down = Raylib.IsMouseButtonDown(MouseButton.MOUSE_BUTTON_LEFT);
        Vector2 mouse = Raylib.GetMousePosition();
        if (!down)
        {
            _pictureDragging = false;
            return;
        }

        if (!_pictureDragging)
        {
            if (!Raylib.IsMouseButtonPressed(MouseButton.MOUSE_BUTTON_LEFT))
                return;

            _pictureDragging = true;
            _pictureDragLast = mouse;
            return;
        }

        float dx = mouse.X - _pictureDragLast.X;
        float dy = mouse.Y - _pictureDragLast.Y;
        _pictureDragLast = mouse;
        _pictureYaw = WrapPictureYaw(_pictureYaw + dx * 0.008f);
        _picturePitch = Math.Clamp(_picturePitch + dy * 0.006f, -PictureOrbitPitchLimit, PictureOrbitPitchLimit);
    }

    /// <summary>The leaving room keeps its turn until the walk or stair fade is finished.</summary>
    private static bool RoomPicturesTraveling(IReadOnlyList<Tav.ScaledPicture>? pictures)
    {
        if (pictures is null)
            return false;

        int roomPictures = 0;
        foreach (Tav.ScaledPicture picture in pictures)
        {
            if (!picture.UprightInRoom && !picture.FloorInRoom)
                continue;

            roomPictures++;
            if (Math.Abs(picture.OffsetColumns) > 0.001
                || Math.Abs(picture.OffsetRows) > 0.001
                || picture.Opacity < 0.999)
                return true;
        }

        return roomPictures > 1;
    }

    private static string SettledRoomPictureId(IReadOnlyList<Tav.ScaledPicture>? pictures)
    {
        if (pictures is null)
            return "";

        foreach (Tav.ScaledPicture picture in pictures)
        {
            if (!picture.UprightInRoom && !picture.FloorInRoom)
                continue;

            if (picture.RoomId.Length > 0)
                return picture.RoomId;
            if (picture.Title.Length > 0)
                return picture.Title;
            return "room";
        }

        return "";
    }

    /// <summary>Draw the arriving room at rest. The room being left keeps the turn it had.</summary>
    private static void PushPictureOrbit(Tav.ScaledPicture picture)
    {
        _pictureSavedYaw = _pictureYaw;
        _pictureSavedPitch = _picturePitch;
        _pictureOrbitPushed = true;
        if (!_pictureTraveling)
            return;

        string id = picture.RoomId.Length > 0 ? picture.RoomId : picture.Title;
        if (id == _pictureSettledRoomId)
            return;

        _pictureYaw = 0f;
        _picturePitch = 0f;
    }

    private static void PopPictureOrbit()
    {
        if (!_pictureOrbitPushed)
            return;

        _pictureYaw = _pictureSavedYaw;
        _picturePitch = _pictureSavedPitch;
        _pictureOrbitPushed = false;
    }

    private static float WrapPictureYaw(float yaw)
    {
        float wrapped = MathF.IEEERemainder(yaw, MathF.Tau);
        return wrapped;
    }

    /// <summary>Rasterize one depth plane, then draw it as a turned card.</summary>
    private static void DrawOrbitingLayer(
        Font font,
        string[] plane,
        float layerX,
        float layerY,
        float layerScale,
        float layerStep,
        float fontSize,
        float spacing,
        float cellWidth,
        float viewLeft,
        float viewTop,
        float viewW,
        float viewH,
        float pivotX,
        float pivotY,
        float depthZ)
    {
        int layerCols = 1;
        foreach (string line in plane)
            layerCols = Math.Max(layerCols, VisibleAnsiText(line).Length);

        float layerW = layerCols * cellWidth * layerScale;
        float layerH = plane.Length * layerStep;
        if (layerW < 1f || layerH < 1f || viewW < 1f || viewH < 1f)
            return;

        int raster = MapTiltRaster;
        int tw = Math.Max(1, (int)MathF.Ceiling(viewW) * raster);
        int th = Math.Max(1, (int)MathF.Ceiling(viewH) * raster);
        FramebufferState caller = FramebufferState.Save();
        Rlgl.DrawRenderBatchActive();
        RenderTexture2D target = FloorPictureTarget(tw, th);
        caller.Restore();
        if (!Raylib.IsRenderTextureReady(target))
            return;

        FramebufferState previous = FramebufferState.Save();
        Raylib.BeginTextureMode(target);
        Raylib.ClearBackground(new Color((byte)0, (byte)0, (byte)0, (byte)0));
        var texClip = new Rectangle(0, 0, tw, th);
        DrawRoomPicturePlane(
            font,
            plane,
            (layerX - viewLeft) * raster,
            (layerY - viewTop) * raster,
            fontSize * layerScale * raster,
            spacing * layerScale * raster,
            layerStep * raster,
            texClip);

        Raylib.EndTextureMode();
        previous.Restore();

        Vector2 topLeft = ProjectOrbitPoint(layerX, layerY, depthZ, pivotX, pivotY);
        Vector2 topRight = ProjectOrbitPoint(layerX + layerW, layerY, depthZ, pivotX, pivotY);
        Vector2 bottomRight = ProjectOrbitPoint(layerX + layerW, layerY + layerH, depthZ, pivotX, pivotY);
        Vector2 bottomLeft = ProjectOrbitPoint(layerX, layerY + layerH, depthZ, pivotX, pivotY);

        float texW = Math.Max(1f, target.Texture.Width);
        float texH = Math.Max(1f, target.Texture.Height);
        float u0 = Math.Clamp((layerX - viewLeft) * raster / texW, 0f, 1f);
        float u1 = Math.Clamp((layerX + layerW - viewLeft) * raster / texW, 0f, 1f);
        float vTop = Math.Clamp((layerY - viewTop) * raster / texH, 0f, 1f);
        float vBottom = Math.Clamp((layerY + layerH - viewTop) * raster / texH, 0f, 1f);
        // Render textures are stored bottom-up.
        float tvTop = 1f - vTop;
        float tvBottom = 1f - vBottom;

        Raylib.SetTextureFilter(target.Texture, TextureFilter.TEXTURE_FILTER_BILINEAR);
        DrawTexturedQuad(
            target.Texture,
            topLeft,
            topRight,
            bottomRight,
            bottomLeft,
            u0,
            u1,
            tvTop,
            tvBottom,
            _glyphAlpha);
        Raylib.SetTextureFilter(target.Texture, TextureFilter.TEXTURE_FILTER_POINT);

        var clip = new Rectangle(viewLeft, viewTop, viewW, viewH);
        DrawPictureCubes3D(
            font,
            plane,
            layerX,
            layerY,
            fontSize * layerScale,
            spacing * layerScale,
            layerStep,
            clip,
            new PictureCubeView
            {
                Orbit = true,
                PivotX = pivotX,
                PivotY = pivotY,
                LayerZ = depthZ,
            });
    }

    /// <summary>Turn a floor picture from its tilted rest pose.</summary>
    private static void DrawOrbitingFloorPicture(
        Tav.ScaledPicture picture,
        Font font,
        float fontSize,
        float spacing,
        float cellWidth,
        float lineHeight,
        float scale,
        float originX,
        float originY,
        float centerCol,
        int srcRows,
        float viewLeft,
        float viewTop,
        float viewW,
        float viewH,
        float titleCenterX,
        float titleTop,
        Rectangle clip,
        byte alpha)
    {
        byte previousAlpha = _glyphAlpha;
        _glyphAlpha = alpha;
        BeginPictureScissor(clip);
        string[][] layers = picture.Layers.Length > 1 ? picture.Layers : [picture.Lines];
        float pictureCenterX = originX + centerCol * cellWidth * scale;
        float step = lineHeight * scale;
        float pivotY = originY + srcRows * step * 0.5f;
        float layerDepth = MeasureGlyphWidth(font, "M", fontSize * scale, spacing);
        int[] layerOrder = new int[layers.Length];
        for (int i = 0; i < layerOrder.Length; i++)
            layerOrder[i] = i;

        Array.Sort(layerOrder, (a, b) =>
        {
            float za = ProjectFloorOrbitCorner(
                pictureCenterX,
                pivotY,
                (layers.Length - 1 - a) * layerDepth,
                new PictureCubeView
                {
                    Floor = true,
                    Orbit = true,
                    PivotX = pictureCenterX,
                    PivotY = pivotY,
                    LayerZ = 0f,
                    ViewLeft = viewLeft,
                    ViewTop = viewTop,
                    ViewW = viewW,
                    ViewH = viewH,
                }).Z;
            float zb = ProjectFloorOrbitCorner(
                pictureCenterX,
                pivotY,
                (layers.Length - 1 - b) * layerDepth,
                new PictureCubeView
                {
                    Floor = true,
                    Orbit = true,
                    PivotX = pictureCenterX,
                    PivotY = pivotY,
                    LayerZ = 0f,
                    ViewLeft = viewLeft,
                    ViewTop = viewTop,
                    ViewW = viewW,
                    ViewH = viewH,
                }).Z;
            return zb.CompareTo(za);
        });

        foreach (int layer in layerOrder)
        {
            string[] plane = layers[layer];
            if (plane.Length == 0)
                continue;

            bool near = layer == layers.Length - 1;
            int behind = layers.Length - 1 - layer;
            float z = behind * layerDepth;
            byte layerAlpha = _glyphAlpha;
            if (!near)
                _glyphAlpha = (byte)Math.Clamp((int)MathF.Round(layerAlpha * 0.96f), 0, 255);

            DrawOrbitingFloorLayer(
                font,
                plane,
                originX,
                originY,
                scale,
                step,
                fontSize,
                spacing,
                cellWidth,
                viewLeft,
                viewTop,
                viewW,
                viewH,
                pictureCenterX,
                pivotY,
                z);
            _glyphAlpha = layerAlpha;
        }

        DrawRoomPictureTitle(picture, font, fontSize, spacing, titleCenterX, titleTop, clip);
        Raylib.EndScissorMode();
        _glyphAlpha = previousAlpha;
    }

    /// <summary>Rasterize one floor plane, then draw it as a turned card on the tilted ground.</summary>
    private static void DrawOrbitingFloorLayer(
        Font font,
        string[] plane,
        float layerX,
        float layerY,
        float layerScale,
        float layerStep,
        float fontSize,
        float spacing,
        float cellWidth,
        float viewLeft,
        float viewTop,
        float viewW,
        float viewH,
        float pivotX,
        float pivotY,
        float depthZ)
    {
        int layerCols = 1;
        foreach (string line in plane)
            layerCols = Math.Max(layerCols, VisibleAnsiText(line).Length);

        float layerW = layerCols * cellWidth * layerScale;
        float layerH = plane.Length * layerStep;
        if (layerW < 1f || layerH < 1f || viewW < 1f || viewH < 1f)
            return;

        int raster = MapTiltRaster;
        int tw = Math.Max(1, (int)MathF.Ceiling(viewW) * raster);
        int th = Math.Max(1, (int)MathF.Ceiling(viewH) * raster);
        FramebufferState caller = FramebufferState.Save();
        Rlgl.DrawRenderBatchActive();
        RenderTexture2D target = FloorPictureTarget(tw, th);
        caller.Restore();
        if (!Raylib.IsRenderTextureReady(target))
            return;

        FramebufferState previous = FramebufferState.Save();
        Raylib.BeginTextureMode(target);
        Raylib.ClearBackground(new Color((byte)0, (byte)0, (byte)0, (byte)0));
        var texClip = new Rectangle(0, 0, tw, th);
        DrawRoomPicturePlane(
            font,
            plane,
            (layerX - viewLeft) * raster,
            (layerY - viewTop) * raster,
            fontSize * layerScale * raster,
            spacing * layerScale * raster,
            layerStep * raster,
            texClip);

        Raylib.EndTextureMode();
        previous.Restore();

        var view = new PictureCubeView
        {
            Floor = true,
            Orbit = true,
            PivotX = pivotX,
            PivotY = pivotY,
            LayerZ = depthZ,
            ViewLeft = viewLeft,
            ViewTop = viewTop,
            ViewW = viewW,
            ViewH = viewH,
        };
        Vector3 topLeft3 = ProjectFloorOrbitCorner(layerX, layerY, depthZ, view);
        Vector3 topRight3 = ProjectFloorOrbitCorner(layerX + layerW, layerY, depthZ, view);
        Vector3 bottomRight3 = ProjectFloorOrbitCorner(layerX + layerW, layerY + layerH, depthZ, view);
        Vector3 bottomLeft3 = ProjectFloorOrbitCorner(layerX, layerY + layerH, depthZ, view);
        var topLeft = new Vector2(topLeft3.X, topLeft3.Y);
        var topRight = new Vector2(topRight3.X, topRight3.Y);
        var bottomRight = new Vector2(bottomRight3.X, bottomRight3.Y);
        var bottomLeft = new Vector2(bottomLeft3.X, bottomLeft3.Y);

        float texW = Math.Max(1f, target.Texture.Width);
        float texH = Math.Max(1f, target.Texture.Height);
        float u0 = Math.Clamp((layerX - viewLeft) * raster / texW, 0f, 1f);
        float u1 = Math.Clamp((layerX + layerW - viewLeft) * raster / texW, 0f, 1f);
        float vTop = Math.Clamp((layerY - viewTop) * raster / texH, 0f, 1f);
        float vBottom = Math.Clamp((layerY + layerH - viewTop) * raster / texH, 0f, 1f);
        float tvTop = 1f - vTop;
        float tvBottom = 1f - vBottom;

        Raylib.SetTextureFilter(target.Texture, TextureFilter.TEXTURE_FILTER_BILINEAR);
        DrawTexturedQuad(
            target.Texture,
            topLeft,
            topRight,
            bottomRight,
            bottomLeft,
            u0,
            u1,
            tvTop,
            tvBottom,
            _glyphAlpha);
        Raylib.SetTextureFilter(target.Texture, TextureFilter.TEXTURE_FILTER_POINT);

        var clip = new Rectangle(viewLeft, viewTop, viewW, viewH);
        DrawPictureCubes3D(
            font,
            plane,
            layerX,
            layerY,
            fontSize * layerScale,
            spacing * layerScale,
            layerStep,
            clip,
            view);
    }

    /// <summary>Turn a rest-pose point around the picture pivot. Rest yaw and pitch leave the point still.</summary>
    private static Vector2 ProjectOrbitPoint(float x, float y, float z, float pivotX, float pivotY)
    {
        float lx = x - pivotX;
        float ly = y - pivotY;
        float cosY = MathF.Cos(_pictureYaw);
        float sinY = MathF.Sin(_pictureYaw);
        float x1 = lx * cosY + z * sinY;
        float z1 = -lx * sinY + z * cosY;
        float cosP = MathF.Cos(_picturePitch);
        float sinP = MathF.Sin(_picturePitch);
        float y2 = ly * cosP - z1 * sinP;
        float z2 = ly * sinP + z1 * cosP;
        float rest = PictureOrbitFocal / (PictureOrbitFocal + z);
        float persp = PictureOrbitFocal / MathF.Max(8f, PictureOrbitFocal + z2);
        float rel = persp / rest;
        return new Vector2(pivotX + x1 * rel, pivotY + y2 * rel);
    }

    private static void DrawTexturedQuad(
        Texture2D texture,
        Vector2 topLeft,
        Vector2 topRight,
        Vector2 bottomRight,
        Vector2 bottomLeft,
        float u0,
        float u1,
        float vTop,
        float vBottom,
        byte alpha)
    {
        Rlgl.DrawRenderBatchActive();
        Rlgl.SetTexture(texture.Id);
        Rlgl.Begin(DrawMode.QUADS);
        Rlgl.Color4ub(255, 255, 255, alpha);
        Rlgl.TexCoord2f(u0, vTop);
        Rlgl.Vertex2f(topLeft.X, topLeft.Y);
        Rlgl.TexCoord2f(u0, vBottom);
        Rlgl.Vertex2f(bottomLeft.X, bottomLeft.Y);
        Rlgl.TexCoord2f(u1, vBottom);
        Rlgl.Vertex2f(bottomRight.X, bottomRight.Y);
        Rlgl.TexCoord2f(u1, vTop);
        Rlgl.Vertex2f(topRight.X, topRight.Y);
        Rlgl.End();
        Rlgl.SetTexture(0);
    }

    /// <summary>Reuse one framebuffer for a floor picture before it is tilted.</summary>
    private static RenderTexture2D FloorPictureTarget(int width, int height)
    {
        if (_floorPictureReady && _floorPictureW == width && _floorPictureH == height && Raylib.IsRenderTextureReady(_floorPicture))
            return _floorPicture;

        if (_floorPictureReady && Raylib.IsRenderTextureReady(_floorPicture))
            Raylib.UnloadRenderTexture(_floorPicture);

        _floorPicture = Raylib.LoadRenderTexture(width, height);
        _floorPictureW = width;
        _floorPictureH = height;
        _floorPictureReady = Raylib.IsRenderTextureReady(_floorPicture);
        if (!_floorPictureReady)
            return _floorPicture;

        Raylib.SetTextureFilter(_floorPicture.Texture, TextureFilter.TEXTURE_FILTER_POINT);
        Raylib.SetTextureWrap(_floorPicture.Texture, TextureWrap.TEXTURE_WRAP_CLAMP);
        return _floorPicture;
    }

    private static bool FloorTiltReady()
    {
        if (_floorTiltTried)
            return _floorTiltReady;

        _floorTiltTried = true;
        FramebufferState previous = FramebufferState.Save();
        _floorTilt = Raylib.LoadShaderFromMemory(null, FloorTiltFragment);
        previous.Restore();
        _floorTiltReady = Raylib.IsShaderReady(_floorTilt);
        if (!_floorTiltReady)
            return false;

        _floorTiltFarLoc = Raylib.GetShaderLocation(_floorTilt, "farScale");
        return true;
    }

    /// <summary>Reuse one framebuffer for the visible room-map window.</summary>
    private static RenderTexture2D MapViewTarget(int width, int height)
    {
        if (_mapViewReady && _mapViewW == width && _mapViewH == height && Raylib.IsRenderTextureReady(_mapView))
            return _mapView;

        if (_mapViewReady && Raylib.IsRenderTextureReady(_mapView))
            Raylib.UnloadRenderTexture(_mapView);

        _mapView = Raylib.LoadRenderTexture(width, height);
        _mapViewW = width;
        _mapViewH = height;
        _mapViewReady = Raylib.IsRenderTextureReady(_mapView);
        if (!_mapViewReady)
            return _mapView;

        Raylib.SetTextureFilter(_mapView.Texture, TextureFilter.TEXTURE_FILTER_POINT);
        Raylib.SetTextureWrap(_mapView.Texture, TextureWrap.TEXTURE_WRAP_CLAMP);
        return _mapView;
    }

    /// <summary>Reuse one framebuffer for the room card. A new size replaces the previous one.</summary>
    private static RenderTexture2D RoomMapTarget(int width, int height)
    {
        if (_roomMapReady && _roomMapW == width && _roomMapH == height && Raylib.IsRenderTextureReady(_roomMap))
            return _roomMap;

        if (_roomMapReady && Raylib.IsRenderTextureReady(_roomMap))
            Raylib.UnloadRenderTexture(_roomMap);

        _roomMap = Raylib.LoadRenderTexture(width, height);
        _roomMapW = width;
        _roomMapH = height;
        _roomMapReady = Raylib.IsRenderTextureReady(_roomMap);
        if (!_roomMapReady)
            return _roomMap;

        Raylib.SetTextureFilter(_roomMap.Texture, TextureFilter.TEXTURE_FILTER_POINT);
        Raylib.SetTextureWrap(_roomMap.Texture, TextureWrap.TEXTURE_WRAP_CLAMP);
        return _roomMap;
    }

    /// <summary>Repaints the gray bottom edge of a mini-map after the overflow row has been used as scroll source.</summary>
    private static void DrawPinnedFrameBottom(
        Font font,
        Rectangle contentArea,
        int colStart,
        int columnCount,
        float y,
        float fontSize,
        float spacing,
        float cellWidth,
        float lineHeight)
    {
        float left = contentArea.X + (colStart - 1) * cellWidth;
        float width = (columnCount + 2) * cellWidth;
        Raylib.DrawRectangleRec(new Rectangle(left, y, width, lineHeight), Background);
        var rule = new Color((byte)102, (byte)102, (byte)102, (byte)255);
        Raylib.DrawTextEx(font, "└", new Vector2(left, y), fontSize, spacing, rule);
        for (int c = 0; c < columnCount; c++)
            Raylib.DrawTextEx(font, "─", new Vector2(left + (c + 1) * cellWidth, y), fontSize, spacing, rule);
        Raylib.DrawTextEx(font, "┘", new Vector2(left + (columnCount + 1) * cellWidth, y), fontSize, spacing, rule);
    }

    /// <summary>
    /// Splits <paramref name="line"/> by visible column into <c>[0, start)</c>, <c>[start, end)</c>, and <c>[end, ∞)</c>.
    /// Each piece begins with the SGR state in effect at its first column so it draws with the right colors on its own.
    /// </summary>
    private static string[] SplitColumns(string line, int start, int end)
    {
        var parts = new[] { new System.Text.StringBuilder(), new System.Text.StringBuilder(), new System.Text.StringBuilder() };
        var sgr = new System.Text.StringBuilder();
        int col = 0;
        int part = -1;
        int i = 0;
        while (i < line.Length)
        {
            int at = i;
            if (TryConsumeCsi(line, ref i, out char final, out ReadOnlySpan<char> paramSpan))
            {
                if (final != 'm')
                    continue;

                if (paramSpan.Length == 0 || paramSpan.SequenceEqual("0".AsSpan()))
                    sgr.Clear();
                sgr.Append(line, at, i - at);
                if (part >= 0)
                    parts[part].Append(line, at, i - at);
                continue;
            }

            int which = col < start ? 0 : col < end ? 1 : 2;
            if (which != part)
            {
                part = which;
                parts[part].Append(sgr);
            }

            int adv = char.IsSurrogatePair(line, i) ? 2 : 1;
            parts[part].Append(line, i, adv);
            i += adv;
            col++;
        }

        return [parts[0].ToString(), parts[1].ToString(), parts[2].ToString()];
    }

    /// <summary>
    /// Composites every editor layer on the canvas. The active layer stays solid.
    /// Layers in front of it stay translucent so the whole stack remains visible.
    /// </summary>
    public static void DrawEditorLayerOverlay(Font font, Rectangle contentArea, Tav.EditorLayerOverlay? overlay)
    {
        if (overlay is null || overlay.LayerLines.Length < 2 || overlay.Width <= 0 || overlay.Height <= 0)
            return;

        const float spacing = 1f;
        float fontSize = ComputeFontSize(font, contentArea, spacing);
        MeasureGrid(font, contentArea, out float cellWidth, out float lineHeight);
        if (cellWidth < 1f || lineHeight < 1f)
            return;

        var canvas = new Rectangle(
            contentArea.X + overlay.Column * cellWidth,
            contentArea.Y + overlay.Row * lineHeight,
            overlay.Width * cellWidth,
            overlay.Height * lineHeight);
        Raylib.DrawRectangleRec(canvas, Background);

        byte previousAlpha = _glyphAlpha;
        int active = Math.Clamp(overlay.ActiveLayer, 0, overlay.LayerLines.Length - 1);
        DrawEditorLayerPass(font, overlay, canvas, fontSize, spacing, lineHeight, 0, active - 1, active);
        DrawEditorLayerPass(font, overlay, canvas, fontSize, spacing, lineHeight, active, active, active);
        DrawEditorLayerPass(font, overlay, canvas, fontSize, spacing, lineHeight, active + 1, overlay.LayerLines.Length - 1, active);
        _glyphAlpha = previousAlpha;

        if (overlay.CursorColumn >= 0 && overlay.CursorRow >= 0
            && overlay.CursorColumn < overlay.Width && overlay.CursorRow < overlay.Height)
        {
            string cursor = string.IsNullOrEmpty(overlay.CursorGlyph) ? "·" : overlay.CursorGlyph;
            DrawLine(
                font,
                "\x1b[38;5;214m" + cursor + "\x1b[0m",
                new Vector2(canvas.X + overlay.CursorColumn * cellWidth, canvas.Y + overlay.CursorRow * lineHeight),
                fontSize,
                spacing,
                canvas);
        }

    }

    private static void DrawEditorLayerPass(
        Font font,
        Tav.EditorLayerOverlay overlay,
        Rectangle canvas,
        float fontSize,
        float spacing,
        float lineHeight,
        int first,
        int last,
        int active)
    {
        for (int layer = first; layer <= last; layer++)
        {
            if (layer < 0 || layer >= overlay.LayerLines.Length)
                continue;

            int distance = Math.Abs(layer - active);
            _glyphAlpha = layer == active
                ? (byte)255
                : (byte)Math.Clamp(118 - distance * 28, 46, 118);

            string[] lines = overlay.LayerLines[layer];
            int rows = Math.Min(overlay.Height, lines.Length);
            for (int row = 0; row < rows; row++)
            {
                DrawLine(
                    font,
                    lines[row],
                    new Vector2(canvas.X, canvas.Y + row * lineHeight),
                    fontSize,
                    spacing,
                    canvas);
            }
        }
    }

    /// <summary>Draws the editor layer stack as cards with thumbnails. Dragging highlights the landing card.</summary>
    public static void DrawEditorLayerPanel(Font font, Rectangle contentArea, Tav.EditorLayerPanel? panel)
    {
        if (panel is null || panel.Width <= 0 || panel.Height <= 0 || panel.Cards.Length == 0)
            return;

        MeasureGrid(font, contentArea, out float cellWidth, out float lineHeight);
        if (cellWidth < 1f || lineHeight < 1f)
            return;

        float left = contentArea.X + panel.Column * cellWidth;
        float top = contentArea.Y + panel.Row * lineHeight;
        float width = panel.Width * cellWidth;
        float height = panel.Height * lineHeight;
        var frame = new Rectangle(left - 2f, top - 2f, width + 4f, height + 4f);
        Raylib.DrawRectangleRec(frame, new Color((byte)28, (byte)28, (byte)28, (byte)255));
        Raylib.DrawRectangleLinesEx(frame, 2f, new Color((byte)190, (byte)190, (byte)190, (byte)230));

        int cardRows = Math.Max(1, panel.CardRows);
        float cardHeight = cardRows * lineHeight;
        int visible = Math.Max(1, panel.Height / cardRows);
        int first = Math.Clamp(panel.Scroll, 0, Math.Max(0, panel.Cards.Length - 1));
        int last = Math.Min(panel.Cards.Length, first + visible);
        for (int index = first; index < last; index++)
        {
            float y = top + (index - first) * cardHeight;
            DrawLayerCard(font, panel, index, left, y, width, cardHeight, lifted: false);
        }

        if (panel.DragFrom >= 0 && panel.DragFrom < panel.Cards.Length && panel.DragTo >= first && panel.DragTo < last)
        {
            float y = top + (panel.DragTo - first) * cardHeight;
            var line = new Color((byte)214, (byte)170, (byte)60, (byte)255);
            Raylib.DrawRectangleRec(new Rectangle(left + 2f, y + 1f, width - 4f, 3f), line);
            DrawLayerCard(font, panel, panel.DragFrom, left + 8f, y + 4f, width - 10f, cardHeight - 4f, lifted: true);
        }
    }

    private static void DrawLayerCard(
        Font font,
        Tav.EditorLayerPanel panel,
        int index,
        float left,
        float top,
        float width,
        float height,
        bool lifted)
    {
        Tav.LayerPanelCard card = panel.Cards[index];
        bool active = index == panel.Active;
        bool landing = panel.DragFrom >= 0 && index == panel.DragTo;
        bool ghost = !lifted && index == panel.DragFrom;
        var fill = active
            ? new Color((byte)48, (byte)40, (byte)24, (byte)255)
            : new Color((byte)36, (byte)36, (byte)36, (byte)255);
        if (ghost)
            fill = new Color((byte)24, (byte)24, (byte)24, (byte)255);

        var rect = new Rectangle(left + 2f, top + 2f, width - 4f, height - 4f);
        Raylib.DrawRectangleRec(rect, fill);
        var border = landing || lifted || active
            ? new Color((byte)214, (byte)170, (byte)60, (byte)255)
            : new Color((byte)110, (byte)110, (byte)110, (byte)220);
        Raylib.DrawRectangleLinesEx(rect, lifted || landing ? 2f : 1f, border);

        string name = string.IsNullOrEmpty(card.Name) ? (index + 1).ToString() : card.Name;
        float size = MathF.Min(12f, MathF.Max(9f, rect.Height - 8f));
        Vector2 measured = Raylib.MeasureTextEx(font, name, size, 1f);
        float nameWidth = MathF.Min(measured.X + 4f, rect.Width * 0.42f);
        var thumb = new Rectangle(
            rect.X + 3f,
            rect.Y + 3f,
            MathF.Max(8f, rect.Width - nameWidth - 8f),
            MathF.Max(4f, rect.Height - 6f));
        DrawLayerThumb(card, thumb, ghost ? (byte)90 : (byte)255);

        var ink = active || landing
            ? new Color((byte)214, (byte)170, (byte)60, ghost ? (byte)120 : (byte)255)
            : new Color((byte)200, (byte)200, (byte)200, ghost ? (byte)120 : (byte)255);
        Raylib.DrawTextEx(
            font,
            name,
            new Vector2(rect.X + rect.Width - nameWidth, rect.Y + MathF.Max(1f, (rect.Height - measured.Y) * 0.5f)),
            size,
            1f,
            ink);
    }

    private static void DrawLayerThumb(Tav.LayerPanelCard card, Rectangle thumb, byte alpha)
    {
        if (card.ThumbWidth <= 0 || card.ThumbHeight <= 0 || card.Pixels.Length < card.ThumbWidth * card.ThumbHeight)
            return;

        float px = thumb.Width / card.ThumbWidth;
        float py = thumb.Height / card.ThumbHeight;
        for (int y = 0; y < card.ThumbHeight; y++)
        {
            for (int x = 0; x < card.ThumbWidth; x++)
            {
                int rgb = card.Pixels[y * card.ThumbWidth + x];
                if (rgb == 0)
                    continue;

                Raylib.DrawRectangleRec(
                    new Rectangle(thumb.X + x * px, thumb.Y + y * py, MathF.Max(1f, px), MathF.Max(1f, py)),
                    new Color((byte)((rgb >> 16) & 255), (byte)((rgb >> 8) & 255), (byte)(rgb & 255), alpha));
            }
        }
    }

    /// <summary>Draws a border and cell grid around the ANSI editor canvas.</summary>
    public static void DrawEditorCanvasOverlay(Font font, Rectangle contentArea, Tav.EditorCanvasOverlay? canvas)
    {
        if (canvas is null || canvas.Width <= 0 || canvas.Height <= 0)
            return;

        MeasureGrid(font, contentArea, out float cellWidth, out float lineHeight);
        if (cellWidth < 1f || lineHeight < 1f)
            return;

        float left = contentArea.X + canvas.Column * cellWidth;
        float top = contentArea.Y + canvas.Row * lineHeight;
        float width = canvas.Width * cellWidth;
        float height = canvas.Height * lineHeight;
        var grid = new Color((byte)90, (byte)90, (byte)90, (byte)110);
        var border = new Color((byte)190, (byte)190, (byte)190, (byte)230);

        for (int column = 1; column < canvas.Width; column++)
        {
            float x = left + column * cellWidth;
            Raylib.DrawLineEx(new Vector2(x, top), new Vector2(x, top + height), 1f, grid);
        }

        for (int row = 1; row < canvas.Height; row++)
        {
            float y = top + row * lineHeight;
            Raylib.DrawLineEx(new Vector2(left, y), new Vector2(left + width, y), 1f, grid);
        }

        Raylib.DrawRectangleLinesEx(new Rectangle(left - 2f, top - 2f, width + 4f, height + 4f), 2f, border);
    }

    /// <summary>Draws a translucent cell rectangle over the current frame. Glyphs underneath stay visible.</summary>
    public static void DrawSelectionOverlay(Font font, Rectangle contentArea, Tav.SelectionOverlay? selection)
    {
        if (selection is null || selection.Width <= 0 || selection.Height <= 0)
            return;

        MeasureGrid(font, contentArea, out float cellWidth, out float lineHeight);
        if (cellWidth < 1f || lineHeight < 1f)
            return;

        var rect = new Rectangle(
            contentArea.X + selection.Column * cellWidth,
            contentArea.Y + selection.Row * lineHeight,
            selection.Width * cellWidth,
            selection.Height * lineHeight);
        Raylib.DrawRectangleRec(rect, new Color((byte)214, (byte)170, (byte)60, (byte)55));
        Raylib.DrawRectangleLinesEx(rect, 1f, new Color((byte)214, (byte)170, (byte)60, (byte)220));
    }

    /// <summary>Cell size of the fixed reference grid, matching <see cref="DrawScreen"/>.</summary>
    public static void MeasureGrid(Font font, Rectangle contentArea, out float cellWidth, out float lineHeight)
    {
        const float spacing = 1f;
        float fontSize = ComputeFontSize(font, contentArea, spacing);
        lineHeight = Raylib.MeasureTextEx(font, "Mg", fontSize, spacing).Y;
        if (lineHeight < 1f)
            lineHeight = fontSize * 1.15f;
        cellWidth = MeasureGlyphWidth(font, "M", fontSize, spacing);
    }

    private static float ComputeFontSize(Font font, Rectangle area, float spacing)
    {
        for (float size = 22f; size >= 9f; size -= 0.5f)
        {
            float lineH = Raylib.MeasureTextEx(font, "Mg", size, spacing).Y;
            if (lineH < 1f)
                lineH = size * 1.15f;

            if ((int)Math.Floor(area.Height / lineH) < ReferenceRows)
                continue;

            float rowW = MeasureGlyphWidth(font, "M", size, spacing) * ReferenceColumns;
            if (rowW <= area.Width)
                return size;
        }

        return 9f;
    }

    private static float MeasureCellHeight(Font font, float fontSize, float spacing)
    {
        float h = Raylib.MeasureTextEx(font, "Mg", fontSize, spacing).Y;
        if (h < 1f)
            h = fontSize * 1.15f;
        return h;
    }

    private static float MeasureGlyphWidth(Font font, string glyph, float fontSize, float spacing) =>
        Raylib.MeasureTextEx(font, glyph, fontSize, spacing).X;

    /// <summary>
    /// Anonymous Pro has no smiley, padlock, intersection, or union, so those marks are drawn by hand and must still advance one cell.
    /// A missing glyph would measure as nothing and pull the rest of the line left.
    /// </summary>
    private static float GlyphAdvance(Font font, int ch, string glyph, float fontSize, float spacing)
    {
        if (ch is SmileyCodepoint or LockCodepoint or UpTriangleCodepoint or DownTriangleCodepoint
            or IntersectionCodepoint or UnionCodepoint
            or RiseDiagonalCodepoint or FallDiagonalCodepoint
            || ShadeLevel(ch) > 0 || IsHalfBlock(ch) || Cp437Bitmap(ch) is not null)
            return MeasureGlyphWidth(font, "M", fontSize, spacing);

        return MeasureGlyphWidth(font, glyph, fontSize, spacing);
    }

    /// <summary>
    /// IBM VGA 8×16 CP437 smiley (code 1), the round outline with two eyes and a curved mouth.
    /// Anonymous Pro has no such glyph, so the bitmap is stamped into the cell.
    /// </summary>
    private static void DrawSmiley(float x, float y, float cellW, float fontSize, Color color, Rectangle clip)
    {
        // IBM VGA 8×16 CP437 smiley (code 1). MSB is the leftmost pixel.
        ReadOnlySpan<byte> rows =
        [
            0x00, 0x00,
            0x7E, 0x81, 0xA5, 0x81, 0x81, 0xBD,
            0x99, 0x81, 0x81, 0x7E,
            0x00, 0x00, 0x00, 0x00,
        ];
        DrawBitmap(rows, x, y, cellW, fontSize, color, clip);
    }

    /// <summary>Anonymous Pro has no ▲ or ▼, so the triangles are stamped into the cell.</summary>
    private static void DrawTriangleGlyph(bool pointUp, float x, float y, float cellW, float fontSize, Color color, Rectangle clip)
    {
        ReadOnlySpan<byte> up =
        [
            0x00, 0x00, 0x00,
            0x18, 0x18, 0x3C, 0x3C, 0x7E, 0x7E, 0xFF, 0xFF,
            0x00, 0x00, 0x00, 0x00, 0x00,
        ];
        ReadOnlySpan<byte> down =
        [
            0x00, 0x00, 0x00,
            0xFF, 0xFF, 0x7E, 0x7E, 0x3C, 0x3C, 0x18, 0x18,
            0x00, 0x00, 0x00, 0x00, 0x00,
        ];
        DrawBitmap(pointUp ? up : down, x, y, cellW, fontSize, color, clip);
    }

    /// <summary>Anonymous Pro has no ∩ or ∪, so the set marks are stamped into the cell.</summary>
    private static void DrawSetGlyph(bool intersection, float x, float y, float cellW, float fontSize, Color color, Rectangle clip)
    {
        ReadOnlySpan<byte> cap =
        [
            0x00, 0x00, 0x00,
            0x3C, 0x42, 0x42, 0x42, 0x42, 0x42, 0x42, 0x42,
            0x00, 0x00, 0x00, 0x00, 0x00,
        ];
        ReadOnlySpan<byte> cup =
        [
            0x00, 0x00, 0x00,
            0x42, 0x42, 0x42, 0x42, 0x42, 0x42, 0x42, 0x3C,
            0x00, 0x00, 0x00, 0x00, 0x00,
        ];
        DrawBitmap(intersection ? cap : cup, x, y, cellW, fontSize, color, clip);
    }

    /// <summary>CP437 marks Anonymous Pro does not contain. Null when the font can draw the glyph.</summary>
    private static byte[]? Cp437Bitmap(int ch) => ch switch
    {
        0x263B => [0x00, 0x00, 0x7E, 0xFF, 0xDB, 0xFF, 0xFF, 0xC3, 0xE7, 0xFF, 0x7E, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2665 => [0x00, 0x00, 0x6C, 0xFE, 0xFE, 0xFE, 0x7C, 0x38, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2666 => [0x00, 0x00, 0x10, 0x38, 0x7C, 0xFE, 0x7C, 0x38, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2663 => [0x00, 0x00, 0x10, 0x38, 0x38, 0xD6, 0xFE, 0xD6, 0x10, 0x38, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2660 => [0x00, 0x00, 0x10, 0x38, 0x7C, 0xFE, 0xFE, 0x7C, 0x10, 0x38, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x25D8 => [0x00, 0x00, 0xFF, 0xFF, 0xE7, 0xC3, 0xC3, 0xE7, 0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x25CB => [0x00, 0x00, 0x3C, 0x42, 0x81, 0x81, 0x81, 0x81, 0x42, 0x3C, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x25D9 => [0x00, 0x00, 0xFF, 0xC3, 0xBD, 0xBD, 0xBD, 0xBD, 0xC3, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2642 => [0x00, 0x0E, 0x06, 0x0A, 0x10, 0x38, 0x44, 0x44, 0x44, 0x38, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2640 => [0x00, 0x00, 0x38, 0x44, 0x44, 0x44, 0x38, 0x10, 0x7C, 0x10, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x266A => [0x00, 0x00, 0x18, 0x14, 0x12, 0x10, 0x10, 0x10, 0x70, 0x60, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x266B => [0x00, 0x00, 0x3E, 0x22, 0x22, 0x22, 0x22, 0x22, 0xE6, 0xC6, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x263C => [0x00, 0x10, 0x54, 0x38, 0x92, 0x7C, 0x92, 0x38, 0x54, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x25BA => [0x00, 0x00, 0x40, 0x60, 0x70, 0x78, 0x7C, 0x78, 0x70, 0x60, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x25C4 => [0x00, 0x00, 0x02, 0x06, 0x0E, 0x1E, 0x3E, 0x1E, 0x0E, 0x06, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2195 => [0x00, 0x10, 0x38, 0x54, 0x10, 0x10, 0x10, 0x54, 0x38, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x203C => [0x00, 0x00, 0x66, 0x66, 0x66, 0x66, 0x66, 0x00, 0x66, 0x66, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x25AC => [0x00, 0x00, 0x00, 0x00, 0x00, 0xFE, 0xFE, 0xFE, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x21A8 => [0x00, 0x10, 0x38, 0x54, 0x10, 0x10, 0x10, 0x54, 0x38, 0x10, 0x7C, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2191 => [0x00, 0x10, 0x38, 0x54, 0x10, 0x10, 0x10, 0x10, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2193 => [0x00, 0x10, 0x10, 0x10, 0x10, 0x10, 0x54, 0x38, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2192 => [0x00, 0x00, 0x00, 0x08, 0x0C, 0xFE, 0x0C, 0x08, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2190 => [0x00, 0x00, 0x00, 0x10, 0x30, 0x7F, 0x30, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x221F => [0x00, 0x00, 0x40, 0x40, 0x40, 0x40, 0x40, 0x7E, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2194 => [0x00, 0x00, 0x00, 0x24, 0x66, 0xFF, 0x66, 0x24, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2302 => [0x00, 0x00, 0x10, 0x38, 0x6C, 0xC6, 0x82, 0x82, 0xFE, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x20A7 => [0x00, 0x00, 0x78, 0x44, 0x44, 0x78, 0x40, 0x4E, 0x54, 0x4E, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2310 => [0x00, 0x00, 0x00, 0x00, 0x7E, 0x40, 0x40, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2261 => [0x00, 0x00, 0x00, 0x7E, 0x00, 0x7E, 0x00, 0x7E, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x2320 => [0x00, 0x0C, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x00, 0x00],
        0x2321 => [0x00, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x60, 0x00, 0x00],
        0x2219 => [0x00, 0x00, 0x00, 0x00, 0x00, 0x18, 0x18, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x207F => [0x00, 0x00, 0x58, 0x64, 0x44, 0x44, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        0x25A0 => [0x00, 0x00, 0x00, 0x7E, 0x7E, 0x7E, 0x7E, 0x7E, 0x7E, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00],
        _ => null,
    };

    private static ReadOnlySpan<byte> LockBitmap =>
    [
        0x00, 0x00,
        0x18, 0x24, 0x24,
        0x7E, 0x7E,
        0x66, 0x66, 0x66,
        0x7E,
        0x00, 0x00, 0x00, 0x00, 0x00,
    ];

    /// <summary>Shackle, body, and keyhole. Anonymous Pro has no padlock, so the bitmap is stamped into the cell.</summary>
    private static void DrawLock(float x, float y, float cellW, float fontSize, Color color, Rectangle clip)
    {
        DrawBitmap(LockBitmap, x, y, cellW, fontSize, color, clip);
    }

    /// <summary>Padlock drawn beside a locked exit arrow, at a size that matches the arrow.</summary>
    private static void DrawLockIcon(float cx, float cy, float height, Color color, Rectangle clip)
    {
        ReadOnlySpan<byte> rows = LockBitmap;
        const int glyphW = 8;
        float pixel = Math.Max(1f, height / rows.Length);
        float markW = glyphW * pixel;
        float markH = rows.Length * pixel;
        float left = MathF.Round(cx - markW * 0.5f);
        float top = MathF.Round(cy - markH * 0.5f);
        Color outline = Background;
        outline.A = color.A;
        float outlinePixel = pixel + 1f;
        float outlineLeft = MathF.Round(cx - glyphW * outlinePixel * 0.5f);
        float outlineTop = MathF.Round(cy - rows.Length * outlinePixel * 0.5f);
        DrawLockPixels(rows, outlineLeft, outlineTop, outlinePixel, outline, clip);
        DrawLockPixels(rows, left, top, pixel, color, clip);
    }

    private static void DrawLockPixels(
        ReadOnlySpan<byte> rows,
        float left,
        float top,
        float pixel,
        Color color,
        Rectangle clip)
    {
        const int glyphW = 8;
        for (int r = 0; r < rows.Length; r++)
        {
            byte bits = rows[r];
            for (int c = 0; c < glyphW; c++)
            {
                if ((bits & (1 << (7 - c))) == 0)
                    continue;

                var rect = new Rectangle(left + c * pixel, top + r * pixel, pixel, pixel);
                if (rect.X + rect.Width <= clip.X || rect.X >= clip.X + clip.Width)
                    continue;
                if (rect.Y + rect.Height <= clip.Y || rect.Y >= clip.Y + clip.Height)
                    continue;

                Raylib.DrawRectangleRec(rect, color);
            }
        }
    }

    private static void DrawBitmap(
        ReadOnlySpan<byte> rows,
        float x,
        float y,
        float cellW,
        float fontSize,
        Color color,
        Rectangle clip)
    {
        if (cellW < 1f || x + cellW <= clip.X || x >= clip.X + clip.Width)
            return;

        const int glyphW = 8;
        int pixel = Math.Max(1, (int)Math.Min(cellW / glyphW, fontSize / rows.Length));
        float markW = glyphW * pixel;
        float markH = rows.Length * pixel;
        float left = MathF.Round(x + (cellW - markW) / 2f);
        float top = MathF.Round(y + (fontSize - markH) / 2f);
        for (int r = 0; r < rows.Length; r++)
        {
            byte bits = rows[r];
            for (int c = 0; c < glyphW; c++)
            {
                if ((bits & (1 << (7 - c))) == 0)
                    continue;

                var rect = new Rectangle(left + c * pixel, top + r * pixel, pixel, pixel);
                if (rect.X + rect.Width <= clip.X || rect.X >= clip.X + clip.Width)
                    continue;
                if (rect.Y + rect.Height <= clip.Y || rect.Y >= clip.Y + clip.Height)
                    continue;

                Raylib.DrawRectangleRec(rect, color);
            }
        }
    }

    private static readonly Color HealthBarInk = new((byte)16, (byte)14, (byte)12, (byte)255);

    /// <summary>Fill level of a block glyph the font does not contain. 4 is the solid block.</summary>
    private static int ShadeLevel(int ch) => ch switch
    {
        LightShadeCodepoint => 1,
        MediumShadeCodepoint => 2,
        DarkShadeCodepoint => 3,
        FullBlockCodepoint => 4,
        _ => 0,
    };

    /// <summary>Draw a room-picture plane. Shade blocks are left for the character extrusion pass.</summary>
    private static void DrawRoomPicturePlane(
        Font font,
        string[] plane,
        float originX,
        float originY,
        float fontSize,
        float spacing,
        float step,
        Rectangle clip)
    {
        for (int i = 0; i < plane.Length; i++)
            DrawLine(font, plane[i], new Vector2(originX, originY + i * step), fontSize, spacing, clip, pictureCubes: true);
    }

    /// <summary>How a room-picture cube is projected: rest cabinet, orbit, or tilted floor.</summary>
    private struct PictureCubeView
    {
        public bool Orbit { get; init; }
        public bool Floor { get; init; }
        public float PivotX { get; init; }
        public float PivotY { get; init; }
        public float LayerZ { get; init; }
        public float ViewLeft { get; init; }
        public float ViewTop { get; init; }
        public float ViewW { get; init; }
        public float ViewH { get; init; }
    }

    /// <summary>Each shade or full block keeps its character shape and is extruded in depth.</summary>
    private static void DrawPictureCubes3D(
        Font font,
        string[] plane,
        float originX,
        float originY,
        float fontSize,
        float spacing,
        float step,
        Rectangle clip,
        PictureCubeView view)
    {
        if (plane.Length == 0)
            return;

        float cellW = MeasureGlyphWidth(font, "M", fontSize, spacing);
        var glyphs = new List<int[]>();
        var colors = new List<Color[]>();
        var advances = new List<float[]>();
        for (int row = 0; row < plane.Length; row++)
        {
            ReadPictureRow(plane[row], glyphs, colors);
            bool titleArt = plane[row].Contains(Tav.AdventureLayout.TitleArtMark, StringComparison.Ordinal);
            var rowAdvance = new float[glyphs[row].Length];
            for (int col = 0; col < glyphs[row].Length; col++)
            {
                int ch = glyphs[row][col];
                rowAdvance[col] = titleArt && IsTitleArtGlyph(ch)
                    ? cellW
                    : GlyphAdvance(font, ch, char.ConvertFromUtf32(ch), fontSize, spacing);
            }

            advances.Add(rowAdvance);
        }

        var titleArts = new bool[glyphs.Count];
        for (int row = 0; row < plane.Length; row++)
            titleArts[row] = plane[row].Contains(Tav.AdventureLayout.TitleArtMark, StringComparison.Ordinal);

        var extruded = new List<ExtrudedPictureGlyph>();
        for (int row = 0; row < glyphs.Count; row++)
        {
            float y = originY + row * step;
            float x = originX;
            for (int col = 0; col < glyphs[row].Length; col++)
            {
                int ch = glyphs[row][col];
                float glyphW = advances[row][col];
                if (IsExtrudedPictureGlyph(ch))
                {
                    int above = row > 0 && col < glyphs[row - 1].Length ? glyphs[row - 1][col] : 0;
                    int below = row + 1 < glyphs.Count && col < glyphs[row + 1].Length ? glyphs[row + 1][col] : 0;
                    int left = col > 0 ? glyphs[row][col - 1] : 0;
                    int right = col + 1 < glyphs[row].Length ? glyphs[row][col + 1] : 0;
                    float depth = -(y + step);
                    if (view.Orbit)
                    {
                        depth = -ProjectCubeCorner(
                            x + glyphW * 0.5f,
                            y + step * 0.5f,
                            view.LayerZ + glyphW * 0.5f,
                            view).Z;
                    }

                    extruded.Add(new ExtrudedPictureGlyph
                    {
                        X = x,
                        Y = y,
                        Width = glyphW,
                        Height = step,
                        Char = ch,
                        Color = colors[row][col],
                        Above = above,
                        Below = below,
                        Left = left,
                        Right = right,
                        TitleArt = titleArts[row],
                        AboveTitleArt = row > 0 && titleArts[row - 1],
                        BelowTitleArt = row + 1 < titleArts.Length && titleArts[row + 1],
                        Depth = depth,
                    });
                }

                x += glyphW;
            }
        }

        // Far characters first. Orbit uses projected depth so a turned picture still stacks correctly.
        extruded.Sort(static (a, b) => viewSort(a, b));
        foreach (ExtrudedPictureGlyph glyph in extruded)
        {
            DrawExtrudedCharacter(
                font,
                glyph.X,
                glyph.Y,
                glyph.Width,
                glyph.Height,
                fontSize,
                spacing,
                glyph.Char,
                glyph.Color,
                glyph.Above,
                glyph.Below,
                glyph.Left,
                glyph.Right,
                glyph.TitleArt,
                glyph.AboveTitleArt,
                glyph.BelowTitleArt,
                clip,
                view);
        }

        static int viewSort(ExtrudedPictureGlyph a, ExtrudedPictureGlyph b) => a.Depth.CompareTo(b.Depth);
    }

    private struct ExtrudedPictureGlyph
    {
        public float X { get; init; }
        public float Y { get; init; }
        public float Width { get; init; }
        public float Height { get; init; }
        public int Char { get; init; }
        public Color Color { get; init; }
        public int Above { get; init; }
        public int Below { get; init; }
        public int Left { get; init; }
        public int Right { get; init; }
        public bool TitleArt { get; init; }
        public bool AboveTitleArt { get; init; }
        public bool BelowTitleArt { get; init; }
        public float Depth { get; init; }
    }

    private static bool IsExtrudedPictureGlyph(int ch) =>
        ch > ' ' && !char.IsControl((char)Math.Min(ch, char.MaxValue));

    private static readonly Dictionary<long, PictureGlyphMask> PictureGlyphMasks = new();

    private struct PictureGlyphMask
    {
        public bool[,] Occupied { get; init; }
        public int Cols { get; init; }
        public int Rows { get; init; }
        public int PadRows { get; init; }
    }

    /// <summary>Extrude one picture character. Depth matches the cell width.</summary>
    private static void DrawExtrudedCharacter(
        Font font,
        float x,
        float y,
        float cellW,
        float cellH,
        float fontSize,
        float spacing,
        int ch,
        Color color,
        int above,
        int below,
        int left,
        int right,
        bool titleArt,
        bool aboveTitleArt,
        bool belowTitleArt,
        Rectangle clip,
        PictureCubeView view)
    {
        float depth = MathF.Max(2f, cellW);
        int pixel = Math.Max(1, (int)MathF.Round(MathF.Min(cellW, cellH) / 8f));
        int cols = Math.Max(1, (int)MathF.Ceiling(cellW / pixel));
        int rows = Math.Max(1, (int)MathF.Ceiling(cellH / pixel));
        Color topColor = LiftColor(color, 0.36f);
        Color sideColor = LiftColor(color, -0.38f);
        Color liftedColor = view.Floor ? LiftColor(color, 0.18f) : LiftColor(color, -0.22f);
        PictureGlyphMask selfMask = PictureGlyphMaskFor(font, ch, cellW, cellH, fontSize, spacing, titleArt, cols, rows, pixel, clip);

        bool Occupied(int glyph, int col, int row, int glyphCols, int glyphRows, bool glyphTitleArt)
        {
            if (!IsExtrudedPictureGlyph(glyph))
                return false;

            int level = ShadeLevel(glyph);
            if (level >= 4)
                return true;
            if (level > 0)
                return ShadePixel(level, col, row);
            if (glyph == UpperHalfBlockCodepoint)
                return row < glyphRows / 2;
            if (glyph == LowerHalfBlockCodepoint)
                return row >= glyphRows / 2;
            if (glyph == LeftHalfBlockCodepoint)
                return col < glyphCols / 2;
            if (IsHalfBlock(glyph))
                return col >= glyphCols / 2;

            PictureGlyphMask mask = glyph == ch && glyphTitleArt == titleArt
                ? selfMask
                : PictureGlyphMaskFor(font, glyph, cellW, cellH, fontSize, spacing, glyphTitleArt, glyphCols, glyphRows, pixel, clip);
            int maskRow = row + mask.PadRows;
            if (col < 0 || col >= mask.Cols || maskRow < 0 || maskRow >= mask.Occupied.GetLength(0))
                return false;

            return mask.Occupied[maskRow, col];
        }

        bool Filled(int col, int row)
        {
            if (row < 0)
            {
                if (row >= -selfMask.PadRows)
                    return Occupied(ch, Math.Clamp(col, 0, cols - 1), row, cols, rows, titleArt);
                return Occupied(above, Math.Clamp(col, 0, cols - 1), rows + row, cols, rows, aboveTitleArt);
            }

            if (row >= rows)
                return Occupied(below, Math.Clamp(col, 0, cols - 1), row - rows, cols, rows, belowTitleArt);
            if (col < 0)
                return Occupied(left, cols - 1, Math.Clamp(row, 0, rows - 1), cols, rows, titleArt);
            if (col >= cols)
                return Occupied(right, 0, Math.Clamp(row, 0, rows - 1), cols, rows, titleArt);

            return Occupied(ch, col, row, cols, rows, titleArt);
        }

        for (int row = rows - 1; row >= -selfMask.PadRows; row--)
        {
            for (int col = 0; col < cols; col++)
            {
                if (!Filled(col, row))
                    continue;

                float px = x + col * pixel;
                float py = y + row * pixel;
                float pw = MathF.Min(pixel, x + cellW - px);
                float ph = MathF.Min(pixel, y + cellH - py);
                if (pw <= 0f || ph <= 0f)
                    continue;

                float front = view.LayerZ;
                float back = view.LayerZ + depth;
                if (view.Orbit)
                {
                    DrawExtrudedQuad(
                        px, py, back,
                        px, py + ph, back,
                        px + pw, py + ph, back,
                        px + pw, py, back,
                        liftedColor,
                        clip,
                        view);
                }

                if (!Filled(col, row - 1))
                {
                    DrawExtrudedQuad(
                        px, py, front,
                        px, py, back,
                        px + pw, py, back,
                        px + pw, py, front,
                        topColor,
                        clip,
                        view);
                }

                if (!Filled(col + 1, row))
                {
                    DrawExtrudedQuad(
                        px + pw, py, front,
                        px + pw, py, back,
                        px + pw, py + ph, back,
                        px + pw, py + ph, front,
                        sideColor,
                        clip,
                        view);
                }

                if (!Filled(col - 1, row))
                {
                    DrawExtrudedQuad(
                        px, py, front,
                        px, py + ph, front,
                        px, py + ph, back,
                        px, py, back,
                        sideColor,
                        clip,
                        view);
                }

                if (!Filled(col, row + 1))
                {
                    DrawExtrudedQuad(
                        px, py + ph, front,
                        px + pw, py + ph, front,
                        px + pw, py + ph, back,
                        px, py + ph, back,
                        sideColor,
                        clip,
                        view);
                }

                DrawExtrudedQuad(
                    px, py, front,
                    px + pw, py, front,
                    px + pw, py + ph, front,
                    px, py + ph, front,
                    color,
                    clip,
                    view);

                if (view.Floor && !view.Orbit)
                {
                    DrawExtrudedQuad(
                        px, py, back,
                        px + pw, py, back,
                        px + pw, py + ph, back,
                        px, py + ph, back,
                        liftedColor,
                        clip,
                        view);
                }
            }
        }
    }

    private static PictureGlyphMask PictureGlyphMaskFor(
        Font font,
        int ch,
        float cellW,
        float cellH,
        float fontSize,
        float spacing,
        bool titleArt,
        int cols,
        int rows,
        int pixel,
        Rectangle pictureClip)
    {
        int texW = Math.Max(1, (int)MathF.Ceiling(cellW));
        int texH = Math.Max(1, (int)MathF.Ceiling(cellH));
        int pad = titleArt && ch == '|' ? texH : 0;
        long key = ((long)ch << 32)
            ^ ((long)texW << 20)
            ^ ((long)texH << 8)
            ^ (titleArt ? 1L : 0L)
            ^ ((long)pixel << 40);
        if (PictureGlyphMasks.TryGetValue(key, out PictureGlyphMask cached))
            return cached;

        int padRows = pad > 0 ? Math.Max(1, (int)MathF.Ceiling(pad / (float)pixel)) : 0;
        var occupied = new bool[rows + padRows, cols];
        Rlgl.DrawRenderBatchActive();
        Raylib.EndScissorMode();
        FramebufferState caller = FramebufferState.Save();
        RenderTexture2D target = Raylib.LoadRenderTexture(texW, texH + pad);
        caller.Restore();
        if (Raylib.IsRenderTextureReady(target))
        {
            FramebufferState previous = FramebufferState.Save();
            Raylib.BeginTextureMode(target);
            Raylib.ClearBackground(new Color((byte)0, (byte)0, (byte)0, (byte)0));
            var maskClip = new Rectangle(0, 0, texW, texH + pad);
            DrawPictureGlyphMask(
                font,
                ch,
                0f,
                pad,
                cellW,
                fontSize,
                spacing,
                titleArt,
                maskClip);
            Raylib.EndTextureMode();
            previous.Restore();

            Image image = Raylib.LoadImageFromTexture(target.Texture);
            Raylib.ImageFlipVertical(ref image);
            for (int row = -padRows; row < rows; row++)
            {
                for (int col = 0; col < cols; col++)
                {
                    int x0 = Math.Clamp(col * pixel, 0, texW - 1);
                    int y0 = Math.Clamp(pad + row * pixel, 0, texH + pad - 1);
                    int x1 = Math.Clamp(x0 + pixel, 1, texW);
                    int y1 = Math.Clamp(y0 + pixel, 1, texH + pad);
                    bool filled = false;
                    for (int y = y0; y < y1 && !filled; y++)
                    {
                        for (int x = x0; x < x1; x++)
                        {
                            if (Raylib.GetImageColor(image, x, y).A > 32)
                            {
                                filled = true;
                                break;
                            }
                        }
                    }

                    occupied[row + padRows, col] = filled;
                }
            }

            Raylib.UnloadImage(image);
            Raylib.UnloadRenderTexture(target);
            previous.Restore();
        }

        BeginPictureScissor(pictureClip);

        var mask = new PictureGlyphMask
        {
            Occupied = occupied,
            Cols = cols,
            Rows = rows,
            PadRows = padRows,
        };
        PictureGlyphMasks[key] = mask;
        return mask;
    }

    /// <summary>Draw one room-picture glyph the same way the flat picture pass would.</summary>
    private static void DrawPictureGlyphMask(
        Font font,
        int ch,
        float drawX,
        float drawY,
        float cellW,
        float fontSize,
        float spacing,
        bool titleArt,
        Rectangle clip)
    {
        Color color = new((byte)255, (byte)255, (byte)255, (byte)255);
        string glyph = char.ConvertFromUtf32(ch);
        if (titleArt && ch == '│')
        {
            float lineH = MeasureCellHeight(font, fontSize, spacing);
            float thickness = MathF.Max(1f, MathF.Round(cellW / 8f));
            float left = MathF.Round(drawX);
            float right = MathF.Round(drawX + cellW);
            float top = MathF.Round(drawY);
            float bottom = MathF.Round(drawY + lineH);
            float stemX = left + MathF.Floor((right - left - thickness) / 2f);
            float ruleY = TitleArtRuleY(top, bottom, thickness);
            FillClipped(stemX, top, thickness, ruleY + thickness - top, color, clip);
            return;
        }

        if (IsRoomBorder(ch))
        {
            DrawRoomBorder(font, ch, drawX, drawY, cellW, fontSize, spacing, 0f, color, null, 0, clip);
            return;
        }

        if (titleArt && IsTitleArtGlyph(ch))
        {
            DrawTitleArtGlyph(font, glyph, 0, glyph.Length, ch, drawX, drawY, cellW, fontSize, spacing, color, clip);
            return;
        }

        if (ch == SmileyCodepoint)
            DrawSmiley(drawX, drawY, cellW, fontSize, color, clip);
        else if (ch == LockCodepoint)
            DrawLock(drawX, drawY, cellW, fontSize, color, clip);
        else if (ch == UpTriangleCodepoint)
            DrawTriangleGlyph(true, drawX, drawY, cellW, fontSize, color, clip);
        else if (ch == DownTriangleCodepoint)
            DrawTriangleGlyph(false, drawX, drawY, cellW, fontSize, color, clip);
        else if (ch == IntersectionCodepoint)
            DrawSetGlyph(true, drawX, drawY, cellW, fontSize, color, clip);
        else if (ch == UnionCodepoint)
            DrawSetGlyph(false, drawX, drawY, cellW, fontSize, color, clip);
        else if (ch == RiseDiagonalCodepoint)
            DrawCellDiagonal(font, true, drawX, drawY, cellW, fontSize, spacing, color, clip);
        else if (ch == FallDiagonalCodepoint)
            DrawCellDiagonal(font, false, drawX, drawY, cellW, fontSize, spacing, color, clip);
        else if (Cp437Bitmap(ch) is byte[] cp437)
            DrawBitmap(cp437, drawX, drawY, cellW, fontSize, color, clip);
        else
            Raylib.DrawTextEx(font, glyph, new Vector2(drawX, drawY), fontSize, spacing, color);
    }

    private static void DrawExtrudedQuad(
        float x0,
        float y0,
        float z0,
        float x1,
        float y1,
        float z1,
        float x2,
        float y2,
        float z2,
        float x3,
        float y3,
        float z3,
        Color color,
        Rectangle clip,
        PictureCubeView view)
    {
        Vector3 a = ProjectCubeCorner(x0, y0, z0, view);
        Vector3 b = ProjectCubeCorner(x1, y1, z1, view);
        Vector3 c = ProjectCubeCorner(x2, y2, z2, view);
        Vector3 d = ProjectCubeCorner(x3, y3, z3, view);
        float cross = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (cross <= 0f)
            return;

        DrawSolidQuad(
            new Vector2(a.X, a.Y),
            new Vector2(b.X, b.Y),
            new Vector2(c.X, c.Y),
            new Vector2(d.X, d.Y),
            color,
            clip);
    }

    private static Vector3 ProjectCubeCorner(float x, float y, float z, PictureCubeView view)
    {
        if (view.Floor && view.Orbit)
            return ProjectFloorOrbitCorner(x, y, z, view);

        if (view.Floor)
            return ProjectFloorCubeCorner(x, y, z, view);

        if (view.Orbit)
            return ProjectOrbitPoint3(x, y, z, view.PivotX, view.PivotY);

        // Rest view keeps the front on the character grid and shows the top and side.
        float localZ = z - view.LayerZ;
        return new Vector3(x + localZ, y - localZ, localZ);
    }

    private static Vector3 ProjectFloorCubeCorner(float x, float y, float z, PictureCubeView view)
    {
        if (view.ViewW < 1f || view.ViewH < 1f)
            return new Vector3(x, y, z);

        float srcU = (x - view.ViewLeft) / view.ViewW;
        float srcV = (y - view.ViewTop) / view.ViewH;
        MapTiltPoint(srcU, srcV, out float screenU, out float screenV, out float persp);
        float screenX = view.ViewLeft + screenU * view.ViewW;
        float screenY = view.ViewTop + screenV * view.ViewH;
        float height = (z - view.LayerZ) * persp;
        return new Vector3(screenX, screenY - height, height);
    }

    /// <summary>Turn a floor picture in its own space, then lay the result on the tilted ground.</summary>
    private static Vector3 ProjectFloorOrbitCorner(float x, float y, float z, PictureCubeView view)
    {
        if (view.ViewW < 1f || view.ViewH < 1f)
            return new Vector3(x, y, z);

        float localX = x - view.PivotX;
        float localZ = view.PivotY - y;
        float localY = z - view.LayerZ;
        float cosY = MathF.Cos(_pictureYaw);
        float sinY = MathF.Sin(_pictureYaw);
        float x1 = localX * cosY + localZ * sinY;
        float z1 = -localX * sinY + localZ * cosY;
        float cosP = MathF.Cos(_picturePitch);
        float sinP = MathF.Sin(_picturePitch);
        float y2 = localY * cosP - z1 * sinP;
        float z2 = localY * sinP + z1 * cosP;
        float pictureX = view.PivotX + x1;
        float pictureY = view.PivotY - z2;
        float srcU = (pictureX - view.ViewLeft) / view.ViewW;
        float srcV = (pictureY - view.ViewTop) / view.ViewH;
        MapTiltPoint(srcU, srcV, out float screenU, out float screenV, out float persp);
        float screenX = view.ViewLeft + screenU * view.ViewW;
        float screenY = view.ViewTop + screenV * view.ViewH;
        float height = y2 * persp;
        return new Vector3(screenX, screenY - height, z2);
    }

    private static Vector3 ProjectOrbitPoint3(float x, float y, float z, float pivotX, float pivotY)
    {
        float lx = x - pivotX;
        float ly = y - pivotY;
        float cosY = MathF.Cos(_pictureYaw);
        float sinY = MathF.Sin(_pictureYaw);
        float x1 = lx * cosY + z * sinY;
        float z1 = -lx * sinY + z * cosY;
        float cosP = MathF.Cos(_picturePitch);
        float sinP = MathF.Sin(_picturePitch);
        float y2 = ly * cosP - z1 * sinP;
        float z2 = ly * sinP + z1 * cosP;
        float rest = PictureOrbitFocal / (PictureOrbitFocal + z);
        float persp = PictureOrbitFocal / MathF.Max(8f, PictureOrbitFocal + z2);
        float rel = persp / rest;
        return new Vector3(pivotX + x1 * rel, pivotY + y2 * rel, z2);
    }

    private static void ReadPictureRow(string line, List<int[]> glyphRows, List<Color[]> colorRows)
    {
        var rowGlyphs = new List<int>();
        var rowColors = new List<Color>();
        Color fg = DefaultFg;
        bool dim = false;
        int fadeMilli = 1000;
        int i = 0;
        while (i < line.Length)
        {
            if (TryConsumeCsi(line, ref i, out char final, out ReadOnlySpan<char> paramSpan))
            {
                if (final == 'm')
                    ApplySgr(paramSpan, ref fg, ref dim, ref fadeMilli);
                continue;
            }

            int ch = char.ConvertToUtf32(line, i);
            int adv = char.IsSurrogatePair(line, i) ? 2 : 1;
            Color drawColor = FadeTowardBackground(dim ? DimColor(fg) : fg, fadeMilli);
            if (_glyphAlpha < 255)
                drawColor.A = (byte)(drawColor.A * _glyphAlpha / 255);
            rowGlyphs.Add(ch);
            rowColors.Add(drawColor);
            i += adv;
        }

        glyphRows.Add(rowGlyphs.ToArray());
        colorRows.Add(rowColors.ToArray());
    }

    private static Color LiftColor(Color color, float amount)
    {
        if (amount >= 0f)
        {
            return new Color(
                (byte)Math.Clamp((int)MathF.Round(color.R + (255 - color.R) * amount), 0, 255),
                (byte)Math.Clamp((int)MathF.Round(color.G + (255 - color.G) * amount), 0, 255),
                (byte)Math.Clamp((int)MathF.Round(color.B + (255 - color.B) * amount), 0, 255),
                color.A);
        }

        float keep = 1f + amount;
        return new Color(
            (byte)Math.Clamp((int)MathF.Round(color.R * keep), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(color.G * keep), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(color.B * keep), 0, 255),
            color.A);
    }

    private static void DrawSolidQuad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color, Rectangle clip)
    {
        float minX = MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X));
        float maxX = MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X));
        float minY = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
        float maxY = MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y));
        if (maxX <= clip.X || minX >= clip.X + clip.Width || maxY <= clip.Y || minY >= clip.Y + clip.Height)
            return;

        FillConvexQuad(a, b, c, d, color, clip);
    }

    private static void FillConvexQuad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color, Rectangle clip)
    {
        float minY = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
        float maxY = MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y));
        int y0 = (int)MathF.Floor(MathF.Max(minY, clip.Y));
        int y1 = (int)MathF.Ceiling(MathF.Min(maxY, clip.Y + clip.Height));
        Span<Vector2> p = [a, b, c, d];
        for (int y = y0; y < y1; y++)
        {
            float scan = y + 0.5f;
            float left = float.PositiveInfinity;
            float right = float.NegativeInfinity;
            for (int i = 0; i < 4; i++)
            {
                Vector2 s = p[i];
                Vector2 e = p[(i + 1) % 4];
                if ((s.Y <= scan && e.Y > scan) || (e.Y <= scan && s.Y > scan))
                {
                    float t = (scan - s.Y) / (e.Y - s.Y);
                    float x = s.X + (e.X - s.X) * t;
                    left = MathF.Min(left, x);
                    right = MathF.Max(right, x);
                }
            }

            if (right > left)
                FillClipped(left, y, right - left, 1f, color, clip);
        }
    }

    /// <summary>Anonymous Pro has no shade glyphs, so the fill is stamped as a dither in the cell.</summary>
    private static void DrawShadeBlock(float x, float y, float w, float h, int level, Color color, Rectangle clip)
    {
        if (level >= 4)
        {
            DrawFullBlock(x, y, w, h, color, clip);
            return;
        }

        int step = Math.Max(1, (int)MathF.Round(Math.Min(w, h) / 8f));
        int cols = Math.Max(1, (int)MathF.Ceiling(w / step));
        int rows = Math.Max(1, (int)MathF.Ceiling(h / step));
        for (int row = 0; row < rows; row++)
        {
            for (int col = 0; col < cols; col++)
            {
                if (!ShadePixel(level, col, row))
                    continue;

                float px = x + col * step;
                float py = y + row * step;
                DrawFullBlock(px, py, Math.Min(step, x + w - px), Math.Min(step, y + h - py), color, clip);
            }
        }
    }

    /// <summary>Anonymous Pro has no half blocks, so each one fills half the cell.</summary>
    private static bool IsHalfBlock(int ch) =>
        ch is UpperHalfBlockCodepoint or LowerHalfBlockCodepoint or LeftHalfBlockCodepoint or RightHalfBlockCodepoint;

    private static void DrawHalfBlock(int ch, float x, float y, float w, float h, Color color, Rectangle clip)
    {
        if (ch == UpperHalfBlockCodepoint)
            DrawFullBlock(x, y, w, h / 2f, color, clip);
        else if (ch == LowerHalfBlockCodepoint)
            DrawFullBlock(x, y + h / 2f, w, h - h / 2f, color, clip);
        else if (ch == LeftHalfBlockCodepoint)
            DrawFullBlock(x, y, w / 2f, h, color, clip);
        else
            DrawFullBlock(x + w / 2f, y, w - w / 2f, h, color, clip);
    }

    private static bool ShadePixel(int level, int col, int row)
    {
        int cell = (col & 1) + ((row & 1) << 1);
        return level switch
        {
            1 => cell == 0,
            2 => ((col + row) & 1) == 0,
            3 => cell != 3,
            _ => true,
        };
    }

    private static void DrawFullBlock(float x, float y, float w, float h, Color color, Rectangle clip)
    {
        FillClipped(x, y, w, h, color, clip);
    }

    /// <summary>True when another pinned-bar glyph follows, ignoring the color change between the filled and empty parts.</summary>
    private static bool PinnedHealthBarContinues(string line, int index)
    {
        bool barOn = true;
        int i = index;
        while (i < line.Length)
        {
            if (TryConsumeCsi(line, ref i, out char final, out ReadOnlySpan<char> param))
            {
                if (final == 'm' && (param.Length == 0 || param.SequenceEqual("0".AsSpan())))
                    barOn = false;
                else if (final == 'm' && param.SequenceEqual("220".AsSpan()))
                    barOn = true;
                continue;
            }

            if (!barOn)
                return false;

            int ch = char.ConvertToUtf32(line, i);
            return !IsRoomBorder(ch);
        }

        return false;
    }

    /// <summary>Width of the frame glyph that closes a pinned health bar, so the bar can paint that column.</summary>
    private static float TrailingBorderAdvance(string line, int index, Font font, float fontSize, float spacing)
    {
        int i = index;
        while (i < line.Length)
        {
            if (TryConsumeCsi(line, ref i, out _, out _))
                continue;

            int ch = char.ConvertToUtf32(line, i);
            if (!IsRoomBorder(ch))
                return 0f;

            int adv = char.IsSurrogatePair(line, i) ? 2 : 1;
            return GlyphAdvance(font, ch, line.Substring(i, adv), fontSize, spacing);
        }

        return 0f;
    }

    /// <summary>Where a centered frame stem faces the inside of the card.</summary>
    private static float BorderStemInner(float borderW, bool fromLeft)
    {
        float thickness = MathF.Max(1f, MathF.Round(borderW / 8f));
        float stemLeft = MathF.Floor((borderW - thickness) / 2f);
        return fromLeft ? stemLeft + thickness : stemLeft;
    }

    private static void DrawLine(
        Font font,
        string line,
        Vector2 origin,
        float fontSize,
        float spacing,
        Rectangle clip,
        float barHeight = 0f,
        bool pictureCubes = false)
    {
        float x = origin.X;
        float y = origin.Y;
        Color fg = DefaultFg;
        bool dim = false;
        int fadeMilli = 1000;
        float labelDx = 0f;
        float labelDy = 0f;
        int labelLeft = 0;
        bool healthBar = false;
        float healthBarLift = 0f;
        bool pinHealthBarRow = false;
        bool healthBarRun = false;
        bool hasPinnedCardLeft = false;
        float pinnedCardLeft = 0f;
        float pinnedBorderW = 0f;
        bool splitHall = false;
        Color splitFrom = default;
        int hallJoint = 0;
        int stairKind = 0;
        bool titleArt = line.Contains(Tav.AdventureLayout.TitleArtMark, StringComparison.Ordinal);
        int i = 0;
        while (i < line.Length)
        {
            if (TryConsumeCsi(line, ref i, out char final, out ReadOnlySpan<char> paramSpan))
            {
                if (final == 'm' && TryBeginLabelCenter(paramSpan, font, line, i, fontSize, spacing, out float dx, out float dy, out int nameLen))
                {
                    labelDx = dx;
                    labelDy = dy;
                    labelLeft = nameLen;
                    continue;
                }

                if (final == 'm' && paramSpan.SequenceEqual("211".AsSpan()))
                {
                    labelLeft = 0;
                    continue;
                }

                if (final == 'm' && paramSpan.SequenceEqual("220".AsSpan()))
                {
                    healthBar = true;
                    continue;
                }

                if (final == 'm' && paramSpan.SequenceEqual("225".AsSpan()))
                {
                    float lineH = MeasureCellHeight(font, fontSize, spacing);
                    float cellW = MeasureGlyphWidth(font, "M", fontSize, spacing);
                    float thickness = MathF.Max(1f, MathF.Round(cellW / 8f));
                    healthBarLift = MathF.Max(0f, (lineH - thickness) * 0.5f);
                    pinHealthBarRow = true;
                    continue;
                }

                if (final == 'm' && paramSpan.SequenceEqual("218".AsSpan()))
                {
                    splitHall = true;
                    splitFrom = fg;
                    continue;
                }

                if (final == 'm' && paramSpan.StartsWith("219;".AsSpan()) && paramSpan.Length >= 5
                    && paramSpan[4] is >= '1' and <= '4')
                {
                    hallJoint = paramSpan[4] - '0';
                    continue;
                }

                if (final == 'm' && paramSpan.SequenceEqual("222".AsSpan()))
                {
                    stairKind = 1;
                    continue;
                }

                if (final == 'm' && paramSpan.SequenceEqual("223".AsSpan()))
                {
                    stairKind = 2;
                    continue;
                }

                if (final == 'm' && paramSpan.SequenceEqual("224".AsSpan()))
                {
                    stairKind = 3;
                    continue;
                }

                if (final == 'm')
                {
                    if (paramSpan.Length == 0 || paramSpan.SequenceEqual("0".AsSpan()))
                    {
                        hallJoint = 0;
                        healthBar = false;
                        healthBarLift = 0f;
                        stairKind = 0;
                    }
                    ApplySgr(paramSpan, ref fg, ref dim, ref fadeMilli);
                }

                continue;
            }

            int ch = char.ConvertToUtf32(line, i);
            int adv = char.IsSurrogatePair(line, i) ? 2 : 1;
            string glyph = line.Substring(i, adv);
            Color drawColor = FadeTowardBackground(dim ? DimColor(fg) : fg, fadeMilli);
            if (_glyphAlpha < 255)
                drawColor.A = (byte)(drawColor.A * _glyphAlpha / 255);
            float glyphWidth = GlyphAdvance(font, ch, glyph, fontSize, spacing);
            if (titleArt && IsTitleArtGlyph(ch))
                glyphWidth = MeasureGlyphWidth(font, "M", fontSize, spacing);
            float drawX = x + (labelLeft > 0 ? labelDx : 0f);
            float drawY = y + (labelLeft > 0 ? labelDy : 0f);
            if (pinHealthBarRow && IsRoomBorder(ch) && !healthBarRun)
            {
                pinnedCardLeft = drawX;
                pinnedBorderW = glyphWidth;
                hasPinnedCardLeft = true;
            }

            if (pictureCubes && IsExtrudedPictureGlyph(ch))
            {
                // The extrusion pass owns these cells. Drawing the font glyph here leaves a missing-character box.
                if (labelLeft > 0)
                    labelLeft--;
                splitHall = false;
                if (hallJoint is 3 or 4)
                    hallJoint = 0;
                x += glyphWidth;
                i += adv;
                continue;
            }

            if (stairKind != 0)
            {
                DrawStair(font, stairKind, drawX, drawY, glyphWidth, fontSize, spacing, drawColor, clip);
                stairKind = 0;
            }
            else if (titleArt && ch == '│' && (line.Contains('/') || line.Contains('\\')))
            {
                // The threshold is an underscore stroke above the bottom of the row. Stop the jamb on that stroke.
                float lineH = MeasureCellHeight(font, fontSize, spacing);
                float thickness = MathF.Max(1f, MathF.Round(glyphWidth / 8f));
                float left = MathF.Round(drawX);
                float right = MathF.Round(drawX + glyphWidth);
                float top = MathF.Round(drawY);
                float bottom = MathF.Round(drawY + lineH);
                float stemX = left + MathF.Floor((right - left - thickness) / 2f);
                float ruleY = TitleArtRuleY(top, bottom, thickness);
                FillClipped(stemX, top, thickness, ruleY + thickness - top, drawColor, clip);
            }
            else if (IsRoomBorder(ch))
            {
                bool split = splitHall && ch is '│' or '─';
                Color start = split
                    ? FadeTowardBackground(dim ? DimColor(splitFrom) : splitFrom, fadeMilli)
                    : drawColor;
                DrawRoomBorder(
                    font,
                    ch,
                    drawX,
                    drawY,
                    glyphWidth,
                    fontSize,
                    spacing,
                    barHeight,
                    start,
                    split ? drawColor : null,
                    hallJoint,
                    clip);
                splitHall = false;
                // Joints 3 and 4 stay up for the next border. The screen buffer does not
                // repeat an SGR that the wall just used, so the hall dash in that same color
                // would otherwise sit on the centered stem, one pixel off the door.
            }
            else if (healthBar || (ch == FullBlockCodepoint && !pictureCubes))
            {
                float lineH = MeasureCellHeight(font, fontSize, spacing);
                bool pinned = healthBar && pinHealthBarRow;
                float lift = pinned ? healthBarLift : 0f;
                float barTop = drawY - lift;
                float blockH = lineH + lift;
                if (titleArt && !healthBar)
                    blockH += 1f;
                float blockLeft = drawX;
                float blockW = glyphWidth;
                if (pinned)
                {
                    int after = i + adv;
                    if (!healthBarRun)
                    {
                        float left = hasPinnedCardLeft
                            ? pinnedCardLeft + BorderStemInner(pinnedBorderW, fromLeft: true)
                            : drawX;
                        blockLeft = left;
                        blockW = drawX + glyphWidth - left;
                        healthBarRun = true;
                    }

                    if (!PinnedHealthBarContinues(line, after))
                        blockW += BorderStemInner(TrailingBorderAdvance(line, after, font, fontSize, spacing), fromLeft: false);
                }

                DrawFullBlock(blockLeft, barTop, blockW, blockH, drawColor, clip);
                if (healthBar && ch != FullBlockCodepoint
                    && blockLeft <= clip.X + clip.Width && blockLeft + blockW >= clip.X)
                {
                    float textY = drawY - lift * 0.5f;
                    Raylib.DrawTextEx(font, glyph, new Vector2(drawX, textY), fontSize, spacing, HealthBarInk);
                }
            }
            else if (!pictureCubes && ShadeLevel(ch) is >= 1 and <= 3)
            {
                float lineH = MeasureCellHeight(font, fontSize, spacing);
                // Title rows meet the next row. A dither that stops on the last pixel otherwise opens a gap under the battlements.
                if (titleArt)
                    lineH += 1f;
                DrawShadeBlock(drawX, drawY, glyphWidth, lineH, ShadeLevel(ch), drawColor, clip);
            }
            else if (!pictureCubes && IsHalfBlock(ch))
            {
                float lineH = MeasureCellHeight(font, fontSize, spacing);
                DrawHalfBlock(ch, drawX, drawY, glyphWidth, lineH, drawColor, clip);
            }
            else if (titleArt && IsTitleArtGlyph(ch))
            {
                DrawTitleArtGlyph(
                    font,
                    line,
                    i,
                    adv,
                    ch,
                    drawX,
                    drawY,
                    glyphWidth,
                    fontSize,
                    spacing,
                    drawColor,
                    clip);
            }
            else if (ch == SmileyCodepoint)
                DrawSmiley(drawX, drawY, glyphWidth, fontSize, drawColor, clip);
            else if (ch == LockCodepoint)
                DrawLock(drawX, drawY, glyphWidth, fontSize, drawColor, clip);
            else if (ch == UpTriangleCodepoint)
                DrawTriangleGlyph(true, drawX, drawY, glyphWidth, fontSize, drawColor, clip);
            else if (ch == DownTriangleCodepoint)
                DrawTriangleGlyph(false, drawX, drawY, glyphWidth, fontSize, drawColor, clip);
            else if (ch == IntersectionCodepoint)
                DrawSetGlyph(true, drawX, drawY, glyphWidth, fontSize, drawColor, clip);
            else if (ch == UnionCodepoint)
                DrawSetGlyph(false, drawX, drawY, glyphWidth, fontSize, drawColor, clip);
            else if (ch == RiseDiagonalCodepoint)
                DrawCellDiagonal(font, true, drawX, drawY, glyphWidth, fontSize, spacing, drawColor, clip);
            else if (ch == FallDiagonalCodepoint)
                DrawCellDiagonal(font, false, drawX, drawY, glyphWidth, fontSize, spacing, drawColor, clip);
            else if (Cp437Bitmap(ch) is byte[] cp437)
                DrawBitmap(cp437, drawX, drawY, glyphWidth, fontSize, drawColor, clip);
            else if (drawX <= clip.X + clip.Width && drawX + glyphWidth >= clip.X
                     && drawY <= clip.Y + clip.Height && drawY + fontSize >= clip.Y)
                Raylib.DrawTextEx(font, glyph, new Vector2(drawX, drawY), fontSize, spacing, drawColor);

            if (labelLeft > 0)
                labelLeft--;

            splitHall = false;
            if (!IsRoomBorder(ch) && hallJoint is 3 or 4)
                hallJoint = 0;
            x += glyphWidth;
            i += adv;
        }
    }

    /// <summary>
    /// A solid staircase, high on the left and descending to the right.
    /// Kind 3 fits in one cell. Kinds 1 and 2 are the same flight across the doorway:
    /// kind 1 starts at this cell, kind 2 is the cell one column right and one row down.
    /// </summary>
    private static void DrawStair(
        Font font,
        int kind,
        float drawX,
        float drawY,
        float cellW,
        float fontSize,
        float spacing,
        Color color,
        Rectangle clip)
    {
        float lineH = MeasureCellHeight(font, fontSize, spacing);
        float left = MathF.Round(drawX);
        float top = MathF.Round(drawY);
        float w = MathF.Max(1f, MathF.Round(cellW));
        float h = MathF.Max(1f, MathF.Round(lineH));
        if (kind == 3)
        {
            DrawSolidStairs(left, top, w, h, 3, color, clip);
            return;
        }

        float originX = kind == 2 ? left - w : left;
        float originY = kind == 2 ? top - h : top;
        DrawSolidStairs(originX, originY, w * 2f, h * 2f, 4, color, clip);
    }

    /// <summary>Filled steps. Each lower tread sticks further right, with a gap so the steps stay separate.</summary>
    private static void DrawSolidStairs(
        float left,
        float top,
        float flightW,
        float flightH,
        int steps,
        Color color,
        Rectangle clip)
    {
        if (steps < 1 || flightW <= 0f || flightH <= 0f)
            return;

        for (int s = 0; s < steps; s++)
        {
            float y0 = top + MathF.Floor(flightH * s / steps);
            float y1 = top + MathF.Floor(flightH * (s + 1) / steps);
            float x1 = left + MathF.Floor(flightW * (s + 1) / steps);
            float treadH = Math.Max(1f, y1 - y0 - 1f);
            FillClipped(left, y0, Math.Max(1f, x1 - left), treadH, color, clip);
        }
    }

    /// <summary>Light box edges of a room. Drawn as strokes so a hallway continues the door jamb instead of the font's stem.</summary>
    private static bool IsRoomBorder(int ch) =>
        ch is '─' or '│' or '┌' or '┐' or '└' or '┘';

    /// <summary>ASCII strokes in the title art. Portraits keep the font glyphs.</summary>
    private static bool IsTitleArtGlyph(int ch) =>
        ch is '|' or '_' or '/' or '\\';

    /// <summary>
    /// Title-art strokes share the room-wall thickness and meet the shade cells beside them.
    /// The font glyphs sit inside the cell and leave gaps around the towers and the base.
    /// </summary>
    private static void DrawTitleArtGlyph(
        Font font,
        string line,
        int index,
        int adv,
        int ch,
        float drawX,
        float drawY,
        float cellW,
        float fontSize,
        float spacing,
        Color color,
        Rectangle clip)
    {
        float lineH = MeasureCellHeight(font, fontSize, spacing);
        float thickness = MathF.Max(1f, MathF.Round(cellW / 8f));
        float left = MathF.Round(drawX);
        float right = MathF.Round(drawX + cellW);
        float top = MathF.Round(drawY);
        float bottom = MathF.Round(drawY + lineH);
        if (right <= left)
            right = left + thickness;
        if (bottom <= top)
            bottom = top + thickness;

        if (ch == '|')
        {
            int prev = TitleArtNeighbor(line, index, -1);
            int next = TitleArtNeighbor(line, index + adv, 1);
            float stemX = left + MathF.Floor((right - left - thickness) / 2f);
            if (next != 0 && next != ' ' && (prev == 0 || prev == ' '))
                stemX = right - thickness;
            else if (prev != 0 && prev != ' ' && (next == 0 || next == ' '))
                stemX = left;

            // The battlement row has no wall glyph. Carry this stroke up so the tower sides frame the merlons.
            FillClipped(stemX, top - lineH, thickness, lineH + (bottom - top) + 1f, color, clip);
            return;
        }

        float ruleY = TitleArtRuleY(top, bottom, thickness);
        if (ch == '_')
        {
            int prev = TitleArtNeighbor(line, index, -1);
            int next = TitleArtNeighbor(line, index + adv, 1);
            float x0 = left - 1f;
            float x1 = right + 1f;
            // A door jamb is a centered stem. Reach its middle so the sill and the threshold meet the frame.
            if (prev is '│' or '|')
                x0 = left - cellW / 2f;
            if (next is '│' or '|')
                x1 = right + cellW / 2f;
            FillClipped(x0, ruleY, x1 - x0, thickness, color, clip);
            return;
        }

        if (ch == '/')
        {
            DrawTitleDiagonal(left, bottom - thickness, right, ruleY, thickness, color, clip);
            return;
        }

        if (ch == '\\')
            DrawTitleDiagonal(left, ruleY, right, bottom - thickness, thickness, color, clip);
    }

    /// <summary>Underscore strokes sit low in the cell, where the base and the battlement notches meet.</summary>
    private static float TitleArtRuleY(float top, float bottom, float thickness) =>
        MathF.Max(top, bottom - thickness - MathF.Max(1f, MathF.Round((bottom - top) * 0.18f)));

    /// <summary>Next drawn glyph from <paramref name="index"/>, skipping color codes. 0 means the line ended.</summary>
    private static int TitleArtNeighbor(string line, int index, int direction)
    {
        if (direction >= 0)
        {
            int i = index;
            while (i < line.Length)
            {
                if (TryConsumeCsi(line, ref i, out _, out _))
                    continue;

                return char.ConvertToUtf32(line, i);
            }

            return 0;
        }

        int last = 0;
        int at = 0;
        while (at < index && at < line.Length)
        {
            if (TryConsumeCsi(line, ref at, out _, out _))
                continue;

            last = char.ConvertToUtf32(line, at);
            at += char.IsSurrogatePair(line, at) ? 2 : 1;
        }

        return last;
    }

    /// <summary>Full-cell diagonal for a turned wall or roof. ╱ rises, ╲ falls.</summary>
    private static void DrawCellDiagonal(
        Font font,
        bool rise,
        float drawX,
        float drawY,
        float cellW,
        float fontSize,
        float spacing,
        Color color,
        Rectangle clip)
    {
        float lineH = MeasureCellHeight(font, fontSize, spacing);
        float thickness = MathF.Max(1f, MathF.Round(cellW / 8f));
        float left = MathF.Round(drawX);
        float right = MathF.Round(drawX + cellW);
        float top = MathF.Round(drawY);
        float bottom = MathF.Round(drawY + lineH);
        if (rise)
            DrawTitleDiagonal(left, bottom, right, top, thickness, color, clip);
        else
            DrawTitleDiagonal(left, top, right, bottom, thickness, color, clip);
    }

    private static void DrawTitleDiagonal(
        float x0,
        float y0,
        float x1,
        float y1,
        float thickness,
        Color color,
        Rectangle clip)
    {
        float dx = x1 - x0;
        float dy = y1 - y0;
        int steps = Math.Max(1, (int)MathF.Ceiling(MathF.Max(MathF.Abs(dx), MathF.Abs(dy))));
        for (int s = 0; s <= steps; s++)
        {
            float t = s / (float)steps;
            float x = x0 + dx * t;
            float y = y0 + dy * t;
            FillClipped(x - thickness / 2f, y - thickness / 2f, thickness, thickness, color, clip);
        }
    }

    /// <summary>
    /// Room walls and the corridor between them share one pixel-snapped stem.
    /// Anonymous Pro draws that stem a pixel left of the cell center, which jogged the hallway.
    /// A vertical bar splits top then bottom when <paramref name="second"/> is set; a horizontal bar splits left then right.
    /// </summary>
    private static void DrawRoomBorder(
        Font font,
        int ch,
        float drawX,
        float drawY,
        float cellW,
        float fontSize,
        float spacing,
        float barHeight,
        Color first,
        Color? second,
        int hallJoint,
        Rectangle clip)
    {
        float lineH = MeasureCellHeight(font, fontSize, spacing);
        float slotH = barHeight > 0f ? barHeight : lineH;
        float thickness = MathF.Max(1f, MathF.Round(cellW / 8f));
        float left = MathF.Round(drawX);
        float right = MathF.Round(drawX + cellW);
        float top = MathF.Round(drawY);
        float bottom = MathF.Round(drawY + slotH);
        if (right <= left)
            right = left + thickness;
        if (bottom <= top)
            bottom = top + thickness;

        float stemX = left + MathF.Floor((right - left - thickness) / 2f);
        float stemY = top + MathF.Floor((bottom - top - thickness) / 2f);
        float span = Math.Max(0f, bottom - top - thickness);
        if (hallJoint == 1)
            stemY = top;
        else if (hallJoint == 2)
            stemY = top + span;
        // Two inner rows. The jambs are two columns apart, the same mouth as a north/south door.
        else if (hallJoint == 3)
            stemY = top + Math.Clamp(MathF.Round(lineH - cellW), 0f, span);
        else if (hallJoint == 4)
            stemY = top + Math.Clamp(MathF.Round(cellW), 0f, span);

        if (ch == '│')
        {
            float y0 = top;
            float h = bottom - top;
            // A full-row corridor is one column long. A half-row corridor also covers the wall
            // stroke on each side: a shorter overlap rounds away while the row is sliding.
            if (second is not null && barHeight > 0f)
            {
                y0 = top - thickness;
                h = (bottom - top) + 2f * thickness;
            }
            else if (second is not null)
            {
                h = MathF.Max(thickness, cellW);
                y0 = MathF.Round(top + (bottom - top - h) / 2f);
            }
            else
            {
                // Meet the stroke on the next row. Rounding the row top and bottom can otherwise leave a one-pixel break.
                h += 1f;
            }

            FillStem(stemX, y0, thickness, h, first, second, verticalSplit: true, clip);
            return;
        }

        if (ch == '─')
        {
            FillStem(left, stemY, right - left, thickness, first, second, verticalSplit: false, clip);
            return;
        }

        bool north = ch is '└' or '┘';
        bool south = ch is '┌' or '┐';
        bool west = ch is '┐' or '┘';
        bool east = ch is '┌' or '└';
        if (north)
            FillStem(stemX, top, thickness, stemY + thickness - top, first, null, verticalSplit: false, clip);
        if (south)
            FillStem(stemX, stemY, thickness, bottom - stemY, first, null, verticalSplit: false, clip);
        if (west)
            FillStem(left, stemY, stemX + thickness - left, thickness, first, null, verticalSplit: false, clip);
        if (east)
            FillStem(stemX, stemY, right - stemX, thickness, first, null, verticalSplit: false, clip);
    }

    /// <summary>One stroke. When <paramref name="second"/> is set, the stroke changes color at its midpoint.</summary>
    private static void FillStem(
        float x,
        float y,
        float w,
        float h,
        Color first,
        Color? second,
        bool verticalSplit,
        Rectangle clip)
    {
        if (w <= 0f || h <= 0f)
            return;

        if (second is not Color other)
        {
            FillClipped(x, y, w, h, first, clip);
            return;
        }

        if (verticalSplit)
        {
            float mid = y + MathF.Floor(h / 2f);
            FillClipped(x, y, w, mid - y, first, clip);
            FillClipped(x, mid, w, y + h - mid, other, clip);
            return;
        }

        float midX = x + MathF.Floor(w / 2f);
        FillClipped(x, y, midX - x, h, first, clip);
        FillClipped(midX, y, x + w - midX, h, other, clip);
    }

    private static void FillClipped(float x, float y, float w, float h, Color color, Rectangle clip)
    {
        if (w <= 0f || h <= 0f)
            return;

        float x0 = MathF.Max(x, clip.X);
        float y0 = MathF.Max(y, clip.Y);
        float x1 = MathF.Min(x + w, clip.X + clip.Width);
        float y1 = MathF.Min(y + h, clip.Y + clip.Height);
        if (x1 <= x0 || y1 <= y0)
            return;

        Raylib.DrawRectangleRec(new Rectangle(x0, y0, x1 - x0, y1 - y0), color);
    }

    /// <summary>
    /// Room names are marked <c>CSI 210 ; leftPad ; inner ; dyMilli ; nameLen m</c> … <c>CSI 211 m</c>.
    /// The cells stay put; the glyphs shift so the ink sits in the middle of the inner box.
    /// </summary>
    private static bool TryBeginLabelCenter(
        ReadOnlySpan<char> param,
        Font font,
        string line,
        int index,
        float fontSize,
        float spacing,
        out float dx,
        out float dy,
        out int nameLen)
    {
        dx = 0f;
        dy = 0f;
        nameLen = 0;
        if (!param.StartsWith("210;".AsSpan()))
            return false;

        Span<int> parts = stackalloc int[4];
        int n = 0;
        int start = 4;
        for (int k = 4; k <= param.Length && n < 4; k++)
        {
            if (k != param.Length && param[k] != ';')
                continue;

            if (!int.TryParse(param[start..k], NumberStyles.Integer, CultureInfo.InvariantCulture, out parts[n]))
                return false;

            n++;
            start = k + 1;
        }

        if (n != 4)
            return false;

        int leftPad = parts[0];
        int inner = parts[1];
        int dyMilli = parts[2];
        nameLen = parts[3];
        if (nameLen <= 0 || inner <= 0)
            return false;

        float cellW = MeasureGlyphWidth(font, "M", fontSize, spacing);
        float lineH = MeasureCellHeight(font, fontSize, spacing);
        float desired = (inner * 0.5f - leftPad) * cellW;
        dx = desired - nameLen * cellW * 0.5f;
        if (TryMeasureLabelInk(font, line, index, nameLen, fontSize, spacing, cellW, out float inkCenter))
            dx = desired - inkCenter;

        dy = dyMilli / 1000f * lineH;
        return true;
    }

    private static bool TryMeasureLabelInk(
        Font font,
        string line,
        int index,
        int nameLen,
        float fontSize,
        float spacing,
        float cellW,
        out float inkCenter)
    {
        inkCenter = 0f;
        if (font.BaseSize <= 0)
            return false;

        float scale = fontSize / font.BaseSize;
        float pen = 0f;
        float minLeft = float.MaxValue;
        float maxRight = float.MinValue;
        bool any = false;
        int seen = 0;
        int i = index;
        while (seen < nameLen && i < line.Length)
        {
            if (line[i] == '\x1b')
                return false;

            int ch = char.ConvertToUtf32(line, i);
            int adv = char.IsSurrogatePair(line, i) ? 2 : 1;
            float glyphWidth = GlyphAdvance(font, ch, line.Substring(i, adv), fontSize, spacing);
            if (ch != ' ')
            {
                GlyphInfo info = Raylib.GetGlyphInfo(font, ch);
                Rectangle rec = Raylib.GetGlyphAtlasRec(font, ch);
                if (rec.Width > 0f)
                {
                    float left = pen + info.OffsetX * scale;
                    float right = left + rec.Width * scale;
                    if (left < minLeft)
                        minLeft = left;
                    if (right > maxRight)
                        maxRight = right;
                    any = true;
                }
            }

            pen += glyphWidth;
            i += adv;
            seen++;
        }

        if (!any || seen != nameLen || i + 6 > line.Length || !line.AsSpan(i, 6).SequenceEqual("\x1b[211m".AsSpan()))
            return false;

        float inkSpan = maxRight - minLeft;
        float advanceSpan = nameLen * cellW;
        if (inkSpan < cellW * 0.4f || inkSpan > advanceSpan + cellW)
            return false;

        inkCenter = (minLeft + maxRight) * 0.5f;
        return true;
    }

    /// <summary><paramref name="fadeMilli"/> 1000 is the color itself; lower mixes it into the background.</summary>
    private static Color FadeTowardBackground(Color c, int fadeMilli)
    {
        if (fadeMilli >= 1000)
            return c;

        float t = Math.Clamp(fadeMilli, 0, 1000) / 1000f;
        return new Color(
            (byte)(Background.R + (c.R - Background.R) * t),
            (byte)(Background.G + (c.G - Background.G) * t),
            (byte)(Background.B + (c.B - Background.B) * t),
            c.A);
    }

    private static Color DimColor(Color c) =>
        new(
            (byte)(c.R * 0.55f),
            (byte)(c.G * 0.55f),
            (byte)(c.B * 0.55f),
            c.A);

    private static bool TryConsumeCsi(string s, ref int i, out char final, out ReadOnlySpan<char> paramSpan)
    {
        final = '\0';
        paramSpan = ReadOnlySpan<char>.Empty;
        if (i >= s.Length || s[i] != '\x1b' || i + 1 >= s.Length || s[i + 1] != '[')
            return false;

        int j = i + 2;
        while (j < s.Length)
        {
            char c = s[j];
            if (c >= 0x40 && c <= 0x7E)
            {
                final = c;
                paramSpan = s.AsSpan(i + 2, j - (i + 2));
                i = j + 1;
                return true;
            }

            j++;
        }

        return false;
    }

    private static void ApplySgr(ReadOnlySpan<char> paramSpan, ref Color fg, ref bool dim, ref int fadeMilli)
    {
        if (paramSpan.Length == 0 || paramSpan.SequenceEqual("0".AsSpan()))
        {
            fg = DefaultFg;
            dim = false;
            fadeMilli = 1000;
            return;
        }

        var parts = paramSpan.ToString().Split(';', StringSplitOptions.RemoveEmptyEntries);
        for (int p = 0; p < parts.Length; p++)
        {
            if (!int.TryParse(parts[p], NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
                continue;

            if (code == 0)
            {
                fg = DefaultFg;
                dim = false;
                fadeMilli = 1000;
            }
            else if (code == 1)
            {
                dim = false;
            }
            else if (code == 2)
            {
                dim = true;
            }
            else if (code == 22)
            {
                dim = false;
            }
            else if (code is 39 or 49)
            {
                fg = DefaultFg;
            }
            else if (code >= 30 && code <= 37)
            {
                fg = Base8(code - 30, bright: false);
            }
            else if (code >= 90 && code <= 97)
            {
                fg = Base8(code - 90, bright: true);
            }
            else if (code == 213 && p + 1 < parts.Length &&
                     int.TryParse(parts[p + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int milli))
            {
                fadeMilli = Math.Clamp(milli, 0, 1000);
                p++;
            }
            else if (code == 38 && p + 2 < parts.Length &&
                     int.TryParse(parts[p + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode) &&
                     mode == 5 &&
                     int.TryParse(parts[p + 2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx256))
            {
                fg = ColorFrom256(idx256);
                p += 2;
            }
        }
    }

    /// <summary>
    /// Dusty 16-color palette. Green, yellow, cyan, and white are the glyph cores from
    /// <c>img/2026-04-10-14-34-49.png</c> (sage, tan, gray-cyan, neutral gray). The other
    /// slots use that same dusty range.
    /// </summary>
    private static Color Base8(int i, bool bright)
    {
        ReadOnlySpan<Color> normal =
        [
            new((byte)0, (byte)0, (byte)0, (byte)255),
            new((byte)164, (byte)100, (byte)94, (byte)255),
            new((byte)108, (byte)152, (byte)120, (byte)255),
            new((byte)210, (byte)164, (byte)100, (byte)255),
            new((byte)116, (byte)146, (byte)176, (byte)255),
            new((byte)168, (byte)120, (byte)160, (byte)255),
            new((byte)148, (byte)191, (byte)206, (byte)255),
            new((byte)228, (byte)228, (byte)228, (byte)255),
        ];
        ReadOnlySpan<Color> brightColors =
        [
            new((byte)102, (byte)102, (byte)102, (byte)255),
            new((byte)204, (byte)112, (byte)104, (byte)255),
            new((byte)128, (byte)178, (byte)140, (byte)255),
            new((byte)232, (byte)183, (byte)115, (byte)255),
            new((byte)140, (byte)172, (byte)204, (byte)255),
            new((byte)196, (byte)146, (byte)186, (byte)255),
            new((byte)148, (byte)191, (byte)206, (byte)255),
            new((byte)240, (byte)240, (byte)240, (byte)255),
        ];

        i = Math.Clamp(i, 0, 7);
        return bright ? brightColors[i] : normal[i];
    }

    private static Color ColorFrom256(int idx)
    {
        idx = Math.Clamp(idx, 0, 255);
        // Title-bar gold (38;5;220), sampled as #F9D949 from the adventure-screen shot.
        if (idx == 220)
            return new Color((byte)249, (byte)217, (byte)73, (byte)255);

        // Editor brown. The 256-color cube lands on orange, so this slot is a dusty brown.
        if (idx == 130)
            return new Color((byte)140, (byte)92, (byte)52, (byte)255);

        if (idx < 16)
            return idx < 8 ? Base8(idx, false) : Base8(idx - 8, true);

        if (idx >= 232)
        {
            int g = idx - 232;
            byte v = (byte)(g * 10 + 8);
            return new Color(v, v, v, (byte)255);
        }

        idx -= 16;
        int r = idx / 36;
        int rem = idx % 36;
        int g2 = rem / 6;
        int b = rem % 6;
        return new Color(
            (byte)(r == 0 ? 0 : 55 + r * 40),
            (byte)(g2 == 0 ? 0 : 55 + g2 * 40),
            (byte)(b == 0 ? 0 : 55 + b * 40),
            (byte)255);
    }

}
