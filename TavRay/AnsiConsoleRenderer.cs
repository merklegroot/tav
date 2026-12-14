using System.Globalization;
using System.Numerics;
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

    /// <summary>Redraw this text on the overflow row after the shift clears it. Keeps the compass letter under a scrolling room.</summary>
    public string RestoreOverflowLine { get; init; }

    /// <summary>Next room-card row, drawn under the compass letter instead of replacing it.</summary>
    public string OverflowLine { get; init; }

    public readonly bool IsActive => RowCount > 0 && ColumnCount > 0 && (OffsetRows > 0f || OffsetColumns > 0f);
}

/// <summary>Parses common ANSI SGR sequences and draws text with the font supplied by <see cref="RayMonoFont"/>.</summary>
internal static class AnsiConsoleRenderer
{
    private const int FullBlockCodepoint = 0x2588;
    private const int SmileyCodepoint = 0x263A;
    private const int LockCodepoint = 0x26BF;

    /// <summary>
    /// Font size is the largest that fits this grid. Taller or wider screens keep the same size;
    /// room descriptions are shortened instead of shrinking the type.
    /// </summary>
    private const int ReferenceRows = Tav.AdventureLayout.ScreenRows;
    private const int ReferenceColumns = Tav.AdventureLayout.ScreenWidth;

    private static readonly Color DefaultFg = new((byte)228, (byte)228, (byte)228, (byte)255);

    /// <summary>Near-black sampled from the adventure-screen shots.</summary>
    internal static readonly Color Background = new((byte)20, (byte)20, (byte)20, (byte)255);

