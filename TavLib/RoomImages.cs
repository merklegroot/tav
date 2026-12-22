namespace Tav;

/// <summary>ANSI pictures for rooms that have their own <c>res/rooms/{id}.ans</c> file.</summary>
public static class RoomImages
{
    public static string[] Lines(string roomId)
    {
        if (string.IsNullOrWhiteSpace(roomId))
            return [];

        return EmbeddedImgTxtResource.ReadLines(roomId.Trim(), "rooms").ToArray();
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
}
