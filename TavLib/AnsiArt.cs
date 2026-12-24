namespace Tav;

/// <summary>One glyph in an ANSI picture, with the foreground the file paints it in.</summary>
public class AnsiCell
{
    public char Glyph { get; set; } = ' ';

    /// <summary>SGR foreground, or 0 for the default color. Dim is stored separately.</summary>
    public int ColorCode { get; set; }

    public bool Dim { get; set; }

    public AnsiCell Clone() => new()
    {
        Glyph = Glyph,
        ColorCode = ColorCode,
        Dim = Dim,
    };

    public bool SameStyle(AnsiCell other) =>
        ColorCode == other.ColorCode && Dim == other.Dim;

    public string OpenAnsi()
    {
        if (ColorCode == 0 && !Dim)
            return "";

        if (Dim && ColorCode == 0)
            return "\x1b[2m";

        if (Dim)
            return "\x1b[2m\x1b[" + ColorCode + "m";

        return "\x1b[" + ColorCode + "m";
    }
}

/// <summary>A copied rectangle of ANSI cells, including each cell's color.</summary>
public class AnsiClip
{
    public List<List<AnsiCell>> Rows { get; } = [];

    public int Height => Rows.Count;

    public int Width => Rows.Count == 0 ? 0 : Rows[0].Count;
}

/// <summary>A rectangular ANSI picture loaded from a <c>.ans</c> file.</summary>
public class AnsiPicture
{
    public List<List<AnsiCell>> Rows { get; } = [];

    /// <summary>Row that meets the ground. -1 means the last row.</summary>
    public int GroundRow { get; set; } = -1;

    /// <summary>Column that sits on the room center. Negative means the middle of the picture.</summary>
    public double CenterColumn { get; set; } = -1;

    /// <summary>True when the picture lies on the ground. False stands it as a facade.</summary>
    public bool Floor { get; set; }

    /// <summary>Farther depth planes, far to near. The rows on this picture are the near plane.</summary>
    public List<AnsiPicture> BehindLayers { get; } = [];

    public int Height => Rows.Count;

    public int Width => Rows.Count == 0 ? 0 : Rows[0].Count;

    /// <summary>Depth planes, including this near plane.</summary>
    public int LayerCount => BehindLayers.Count + 1;

    /// <summary>Plane <paramref name="index"/>, far to near. The last index is this picture.</summary>
    public AnsiPicture LayerAt(int index)
    {
        if (index >= 0 && index < BehindLayers.Count)
            return BehindLayers[index];

        return this;
    }

    public AnsiPicture Clone()
    {
        var copy = new AnsiPicture { GroundRow = GroundRow, CenterColumn = CenterColumn, Floor = Floor };
        foreach (List<AnsiCell> row in Rows)
        {
            var cloned = new List<AnsiCell>(row.Count);
            foreach (AnsiCell cell in row)
                cloned.Add(cell.Clone());
            copy.Rows.Add(cloned);
        }

        foreach (AnsiPicture layer in BehindLayers)
            copy.BehindLayers.Add(layer.Clone());

        return copy;
    }

    public void ReplaceWith(AnsiPicture other)
    {
        Rows.Clear();
        BehindLayers.Clear();
        GroundRow = other.GroundRow;
        CenterColumn = other.CenterColumn;
        Floor = other.Floor;
        foreach (List<AnsiCell> row in other.Rows)
        {
            var cloned = new List<AnsiCell>(row.Count);
            foreach (AnsiCell cell in row)
                cloned.Add(cell.Clone());
            Rows.Add(cloned);
        }

        foreach (AnsiPicture layer in other.BehindLayers)
            BehindLayers.Add(layer.Clone());
    }

    public static AnsiPicture Parse(IEnumerable<string> lines)
    {
        var chunks = new List<List<string>> { new() };
        foreach (string line in lines)
        {
            if (line.Contains(AdventureLayout.RoomLayerMark, StringComparison.Ordinal))
            {
                chunks.Add([]);
                continue;
            }

            chunks[^1].Add(line);
        }

        while (chunks.Count > 1 && chunks[^1].Count == 0)
            chunks.RemoveAt(chunks.Count - 1);

        AnsiPicture picture = ParsePlane(chunks[^1]);
        for (int i = 0; i < chunks.Count - 1; i++)
        {
            if (chunks[i].Count == 0)
                continue;

            picture.BehindLayers.Add(ParsePlane(chunks[i]));
        }

        return picture;
    }