    /// <summary>
    /// Draws a multi-line snapshot with margins; clips to the given area.
    /// Returns the drawn cell height-to-width ratio, or 0 when nothing was drawn.
    /// </summary>
    public static float DrawScreen(
        string surface,
        Font font,
        Rectangle contentArea,
        SmoothScrollRegion scroll = default,
        SmoothScrollRegion scroll2 = default)
    {
        if (string.IsNullOrEmpty(surface))
            return 0f;

        string[] lines = surface.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int used = lines.Length;
        while (used > 1 && lines[used - 1].Length == 0)
            used--;
        if (used < lines.Length)
            lines = lines[..used];

        float spacing = 1f;
        float fontSize = ComputeFontSize(font, contentArea, spacing);
        float lineHeight = Raylib.MeasureTextEx(font, "Mg", fontSize, spacing).Y;
        if (lineHeight < 1f)
            lineHeight = fontSize * 1.15f;
        float cellWidth = MeasureGlyphWidth(font, "M", fontSize, spacing);
        float ratio = cellWidth > 0f ? lineHeight / cellWidth : 0f;

        int maxLines = Math.Max(1, (int)Math.Floor(contentArea.Height / lineHeight));
        int startLine = 0;
        float bottom = contentArea.Y + contentArea.Height;
        float RowY(int li) => contentArea.Y + (li - startLine) * lineHeight;

        bool anyScroll = scroll.IsActive || scroll2.IsActive;
        var slack = new float[lines.Length];
        var halfRow = new bool[lines.Length];
        float runningSlack = 0f;
        bool snapped = false;
        for (int li = 0; li < lines.Length; li++)
        {
            string line = lines[li];
            bool lift = line.Contains(Tav.AdventureLayout.LiftRowMark, StringComparison.Ordinal);
            if (line.Contains(Tav.AdventureLayout.GridSnapMark, StringComparison.Ordinal))
            {
                snapped = true;
                runningSlack = 0f;
            }

            slack[li] = snapped ? 0f : lift ? 1f : runningSlack;
            halfRow[li] = !snapped && line.Contains(Tav.AdventureLayout.HalfRowMark, StringComparison.Ordinal);
            if (halfRow[li] && !lift)
                runningSlack += 0.5f;
        }

        bool Hits(SmoothScrollRegion region, int li)
        {
            if (!region.IsActive || li < region.FirstRow)
                return false;

            // The extra row is the mini-map frame sliding under its border. A compass letter on that
            // row stays put; its incoming room text is drawn separately.
            int last = region.FirstRow + region.RowCount - 1;
            if (region.OffsetRows > 0f && string.IsNullOrEmpty(region.RestoreOverflowLine))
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

        float ShiftY(SmoothScrollRegion region, int overflow, bool packedRegion)
        {
            if (!string.IsNullOrEmpty(region.OverflowLine)
                && region.OverflowLine.Contains(Tav.AdventureLayout.HalfRowMark, StringComparison.Ordinal))
                return region.OffsetRows * lineHeight * 0.5f;
            return region.OffsetRows * (packedRegion ? SlotOf(overflow) : lineHeight);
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
            if (!hit)
            {
                if (!packedLine)
                {
                    DrawLine(font, lines[li], new Vector2(contentArea.X, y), fontSize, spacing, contentArea);
                    continue;
                }

                int panelX = Tav.AdventureLayout.RightPanelStartX;
                string[] parts = SplitColumns(lines[li], panelX, panelX + Tav.AdventureLayout.MapPanelOuterWidth);
                DrawLine(font, parts[0], new Vector2(contentArea.X, y), fontSize, spacing, contentArea);
                float rightY = TopOf(li);
                float bar = halfRow[li] ? lineHeight * 0.5f : 0f;
                DrawLine(font, parts[1], new Vector2(contentArea.X + panelX * cellWidth, rightY), fontSize, spacing, contentArea, bar);
                DrawLine(font, parts[2], new Vector2(contentArea.X + (panelX + Tav.AdventureLayout.MapPanelOuterWidth) * cellWidth, rightY), fontSize, spacing, contentArea);
                continue;
            }

            bool pinFrame = region.RestoreOverflowRule && region.OffsetColumns <= 0.001f;
            int colStart = region.FirstColumn;
            int colEnd = colStart + region.ColumnCount + (pinFrame ? 0 : 1);
            bool packedRegion = RegionPacked(region);
            int overflow = region.FirstRow + region.RowCount;
            float shiftY = ShiftY(region, overflow, packedRegion);
            float shiftX = region.OffsetColumns * cellWidth;
            float regionLeft = contentArea.X + colStart * cellWidth;
            float drawY = packedRegion ? TopOf(li) : y;
            string[] pieces = SplitColumns(lines[li], colStart, colEnd);
            DrawLine(font, pieces[0], new Vector2(contentArea.X, y), fontSize, spacing, contentArea);
            DrawLine(font, pieces[2], new Vector2(contentArea.X + colEnd * cellWidth, drawY), fontSize, spacing, contentArea);
            DrawLine(
                font,
                pieces[1],
                new Vector2(regionLeft - shiftX, drawY - shiftY),
                fontSize,
                spacing,
                contentArea,
                halfRow[li] ? lineHeight * 0.5f : 0f);
        }

        if (!anyScroll)
            return ratio;

        MaskScroll(scroll);
        MaskScroll(scroll2);
        return ratio;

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
            float shiftX = region.OffsetColumns * cellWidth;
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
                    Raylib.DrawRectangleRec(new Rectangle(regionLeft - cellWidth, y, regionWidth + 2 * cellWidth, lineHeight), Background);
                    string aboveInside = SplitColumns(lines[above], Math.Max(0, colStart - 1), colEnd)[1];
                    DrawLine(
                        font,
                        aboveInside,
                        new Vector2(contentArea.X + Math.Max(0, colStart - 1) * cellWidth, y),
                        fontSize,
                        spacing,
                        contentArea);
                }
            }

            if (region.OffsetRows > 0f && regionLast >= startLine && regionLast < lines.Length)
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
                    float shift = ShiftY(region, regionLast, packed);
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

