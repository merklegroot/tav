namespace Tav;

/// <summary>One glyph in an ANSI picture, with the foreground the file paints it in.</summary>
public class AnsiCell
{
    public char Glyph { get; set; } = ' ';

    /// <summary>SGR foreground, or 0 for the default color. Dim is stored separately.</summary>
    public int ColorCode { get; set; }

    /// <summary>True when <see cref="ColorCode"/> is an xterm 256-color index.</summary>
    public bool Color256 { get; set; }

    public bool Dim { get; set; }

    public AnsiCell Clone() => new()
    {
        Glyph = Glyph,
        ColorCode = ColorCode,
        Color256 = Color256,
        Dim = Dim,
    };

    public bool SameStyle(AnsiCell other) =>
        ColorCode == other.ColorCode && Color256 == other.Color256 && Dim == other.Dim;

    public string OpenAnsi()
    {
        if (ColorCode == 0 && !Color256 && !Dim)
            return "";

        string color = Color256
            ? "\x1b[38;5;" + ColorCode + "m"
            : ColorCode == 0 ? "" : "\x1b[" + ColorCode + "m";
        if (Dim && color.Length == 0)
            return "\x1b[2m";
        if (Dim)
            return "\x1b[2m" + color;
        return color;
    }
}

/// <summary>A copied rectangle of ANSI cells, including each cell's color.</summary>
public class AnsiClip
{
    public List<List<AnsiCell>> Rows { get; } = [];

    public int Height => Rows.Count;

    public int Width => Rows.Count == 0 ? 0 : Rows[0].Count;
}

/// <summary>Which volume axis a layer slice sits on. Z is the stored depth stack.</summary>
public enum LayerAxis
{
    Z,
    X,
    Y,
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

    /// <summary>Inserts a blank plane at <paramref name="index"/>, far to near. Returns the new plane's index.</summary>
    public int InsertBlankLayer(int index)
    {
        int at = Math.Clamp(index, 0, LayerCount);
        List<AnsiPicture> planes = SnapshotPlanes();
        var blank = new AnsiPicture();
        blank.EnsureSize(Math.Max(1, SharedWidth()), Math.Max(1, SharedHeight()));
        planes.Insert(at, blank);
        AdoptPlanes(planes);
        return at;
    }

    /// <summary>Copies one plane and inserts the copy just nearer. Returns the copy's index.</summary>
    public int DuplicateLayer(int index)
    {
        int at = Math.Clamp(index, 0, LayerCount - 1);
        List<AnsiPicture> planes = SnapshotPlanes();
        planes.Insert(at + 1, PlaneClone(LayerAt(at)));
        AdoptPlanes(planes);
        return at + 1;
    }

    /// <summary>Removes one plane. The last remaining plane stays.</summary>
    public bool TryDeleteLayer(int index)
    {
        if (LayerCount <= 1 || index < 0 || index >= LayerCount)
            return false;

        List<AnsiPicture> planes = SnapshotPlanes();
        planes.RemoveAt(index);
        AdoptPlanes(planes);
        return true;
    }

    /// <summary>Clears every cell on this plane back to empty space.</summary>
    public void Clear()
    {
        ClearRect(0, 0, Width, Height);
    }

    /// <summary>How many slices the volume has on <paramref name="axis"/>.</summary>
    public int SliceCount(LayerAxis axis)
    {
        if (axis == LayerAxis.X)
            return Math.Max(1, SharedWidth());
        if (axis == LayerAxis.Y)
            return Math.Max(1, SharedHeight());

        return LayerCount;
    }

    /// <summary>
    /// Builds one slice. Z is the stored plane. X is a side view with far on the left.
    /// Y is a top view with far at the top.
    /// </summary>
    public AnsiPicture ExtractSlice(LayerAxis axis, int index)
    {
        MatchLayerSizes(1, 1);
        if (axis == LayerAxis.Z)
            return PlaneClone(LayerAt(Math.Clamp(index, 0, LayerCount - 1)));

        var slice = new AnsiPicture();
        if (axis == LayerAxis.X)
        {
            int x = Math.Clamp(index, 0, Width - 1);
            slice.EnsureSize(LayerCount, Height);
            for (int z = 0; z < LayerCount; z++)
            {
                AnsiPicture plane = LayerAt(z);
                for (int y = 0; y < Height; y++)
                    CopyCell(plane.Rows[y][x], slice.Rows[y][z]);
            }

            return slice;
        }

        int row = Math.Clamp(index, 0, Height - 1);
        slice.EnsureSize(Width, LayerCount);
        for (int z = 0; z < LayerCount; z++)
        {
            AnsiPicture plane = LayerAt(z);
            for (int x = 0; x < Width; x++)
                CopyCell(plane.Rows[row][x], slice.Rows[z][x]);
        }

        return slice;
    }