    private static AnsiPicture ParsePlane(IEnumerable<string> lines)
    {
        var picture = new AnsiPicture();
        int width = 1;
        int rowIndex = 0;
        foreach (string line in lines)
        {
            if (line.Contains(AdventureLayout.RoomGroundMark, StringComparison.Ordinal))
                picture.GroundRow = rowIndex;

            int center = RoomImages.VisibleColumnOf(line, AdventureLayout.RoomCenterMark);
            if (center >= 0)
                picture.CenterColumn = center;

            if (line.Contains(AdventureLayout.RoomFloorMark, StringComparison.Ordinal))
                picture.Floor = true;

            List<AnsiCell> row = ParseLine(line);
            width = Math.Max(width, row.Count);
            picture.Rows.Add(row);
            rowIndex++;
        }

        if (picture.Rows.Count == 0)
            picture.Rows.Add([]);

        foreach (List<AnsiCell> row in picture.Rows)
        {
            while (row.Count < width)
                row.Add(new AnsiCell());
        }

        return picture;
    }

    public void EnsureSize(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        while (Rows.Count < height)
            Rows.Add([]);

        int current = Width;
        int target = Math.Max(current, width);
        foreach (List<AnsiCell> row in Rows)
        {
            while (row.Count < target)
                row.Add(new AnsiCell());
        }
    }

    /// <summary>Copies a rectangle of cells, including each cell's color.</summary>
    public AnsiClip CopyRect(int left, int top, int width, int height)
    {
        var clip = new AnsiClip();
        int copyWidth = Math.Max(1, width);
        int copyHeight = Math.Max(1, height);
        for (int y = 0; y < copyHeight; y++)
        {
            var row = new List<AnsiCell>(copyWidth);
            for (int x = 0; x < copyWidth; x++)
                row.Add(CellAt(left + x, top + y).Clone());
            clip.Rows.Add(row);
        }

        return clip;
    }

    /// <summary>Clears a rectangle back to empty cells.</summary>
    public void ClearRect(int left, int top, int width, int height)
    {
        int clearWidth = Math.Max(0, width);
        int clearHeight = Math.Max(0, height);
        for (int y = 0; y < clearHeight; y++)
        {
            int row = top + y;
            if (row < 0 || row >= Height)
                continue;

            for (int x = 0; x < clearWidth; x++)
            {
                int column = left + x;
                if (column < 0 || column >= Width)
                    continue;

                AnsiCell cell = Rows[row][column];
                cell.Glyph = ' ';
                cell.ColorCode = 0;
                cell.Dim = false;
            }
        }
    }

    /// <summary>Writes a clip with its top-left at the given cell, growing the picture if needed.</summary>
    public void PasteClip(int left, int top, AnsiClip clip)
    {
        if (clip.Width <= 0 || clip.Height <= 0)
            return;

        EnsureSize(Math.Max(Width, left + clip.Width), Math.Max(Height, top + clip.Height));
        for (int y = 0; y < clip.Height; y++)
        {
            int row = top + y;
            if (row < 0)
                continue;

            for (int x = 0; x < clip.Width; x++)
            {
                int column = left + x;
                if (column < 0)
                    continue;

                AnsiCell source = clip.Rows[y][x];
                AnsiCell dest = Rows[row][column];
                dest.Glyph = source.Glyph;
                dest.ColorCode = source.ColorCode;
                dest.Dim = source.Dim;
            }
        }
    }

    /// <summary>Moves a rectangle to a new top-left. Overlap is safe because the cells are copied first.</summary>
    public void MoveRect(int left, int top, int width, int height, int destLeft, int destTop)
    {
        if (left == destLeft && top == destTop)
            return;

        AnsiClip clip = CopyRect(left, top, width, height);
        ClearRect(left, top, width, height);
        PasteClip(destLeft, destTop, clip);
    }

    private AnsiCell CellAt(int column, int row)
    {
        if (row < 0 || row >= Height || column < 0 || column >= Width)
            return new AnsiCell();

        return Rows[row][column];
    }

