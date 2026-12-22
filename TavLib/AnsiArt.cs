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

/// <summary>A rectangular ANSI picture loaded from a <c>.ans</c> file.</summary>
public class AnsiPicture
{
    public List<List<AnsiCell>> Rows { get; } = [];

    /// <summary>Row that meets the ground. -1 means the last row.</summary>
    public int GroundRow { get; set; } = -1;

    /// <summary>Column that sits on the room center. Negative means the middle of the picture.</summary>
    public double CenterColumn { get; set; } = -1;

    public int Height => Rows.Count;

    public int Width => Rows.Count == 0 ? 0 : Rows[0].Count;

    public AnsiPicture Clone()
    {
        var copy = new AnsiPicture { GroundRow = GroundRow, CenterColumn = CenterColumn };
        foreach (List<AnsiCell> row in Rows)
        {
            var cloned = new List<AnsiCell>(row.Count);
            foreach (AnsiCell cell in row)
                cloned.Add(cell.Clone());
            copy.Rows.Add(cloned);
        }

        return copy;
    }

    public void ReplaceWith(AnsiPicture other)
    {
        Rows.Clear();
        GroundRow = other.GroundRow;
        CenterColumn = other.CenterColumn;
        foreach (List<AnsiCell> row in other.Rows)
        {
            var cloned = new List<AnsiCell>(row.Count);
            foreach (AnsiCell cell in row)
                cloned.Add(cell.Clone());
            Rows.Add(cloned);
        }
    }

    public static AnsiPicture Parse(IEnumerable<string> lines)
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
        var lines = new List<string>();
        for (int rowIndex = 0; rowIndex < Rows.Count; rowIndex++)
        {
            List<AnsiCell> row = Rows[rowIndex];
            int end = row.Count;
            while (end > 0 && row[end - 1].Glyph == ' ')
                end--;

            var sb = new System.Text.StringBuilder();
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
