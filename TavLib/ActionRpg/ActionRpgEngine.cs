using Tav.Models;

namespace Tav.ActionRpg;

public class ActionRpgEngine
{
    private const int MoveIntervalMs = 95;

    public (ActionRpgSession Session, ActionRpgArena Arena) CreateSession(
        Room room,
        ActionRpgDirection? enteredFrom)
    {
        (ActionRpgArena arena, int startX, int startY) = ActionRpgArena.Create(room, enteredFrom);
        return (new ActionRpgSession { PlayerX = startX, PlayerY = startY }, arena);
    }

    public void Tick(ActionRpgSession session, ActionRpgArena arena, int elapsedMs, IReadOnlySet<char> heldKeys)
    {
        if (session.StatusMessageMs > 0)
            session.StatusMessageMs = Math.Max(0, session.StatusMessageMs - elapsedMs);

        session.MoveCooldownMs = Math.Max(0, session.MoveCooldownMs - elapsedMs);
        if (session.MoveCooldownMs > 0)
            return;

        ActionRpgDirection? direction = ActionRpgDirectionExtensions.FromHeldKeys(heldKeys);
        if (direction is null)
            return;

        if (!TryStep(session, arena, direction.Value))
            return;

        session.MoveCooldownMs = MoveIntervalMs;
    }

    public bool TryMoveOnce(ActionRpgSession session, ActionRpgArena arena, ActionRpgDirection direction) =>
        TryStep(session, arena, direction);

    public bool TryRoomTransition(ActionRpgSession session, out char exitKey, out ActionRpgDirection enteredNext)
    {
        exitKey = default;
        enteredNext = default;
        if (session.PendingExitKey is not char pending)
            return false;

        exitKey = pending;
        enteredNext = ExitKeyToEnteredDirection(pending);
        session.PendingExitKey = null;
        return true;
    }

    private static bool TryStep(ActionRpgSession session, ActionRpgArena arena, ActionRpgDirection direction)
    {
        (int dx, int dy) = direction.ToDelta();

        int nextX = session.PlayerX + dx;
        int nextY = session.PlayerY + dy;
        if (!arena.IsWalkable(nextX, nextY))
            return false;

        if (dx != 0 && dy != 0)
        {
            if (!arena.IsWalkable(session.PlayerX + dx, session.PlayerY))
                return false;

            if (!arena.IsWalkable(session.PlayerX, session.PlayerY + dy))
                return false;
        }

        session.PlayerX = nextX;
        session.PlayerY = nextY;

        if (arena.ExitAt(nextX, nextY) is char exitKey)
            session.PendingExitKey = exitKey;

        return true;
    }

    private static ActionRpgDirection ExitKeyToEnteredDirection(char exitKey) =>
        char.ToLowerInvariant(exitKey) switch
        {
            'n' => ActionRpgDirection.South,
            's' => ActionRpgDirection.North,
            'e' => ActionRpgDirection.West,
            _ => ActionRpgDirection.East,
        };
}