            if (shiftX > 0f)
            {
                float top = RowY(regionFirst);
                float height = region.RowCount * lineHeight;
                Raylib.DrawRectangleRec(new Rectangle(regionLeft - cellWidth, top, cellWidth, height), Background);
                Raylib.DrawRectangleRec(new Rectangle(regionLeft + regionWidth, top, cellWidth, height), Background);
            }
        }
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
    /// Anonymous Pro has no smiley and no padlock, so those marks are drawn by hand and must still advance one cell.
    /// A missing glyph would measure as nothing and pull the rest of the line left.
    /// </summary>
    private static float GlyphAdvance(Font font, int ch, string glyph, float fontSize, float spacing)
    {
        if (ch is SmileyCodepoint or LockCodepoint)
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

    /// <summary>Shackle, body, and keyhole. Anonymous Pro has no padlock, so the bitmap is stamped into the cell.</summary>
    private static void DrawLock(float x, float y, float cellW, float fontSize, Color color, Rectangle clip)
    {
        ReadOnlySpan<byte> rows =
        [
            0x00, 0x00,
            0x18, 0x24, 0x24,
            0x7E, 0x7E,
            0x66, 0x66, 0x66,
            0x7E,
            0x00, 0x00, 0x00, 0x00, 0x00,
        ];
        DrawBitmap(rows, x, y, cellW, fontSize, color, clip);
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

    private static void DrawFullBlock(Font font, float x, float y, float fontSize, float spacing, Color color, Rectangle clip)
    {
        float w = MeasureGlyphWidth(font, "\u2588", fontSize, spacing);
        float h = MeasureCellHeight(font, fontSize, spacing);
        var rect = new Rectangle(x, y, w, h);
        if (rect.X >= clip.X + clip.Width || rect.X + rect.Width <= clip.X)
            return;

        Raylib.DrawRectangleRec(rect, color);
    }

    private static void DrawLine(
        Font font,
        string line,
        Vector2 origin,
        float fontSize,
        float spacing,
        Rectangle clip,
        float barHeight = 0f)
    {
        float x = origin.X;
        float y = origin.Y;
        Color fg = DefaultFg;
        bool dim = false;
        int fadeMilli = 1000;
        float labelDx = 0f;
        float labelDy = 0f;
        int labelLeft = 0;
        bool splitHall = false;
        Color splitFrom = default;
        int hallJoint = 0;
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

                if (final == 'm')
                {
                    if (paramSpan.Length == 0 || paramSpan.SequenceEqual("0".AsSpan()))
                        hallJoint = 0;
                    ApplySgr(paramSpan, ref fg, ref dim, ref fadeMilli);
                }

                continue;
            }

            int ch = char.ConvertToUtf32(line, i);
            int adv = char.IsSurrogatePair(line, i) ? 2 : 1;
            string glyph = line.Substring(i, adv);
            Color drawColor = FadeTowardBackground(dim ? DimColor(fg) : fg, fadeMilli);
            float glyphWidth = GlyphAdvance(font, ch, glyph, fontSize, spacing);
            float drawX = x + (labelLeft > 0 ? labelDx : 0f);
            float drawY = y + (labelLeft > 0 ? labelDy : 0f);
            if (IsRoomBorder(ch))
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
                if (hallJoint is 3 or 4)
                    hallJoint = 0;
            }
            else if (ch == FullBlockCodepoint)
                DrawFullBlock(font, drawX, drawY, fontSize, spacing, drawColor, clip);
            else if (ch == SmileyCodepoint)
                DrawSmiley(drawX, drawY, glyphWidth, fontSize, drawColor, clip);
            else if (ch == LockCodepoint)
                DrawLock(drawX, drawY, glyphWidth, fontSize, drawColor, clip);
            else if (drawX <= clip.X + clip.Width && drawX + glyphWidth >= clip.X)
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

    /// <summary>Light box edges of a room. Drawn as strokes so a hallway continues the door jamb instead of the font's stem.</summary>
    private static bool IsRoomBorder(int ch) =>
        ch is '─' or '│' or '┌' or '┐' or '└' or '┘';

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
        else if (hallJoint == 3)
            stemY = top + Math.Clamp(MathF.Round(1.5f * lineH - cellW), 0f, span);
        else if (hallJoint == 4)
            stemY = top + Math.Clamp(MathF.Round(cellW - 0.5f * lineH), 0f, span);

        if (ch == '│')
        {
            float y0 = top;
            float h = bottom - top;
            // A hallway stroke is one column long, same as a horizontal corridor. A wall still fills its row.
            if (second is not null)
            {
                h = MathF.Max(thickness, cellW);
                y0 = MathF.Round(top + (bottom - top - h) / 2f);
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
