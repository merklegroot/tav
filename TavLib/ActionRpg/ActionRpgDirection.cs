namespace Tav.ActionRpg;

public enum ActionRpgDirection
{
    North,
    East,
    South,
    West,
}

public static class ActionRpgDirectionExtensions
{
    public static ActionRpgDirection Opposite(this ActionRpgDirection direction) =>
        direction switch
        {
            ActionRpgDirection.North => ActionRpgDirection.South,
            ActionRpgDirection.East => ActionRpgDirection.West,
            ActionRpgDirection.South => ActionRpgDirection.North,
            _ => ActionRpgDirection.East,
        };

    public static char ToExitKey(this ActionRpgDirection direction) =>
        direction switch
        {
            ActionRpgDirection.North => 'n',
            ActionRpgDirection.East => 'e',
            ActionRpgDirection.South => 's',
            _ => 'w',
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
}