    /// <summary>Writes a slice back into the volume, growing it when the slice is larger.</summary>
    public void WriteSlice(LayerAxis axis, int index, AnsiPicture slice)
    {
        if (axis == LayerAxis.Z)
        {
            AnsiPicture plane = LayerAt(Math.Clamp(index, 0, LayerCount - 1));
            plane.Rows.Clear();
            foreach (List<AnsiCell> row in slice.Rows)
            {
                var cloned = new List<AnsiCell>(row.Count);
                foreach (AnsiCell cell in row)
                    cloned.Add(cell.Clone());
                plane.Rows.Add(cloned);
            }

            MatchLayerSizes(1, 1);
            return;
        }

        MatchLayerSizes(1, 1);
        if (axis == LayerAxis.X)
        {
            int x = Math.Clamp(index, 0, Math.Max(0, Width - 1));
            MatchLayerSizes(x + 1, slice.Height);
            while (LayerCount < slice.Width)
                InsertBlankLayer(LayerCount);

            for (int z = 0; z < slice.Width && z < LayerCount; z++)
            {
                AnsiPicture plane = LayerAt(z);
                for (int y = 0; y < slice.Height && y < plane.Height; y++)
                    CopyCell(slice.Rows[y][z], plane.Rows[y][x]);
            }

            return;
        }

        int destRow = Math.Clamp(index, 0, Math.Max(0, Height - 1));
        MatchLayerSizes(slice.Width, destRow + 1);
        while (LayerCount < slice.Height)
            InsertBlankLayer(LayerCount);

        for (int z = 0; z < slice.Height && z < LayerCount; z++)
        {
            AnsiPicture plane = LayerAt(z);
            for (int x = 0; x < slice.Width && x < plane.Width; x++)
                CopyCell(slice.Rows[z][x], plane.Rows[destRow][x]);
        }
    }

    /// <summary>Copies one slice and inserts the copy just after it. Returns the copy's index.</summary>
    public int DuplicateSlice(LayerAxis axis, int index)
    {
        MatchLayerSizes(1, 1);
        int at = Math.Clamp(index, 0, SliceCount(axis) - 1);
        if (axis == LayerAxis.Z)
            return DuplicateLayer(at);

        AnsiPicture slice = ExtractSlice(axis, at);
        int inserted = InsertSlice(axis, at + 1);
        WriteSlice(axis, inserted, slice);
        return inserted;
    }

    /// <summary>Inserts a blank slice on <paramref name="axis"/>. Returns the new slice index.</summary>
    public int InsertSlice(LayerAxis axis, int index)
    {
        MatchLayerSizes(1, 1);
        if (axis == LayerAxis.Z)
            return InsertBlankLayer(index);

        if (axis == LayerAxis.X)
        {
            int at = Math.Clamp(index, 0, Width);
            for (int z = 0; z < LayerCount; z++)
            {
                foreach (List<AnsiCell> row in LayerAt(z).Rows)
                    row.Insert(Math.Min(at, row.Count), new AnsiCell());
            }

            if (CenterColumn >= at)
                CenterColumn++;
            return at;
        }

        int rowAt = Math.Clamp(index, 0, Height);
        for (int z = 0; z < LayerCount; z++)
        {
            AnsiPicture plane = LayerAt(z);
            var blank = new List<AnsiCell>(plane.Width);
            for (int x = 0; x < plane.Width; x++)
                blank.Add(new AnsiCell());
            plane.Rows.Insert(Math.Min(rowAt, plane.Rows.Count), blank);
        }

        if (GroundRow >= rowAt)
            GroundRow++;
        return rowAt;
    }

