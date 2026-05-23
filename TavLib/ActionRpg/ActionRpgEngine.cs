using Tav.Models;

namespace Tav.ActionRpg;

public class ActionRpgEngine
{
    private const float MoveSpeed = 7.5f;

    public (ActionRpgSession Session, ActionRpgArena Arena) CreateSession(
        Room room,
        ActionRpgDirection? enteredFrom)
    {
        (ActionRpgArena arena, float startX, float startY) = ActionRpgArena.Create(room, enteredFrom);
        return (new ActionRpgSession { PlayerX = startX, PlayerY = startY }, arena);
    }

    public void Tick(ActionRpgSession session, ActionRpgArena arena, int elapsedMs, IReadOnlySet<char> heldKeys)
    {
        if (session.StatusMessageMs > 0)
            session.StatusMessageMs = Math.Max(0, session.StatusMessageMs - elapsedMs);

        session.MoveCooldownMs = Math.Max(0, session.MoveCooldownMs - elapsedMs);

        ActionRpgDirection? direction = ActionRpgDirectionExtensions.FromHeldKeys(heldKeys);
        if (direction is null)
            return;

        float dt = elapsedMs / 1000f;
        float dist = MoveSpeed * dt;

        (int dx, int dy) = direction.Value.ToDelta();
        float vx = dx;
        float vy = dy;
        float len = MathF.Sqrt(vx * vx + vy * vy);
        if (len > 0.001f)
        {
            vx /= len;
            vy /= len;
        }

        float mx = vx * dist;
        float my = vy * dist;

        ApplyMovement(session, arena, mx, my);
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

    private static void ApplyMovement(ActionRpgSession session, ActionRpgArena arena, float mx, float my)
    {
        float px = session.PlayerX;
        float py = session.PlayerY;

        if (mx != 0f)
        {
            float tx = px + mx;
            int testX = (int)(tx + 0.5f);
            int testY = (int)(py + 0.5f);
            if (!arena.IsWalkable(testX, testY))
            {
                int curX = (int)(px + 0.5f);
                tx = mx > 0
                    ? MathF.Min(tx, curX + 0.5f - 0.001f)
                    : MathF.Max(tx, curX - 0.5f + 0.001f);
            }
            px = tx;
        }

        if (my != 0f)
        {
            float ty = py + my;
            int testX = (int)(px + 0.5f);
            int testY = (int)(ty + 0.5f);
            if (!arena.IsWalkable(testX, testY))
            {
                int curY = (int)(py + 0.5f);
                ty = my > 0
                    ? MathF.Min(ty, curY + 0.5f - 0.001f)
                    : MathF.Max(ty, curY - 0.5f + 0.001f);
            }
            py = ty;
        }

        session.PlayerX = px;
        session.PlayerY = py;

        int cx = (int)(px + 0.5f);
        int cy = (int)(py + 0.5f);
        session.PendingExitKey = arena.ExitAt(cx, cy);
    }

    private static bool TryStep(ActionRpgSession session, ActionRpgArena arena, ActionRpgDirection direction)
    {
        (int dx, int dy) = direction.ToDelta();

        int px = (int)(session.PlayerX + 0.5f);
        int py = (int)(session.PlayerY + 0.5f);

        int nextX = px + dx;
        int nextY = py + dy;
        if (!arena.IsWalkable(nextX, nextY))
            return false;

        if (dx != 0 && dy != 0)
        {
            if (!arena.IsWalkable(px + dx, py))
                return false;

            if (!arena.IsWalkable(px, py + dy))
                return false;
        }

        session.PlayerX = nextX;
        session.PlayerY = nextY;

        session.PendingExitKey = arena.ExitAt(nextX, nextY);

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
