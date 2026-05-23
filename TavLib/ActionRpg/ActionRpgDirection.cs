namespace Tav.ActionRpg;

public enum ActionRpgDirection
{
    North,
    NorthEast,
    East,
    SouthEast,
    South,
    SouthWest,
    West,
    NorthWest,
}

public static class ActionRpgDirectionExtensions
{
    public static ActionRpgDirection Opposite(this ActionRpgDirection direction) =>
        direction switch
        {
            ActionRpgDirection.North => ActionRpgDirection.South,
            ActionRpgDirection.NorthEast => ActionRpgDirection.SouthWest,
            ActionRpgDirection.East => ActionRpgDirection.West,
            ActionRpgDirection.SouthEast => ActionRpgDirection.NorthWest,
            ActionRpgDirection.South => ActionRpgDirection.North,
            ActionRpgDirection.SouthWest => ActionRpgDirection.NorthEast,
            ActionRpgDirection.West => ActionRpgDirection.East,
            _ => ActionRpgDirection.SouthEast,
        };

    public static char ToExitKey(this ActionRpgDirection direction) =>
        direction switch
        {
            ActionRpgDirection.North => 'n',
            ActionRpgDirection.NorthEast => 'n',
            ActionRpgDirection.East => 'e',
            ActionRpgDirection.SouthEast => 's',
            ActionRpgDirection.South => 's',
            ActionRpgDirection.SouthWest => 's',
            ActionRpgDirection.West => 'w',
            _ => 'n',
        };

    public static (int dx, int dy) ToDelta(this ActionRpgDirection direction) =>
        direction switch
        {
            ActionRpgDirection.North => (0, -1),
            ActionRpgDirection.NorthEast => (1, -1),
            ActionRpgDirection.East => (1, 0),
            ActionRpgDirection.SouthEast => (1, 1),
            ActionRpgDirection.South => (0, 1),
            ActionRpgDirection.SouthWest => (-1, 1),
            ActionRpgDirection.West => (-1, 0),
            _ => (-1, -1),
        };

    public static ActionRpgDirection? FromMovementKey(char key) =>
        char.ToLowerInvariant(key) switch
        {
            'w' or 'n' => ActionRpgDirection.North,
            'd' or 'e' => ActionRpgDirection.East,
            's' => ActionRpgDirection.South,
            'a' => ActionRpgDirection.West,
            _ => null,
        };

    public static ActionRpgDirection? FromHeldKeys(IReadOnlySet<char> heldKeys)
    {
        bool up = heldKeys.Contains('w');
        bool down = heldKeys.Contains('s');
        bool left = heldKeys.Contains('a');
        bool right = heldKeys.Contains('d');

        if (up && !down && right && !left)
            return ActionRpgDirection.NorthEast;

        if (up && !down && left && !right)
            return ActionRpgDirection.NorthWest;

        if (down && !up && right && !left)
            return ActionRpgDirection.SouthEast;

        if (down && !up && left && !right)
            return ActionRpgDirection.SouthWest;

        foreach (char key in new[] { 'w', 'a', 's', 'd' })
        {
            if (heldKeys.Contains(key))
                return FromMovementKey(key);
        }

        return null;
    }
}