    /// <summary>Moves one slice to <paramref name="to"/>. Returns the slice's new index.</summary>
    public int MoveSlice(LayerAxis axis, int from, int to)
    {
        MatchLayerSizes(1, 1);
        int count = SliceCount(axis);
        from = Math.Clamp(from, 0, count - 1);
        to = Math.Clamp(to, 0, count - 1);
        if (from == to)
            return from;

        if (axis == LayerAxis.Z)
        {
            List<AnsiPicture> planes = SnapshotPlanes();
            AnsiPicture plane = planes[from];
            planes.RemoveAt(from);
            planes.Insert(to, plane);
            AdoptPlanes(planes);
            return to;
        }

        if (axis == LayerAxis.X)
        {
            for (int z = 0; z < LayerCount; z++)
            {
                foreach (List<AnsiCell> row in LayerAt(z).Rows)
                {
                    AnsiCell cell = row[from];
                    row.RemoveAt(from);
                    row.Insert(to, cell);
                }
            }

            if (CenterColumn >= 0)
            {
                int mark = (int)Math.Round(CenterColumn);
                CenterColumn += MovedIndex(mark, from, to) - mark;
            }

            return to;
        }

        for (int z = 0; z < LayerCount; z++)
        {
            List<List<AnsiCell>> rows = LayerAt(z).Rows;
            List<AnsiCell> row = rows[from];
            rows.RemoveAt(from);
            rows.Insert(to, row);
        }

        if (GroundRow >= 0)
            GroundRow = MovedIndex(GroundRow, from, to);
        return to;
    }

    private static int MovedIndex(int index, int from, int to)
    {
        if (index == from)
            return to;
        if (from < to && index > from && index <= to)
            return index - 1;
        if (from > to && index >= to && index < from)
            return index + 1;

        return index;
    }

    /// <summary>Removes one slice. The last remaining slice on that axis stays.</summary>
    public bool TryDeleteSlice(LayerAxis axis, int index)
    {
        MatchLayerSizes(1, 1);
        if (axis == LayerAxis.Z)
            return TryDeleteLayer(index);

        if (axis == LayerAxis.X)
        {
            if (Width <= 1 || index < 0 || index >= Width)
                return false;

            for (int z = 0; z < LayerCount; z++)
            {
                foreach (List<AnsiCell> row in LayerAt(z).Rows)
                {
                    if (index < row.Count)
                        row.RemoveAt(index);
                }
            }

            if (CenterColumn > index)
                CenterColumn--;
            else if (CenterColumn >= 0 && (int)Math.Round(CenterColumn) == index)
                CenterColumn = Math.Clamp(index, 0, Width - 1);
            return true;
        }

        if (Height <= 1 || index < 0 || index >= Height)
            return false;

        for (int z = 0; z < LayerCount; z++)
            LayerAt(z).Rows.RemoveAt(index);

        if (GroundRow > index)
            GroundRow--;
        else if (GroundRow == index)
            GroundRow = Math.Clamp(index, 0, Height - 1);
        return true;
    }

    private static void CopyCell(AnsiCell source, AnsiCell dest)
    {
        dest.Glyph = source.Glyph;
        dest.ColorCode = source.ColorCode;
        dest.Color256 = source.Color256;
        dest.Dim = source.Dim;
    }

    /// <summary>
    /// Flood-fills the 4-connected region that matches the seed cell.
    /// Spaces match other spaces. Other glyphs also match color and dim.
    /// </summary>
    public bool FloodFill(int x, int y, char glyph, int colorCode, bool color256, bool dim, bool recolorOnly)
    {
        if (y < 0 || y >= Height || x < 0 || x >= Width)
            return false;

        AnsiCell seed = Rows[y][x];
        char seedGlyph = seed.Glyph;
        int seedColor = seed.ColorCode;
        bool seed256 = seed.Color256;
        bool seedDim = seed.Dim;
        bool changed = false;
        var visited = new bool[Height, Width];
        var pending = new Stack<(int X, int Y)>();
        pending.Push((x, y));
        while (pending.Count > 0)
        {
            (int cx, int cy) = pending.Pop();
            if (cy < 0 || cy >= Height || cx < 0 || cx >= Width)
                continue;
            if (visited[cy, cx])
                continue;

            visited[cy, cx] = true;
            AnsiCell cell = Rows[cy][cx];
            if (!FillMatch(cell, seedGlyph, seedColor, seed256, seedDim))
                continue;

            char nextGlyph = recolorOnly ? cell.Glyph : glyph;
            if (cell.Glyph != nextGlyph || cell.ColorCode != colorCode || cell.Color256 != color256 || cell.Dim != dim)
                changed = true;

            cell.Glyph = nextGlyph;
            cell.ColorCode = colorCode;
            cell.Color256 = color256;
            cell.Dim = dim;

            pending.Push((cx + 1, cy));
            pending.Push((cx - 1, cy));
            pending.Push((cx, cy + 1));
            pending.Push((cx, cy - 1));
        }

        return changed;
    }

