using Tav.Models;

namespace Tav.ActionRpg;

public class ActionRpgArena
{
    public const int Width = 23;
    public const int Height = 13;

    private readonly bool[,] _walkable;
    private readonly char?[,] _exitAt;

    private ActionRpgArena(bool[,] walkable, char?[,] exitAt)
    {
        _walkable = walkable;
        _exitAt = exitAt;
    }

    public bool IsWalkable(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height)
            return false;

        return _walkable[y, x];
    }

    public char? ExitAt(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height)
            return null;

        return _exitAt[y, x];
    }

    public static (ActionRpgArena Arena, float StartX, float StartY) Create(Room room, ActionRpgDirection? enteredFrom)
    {
        var walkable = new bool[Height, Width];
        var exitAt = new char?[Height, Width];

        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                bool edge = x == 0 || y == 0 || x == Width - 1 || y == Height - 1;
                if (!edge)
                {
                    walkable[y, x] = true;
                    continue;
                }

                walkable[y, x] = false;
            }
        }

        int midX = Width / 2;
        int midY = Height / 2;

        if (HasExit(room, 'n'))
            MarkDoor(walkable, exitAt, midX, 0, 'n');

        if (HasExit(room, 's'))
            MarkDoor(walkable, exitAt, midX, Height - 1, 's');

        if (HasExit(room, 'w'))
            MarkDoor(walkable, exitAt, 0, midY, 'w');

        if (HasExit(room, 'e'))
            MarkDoor(walkable, exitAt, Width - 1, midY, 'e');

        (int sx, int sy) = enteredFrom switch
        {
            ActionRpgDirection.North => (midX, 1),
            ActionRpgDirection.South => (midX, Height - 2),
            ActionRpgDirection.West => (1, midY),
            ActionRpgDirection.East => (Width - 2, midY),
            _ => (midX, midY),
        };

        float startX = sx;
        float startY = sy;

        return (new ActionRpgArena(walkable, exitAt), startX, startY);
    }

    private static void MarkDoor(bool[,] walkable, char?[,] exitAt, int x, int y, char exitKey)
    {
        walkable[y, x] = true;
        exitAt[y, x] = exitKey;
    }

    private static bool HasExit(Room room, char direction) =>
        room.Exits is not null &&
        room.Exits.ContainsKey(direction.ToString());

    public char RenderTile(int x, int y, bool isPlayer)
    {
        if (isPlayer)
            return '@';

        if (!IsWalkable(x, y))
            return '#';

        if (ExitAt(x, y) is not null)
            return '+';

        return '.';
    }
}