    public string RenderLine(int row, int scrollX, int columns)
    {
        if (row < 0 || row >= Rows.Count)
            return "";

        var sb = new System.Text.StringBuilder();
        List<AnsiCell> cells = Rows[row];
        for (int x = 0; x < columns; x++)
        {
            int src = scrollX + x;
            AnsiCell cell = src >= 0 && src < cells.Count ? cells[src] : new AnsiCell();
            string open = cell.OpenAnsi();
            if (open.Length > 0)
                sb.Append(open);
            sb.Append(cell.Glyph);
            if (open.Length > 0)
                sb.Append("\x1b[0m");
        }

        return sb.ToString();
    }

    public string ToFileText()
    {
        if (BehindLayers.Count == 0)
            return PlaneFileText();

        var parts = new List<string>();
        foreach (AnsiPicture layer in BehindLayers)
        {
            string text = layer.PlaneFileText().TrimEnd('\n');
            if (text.Length > 0)
                parts.Add(text);
            parts.Add(AdventureLayout.RoomLayerMark);
        }

        parts.Add(PlaneFileText().TrimEnd('\n'));
        return string.Join('\n', parts) + "\n";
    }

    private string PlaneFileText()
    {
        var lines = new List<string>();
        for (int rowIndex = 0; rowIndex < Rows.Count; rowIndex++)
        {
            List<AnsiCell> row = Rows[rowIndex];
            int end = row.Count;
            while (end > 0 && row[end - 1].Glyph == ' ')
                end--;

            var sb = new System.Text.StringBuilder();
            if (Floor && rowIndex == 0)
                sb.Append(AdventureLayout.RoomFloorMark);
            if (rowIndex == GroundRow)
                sb.Append(AdventureLayout.RoomGroundMark);
            int centerIndex = CenterColumn >= 0 && rowIndex == CenterMarkRow()
                ? (int)Math.Round(CenterColumn)
                : -1;
            if (centerIndex >= 0)
                end = Math.Max(end, Math.Min(centerIndex, row.Count));

            AnsiCell? last = null;
            for (int i = 0; i < end; i++)
            {
                if (i == centerIndex)
                {
                    if (last is not null && (last.ColorCode != 0 || last.Dim))
                        sb.Append("\x1b[0m");
                    sb.Append(AdventureLayout.RoomCenterMark);
                    last = null;
                }

                AnsiCell cell = row[i];
                if (last is null || !cell.SameStyle(last))
                {
                    if (last is not null)
                        sb.Append("\x1b[0m");
                    sb.Append(cell.OpenAnsi());
                }

                sb.Append(cell.Glyph);
                last = cell;
            }

            if (centerIndex == end)
            {
                if (last is not null && (last.ColorCode != 0 || last.Dim))
                    sb.Append("\x1b[0m");
                sb.Append(AdventureLayout.RoomCenterMark);
                last = null;
            }

            if (last is not null && (last.ColorCode != 0 || last.Dim))
                sb.Append("\x1b[0m");

            lines.Add(sb.ToString());
        }

        while (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);

        return string.Join('\n', lines) + (lines.Count > 0 ? "\n" : "");
    }

    private static List<AnsiCell> ParseLine(string line)
    {
        var row = new List<AnsiCell>();
        int color = 0;
        bool dim = false;
        for (int i = 0; i < line.Length;)
        {
            if (line[i] == '\x1b' && i + 1 < line.Length && line[i + 1] == '[')
            {
                int start = i + 2;
                int end = start;
                while (end < line.Length && line[end] != 'm')
                    end++;
                if (end >= line.Length)
                    break;

                ApplySgr(line[start..end], ref color, ref dim);
                i = end + 1;
                continue;
            }

            row.Add(new AnsiCell
            {
                Glyph = line[i],
                ColorCode = color,
                Dim = dim,
            });
            i++;
        }

        return row;
    }

    private static void ApplySgr(string param, ref int color, ref bool dim)
    {
        if (param.Length == 0)
        {
            color = 0;
            dim = false;
            return;
        }

        foreach (string part in param.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, out int code))
                continue;

            if (code == 0)
            {
                color = 0;
                dim = false;
                continue;
            }

            if (code == 1 || code == 22)
            {
                dim = false;
                continue;
            }

            if (code == 2)
            {
                dim = true;
                continue;
            }

            if (code == 39)
            {
                color = 0;
                continue;
            }

            if (code is >= 30 and <= 37 or >= 90 and <= 97)
                color = code;
        }
    }

    private int CenterMarkRow()
    {
        if (GroundRow >= 0 && GroundRow < Rows.Count)
            return GroundRow;

        return 0;
    }
}