    private static bool FillMatch(AnsiCell cell, char glyph, int colorCode, bool color256, bool dim)
    {
        if (cell.Glyph != glyph)
            return false;
        if (glyph == ' ')
            return true;

        return cell.ColorCode == colorCode && cell.Color256 == color256 && cell.Dim == dim;
    }

    /// <summary>Grows every plane to the same width and height.</summary>
    public void MatchLayerSizes(int minWidth, int minHeight)
    {
        int width = Math.Max(minWidth, SharedWidth());
        int height = Math.Max(minHeight, SharedHeight());
        for (int i = 0; i < LayerCount; i++)
            LayerAt(i).EnsureSize(width, height);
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

        AnsiPicture picture = ParsePlane(chunks[^1]);
        for (int i = 0; i < chunks.Count - 1; i++)
            picture.BehindLayers.Add(ParsePlane(chunks[i]));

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
                cell.Color256 = false;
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
                dest.Color256 = source.Color256;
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
            parts.Add(SavedPlaneText(layer));
            parts.Add(AdventureLayout.RoomLayerMark);
        }

        parts.Add(SavedPlaneText(this));
        return string.Join('\n', parts) + "\n";
    }

    private static string SavedPlaneText(AnsiPicture layer)
    {
        string text = layer.PlaneFileText().TrimEnd('\n');
        if (text.Length == 0)
            return " ";

        return text;
    }

    private List<AnsiPicture> SnapshotPlanes()
    {
        var planes = new List<AnsiPicture>(LayerCount);
        for (int i = 0; i < LayerCount; i++)
            planes.Add(PlaneClone(LayerAt(i)));
        return planes;
    }

    private static AnsiPicture PlaneClone(AnsiPicture plane)
    {
        AnsiPicture copy = plane.Clone();
        copy.BehindLayers.Clear();
        copy.GroundRow = -1;
        copy.CenterColumn = -1;
        copy.Floor = false;
        return copy;
    }

    private void AdoptPlanes(List<AnsiPicture> planes)
    {
        AnsiPicture near = planes[^1];
        Rows.Clear();
        foreach (List<AnsiCell> row in near.Rows)
        {
            var cloned = new List<AnsiCell>(row.Count);
            foreach (AnsiCell cell in row)
                cloned.Add(cell.Clone());
            Rows.Add(cloned);
        }

        BehindLayers.Clear();
        for (int i = 0; i < planes.Count - 1; i++)
            BehindLayers.Add(planes[i]);
    }

    private int SharedWidth()
    {
        int width = Width;
        foreach (AnsiPicture layer in BehindLayers)
            width = Math.Max(width, layer.Width);
        return width;
    }

    private int SharedHeight()
    {
        int height = Height;
        foreach (AnsiPicture layer in BehindLayers)
            height = Math.Max(height, layer.Height);
        return height;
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
        bool color256 = false;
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

                ApplySgr(line[start..end], ref color, ref color256, ref dim);
                i = end + 1;
                continue;
            }

            row.Add(new AnsiCell
            {
                Glyph = line[i],
                ColorCode = color,
                Color256 = color256,
                Dim = dim,
            });
            i++;
        }

        return row;
    }

    private static void ApplySgr(string param, ref int color, ref bool color256, ref bool dim)
    {
        if (param.Length == 0)
        {
            color = 0;
            color256 = false;
            dim = false;
            return;
        }

        string[] parts = param.Split(';', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], out int code))
                continue;

            if (code == 0)
            {
                color = 0;
                color256 = false;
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
                color256 = false;
                continue;
            }

            if (code == 38 && i + 2 < parts.Length
                && int.TryParse(parts[i + 1], out int mode) && mode == 5
                && int.TryParse(parts[i + 2], out int index))
            {
                color = Math.Clamp(index, 0, 255);
                color256 = true;
                i += 2;
                continue;
            }

            if (code is >= 30 and <= 37 or >= 90 and <= 97)
            {
                color = code;
                color256 = false;
            }
        }
    }

    private int CenterMarkRow()
    {
        if (GroundRow >= 0 && GroundRow < Rows.Count)
            return GroundRow;

        return 0;
    }
}
