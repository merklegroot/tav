namespace Tav;

/// <summary>ANSI pictures for rooms that have their own <c>res/rooms/{id}.ans</c> file.</summary>
public static class RoomImages
{
    public static string[] Lines(string roomId)
    {
        string[][] layers = Layers(roomId);
        if (layers.Length == 0)
            return [];

        return layers[^1];
    }

    /// <summary>Depth planes from far to near. A picture with no layer mark is one plane.</summary>
    public static string[][] Layers(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
            return [];

        // Keep leading blank rows on a layered picture. Trimming the file would lift only the first plane.
        string[] lines = EmbeddedImgTxtResource.ReadLines(roomId.Trim(), "rooms", trimBlankEdges: false).ToArray();
        if (lines.Length == 0)
            return [];

        bool layered = false;
        foreach (string line in lines)
        {
            if (line.Contains(AdventureLayout.RoomLayerMark, StringComparison.Ordinal))
            {
                layered = true;
                break;
            }
        }

        int start = 0;
        int end = lines.Length;
        if (!layered)
        {
            while (start < end && string.IsNullOrWhiteSpace(lines[start]))
                start++;
        }

        while (end > start && string.IsNullOrWhiteSpace(lines[end - 1]))
            end--;
        if (start > 0 || end < lines.Length)
            lines = lines[start..end];
        if (lines.Length == 0)
            return [];

        var layers = new List<string[]>();
        var current = new List<string>();
        foreach (string line in lines)
        {
            if (line.Contains(AdventureLayout.RoomLayerMark, StringComparison.Ordinal))
            {
                layers.Add(current.ToArray());
                current.Clear();
                continue;
            }

            current.Add(line);
        }

        if (current.Count > 0 || layers.Count > 0)
            layers.Add(current.ToArray());

        return layers.ToArray();
    }

    /// <summary>Row that meets the ground. An unmarked picture uses its last row.</summary>
    public static int GroundRow(string[] lines)
    {
        int ground = Math.Max(0, lines.Length - 1);
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains(AdventureLayout.RoomGroundMark, StringComparison.Ordinal))
                ground = i;
        }

        return ground;
    }

    /// <summary>Column that sits on the room center. An unmarked picture uses the middle of its width.</summary>
    public static double CenterColumn(string[] lines, int sourceColumns)
    {
        int marked = MarkedCenterColumn(lines);
        if (marked >= 0)
            return marked;

        return Math.Max(1, sourceColumns) / 2.0;
    }

    /// <summary>Widest visible row across every depth plane.</summary>
    public static int SharedColumns(string[][] layers, Func<string, int> visibleLength)
    {
        int columns = 1;
        foreach (string[] layer in layers)
        {
            foreach (string line in layer)
                columns = Math.Max(columns, visibleLength(line));
        }

        return columns;
    }

    /// <summary>Tallest depth plane.</summary>
    public static int SharedRows(string[][] layers)
    {
        int rows = 0;
        foreach (string[] layer in layers)
            rows = Math.Max(rows, layer.Length);
        return rows;
    }

    /// <summary>Center mark from any plane, otherwise the middle of the shared width.</summary>
    public static double SharedCenterColumn(string[][] layers, int sourceColumns)
    {
        for (int layer = layers.Length - 1; layer >= 0; layer--)
        {
            int marked = MarkedCenterColumn(layers[layer]);
            if (marked >= 0)
                return marked;
        }

        return Math.Max(1, sourceColumns) / 2.0;
    }

    /// <summary>Ground mark from the near plane, then any other plane, otherwise the last shared row.</summary>
    public static int SharedGroundRow(string[][] layers, int sourceRows)
    {
        for (int layer = layers.Length - 1; layer >= 0; layer--)
        {
            int marked = MarkedGroundRow(layers[layer]);
            if (marked >= 0)
                return marked;
        }

        return Math.Max(0, sourceRows - 1);
    }

    /// <summary>True when any plane is marked as a floor.</summary>
    public static bool SharedFloor(string[][] layers)
    {
        foreach (string[] layer in layers)
        {
            if (IsFloor(layer))
                return true;
        }

        return false;
    }

    /// <summary>Pads a plane with blank rows so every layer shares one grid.</summary>
    public static string[] PadRows(string[] lines, int rows)
    {
        if (lines.Length >= rows)
            return lines;

        var padded = new string[rows];
        for (int i = 0; i < rows; i++)
            padded[i] = i < lines.Length ? lines[i] : "";
        return padded;
    }

    private static int MarkedCenterColumn(string[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            int column = VisibleColumnOf(lines[i], AdventureLayout.RoomCenterMark);
            if (column >= 0)
                return column;
        }

        return -1;
    }

    private static int MarkedGroundRow(string[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains(AdventureLayout.RoomGroundMark, StringComparison.Ordinal))
                return i;
        }

        return -1;
    }

    /// <summary>True when the picture is a floor plan. Unmarked pictures are facades.</summary>
    public static bool IsFloor(string[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Contains(AdventureLayout.RoomFloorMark, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    /// <summary>Visible column of <paramref name="mark"/>, or -1 when the line has no such mark.</summary>
    public static int VisibleColumnOf(string line, string mark)
    {
        int column = 0;
        for (int i = 0; i < line.Length;)
        {
            if (line.AsSpan(i).StartsWith(mark, StringComparison.Ordinal))
                return column;

            if (line[i] == '\x1b' && i + 1 < line.Length && line[i + 1] == '[')
            {
                i += 2;
                while (i < line.Length && line[i] != 'm')
                    i++;
                if (i < line.Length)
                    i++;
                continue;
            }

            column++;
            i++;
        }

        return -1;
    }
}
