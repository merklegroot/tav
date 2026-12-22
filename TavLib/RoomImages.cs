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
}
