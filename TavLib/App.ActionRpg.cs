using Tav.ActionRpg;
using Tav.Models;

namespace Tav;

public partial class App
{
    private const int ActionRpgFrameMs = 55;

    /// <returns><see langword="true"/> when the game should exit; <see langword="false"/> to switch to classic adventure mode.</returns>
    private bool RunActionRpg(
        IReadOnlyDictionary<string, Room> roomsById,
        IReadOnlyDictionary<string, Monster> _,
        bool snapshotExitAfterFirstFrame)
    {
        var engine = new ActionRpgEngine();
        (ActionRpgSession session, ActionRpgArena arena) =
            engine.CreateSession(state.CurrentRoom, enteredFrom: null);
        var heldKeys = new HashSet<char>();
        var lastFrame = DateTime.UtcNow;

        ActionRpgRenderer.DrawFrame(
            terminal,
            console,
            state,
            state.CurrentRoom,
            session,
            arena,
            EquippedArmorRating(state));

        if (snapshotExitAfterFirstFrame)
        {
            state.ShouldExit = true;
            console.FlushOutput();
            return true;
        }

        if (console.IsInputRedirected)
            return RunActionRpgRedirected(engine, roomsById);

        while (!state.ShouldExit)
        {
            if (state.GameWon)
            {
                PrintVictoryScreen(state);
                PauseForContinue();
                return true;
            }

            var now = DateTime.UtcNow;
            int elapsed = (int)Math.Min(250, (now - lastFrame).TotalMilliseconds);
            lastFrame = now;

            switch (DrainActionRpgInput(heldKeys))
            {
                case ActionRpgInputResult.SwitchToClassic:
                    return false;
                case ActionRpgInputResult.Quit:
                    state.ShouldExit = true;
                    return true;
            }

            engine.Tick(session, arena, elapsed, heldKeys);

            if (engine.TryRoomTransition(session, out char exitKey, out ActionRpgDirection enteredNext)
                && state.CurrentRoom.Exits is not null
                && state.CurrentRoom.Exits.TryGetValue(exitKey.ToString(), out string? nextRoomId)
                && roomsById.TryGetValue(nextRoomId.ToLowerInvariant(), out Room? nextRoom))
            {
                state.CurrentRoom = nextRoom;
                (session, arena) = engine.CreateSession(nextRoom, enteredNext);
                heldKeys.Clear();
                session.StatusMessage = nextRoom.Name;
                session.StatusMessageMs = 1200;
            }

            ActionRpgRenderer.DrawFrame(
                terminal,
                console,
                state,
                state.CurrentRoom,
                session,
                arena,
                EquippedArmorRating(state));

            Thread.Sleep(ActionRpgFrameMs);
        }

        return true;
    }

    private bool RunActionRpgRedirected(ActionRpgEngine engine, IReadOnlyDictionary<string, Room> roomsById)
    {
        (ActionRpgSession session, ActionRpgArena arena) =
            engine.CreateSession(state.CurrentRoom, enteredFrom: null);

        while (!state.ShouldExit)
        {
            if (console.IsInputRedirected)
            {
                var line = console.ReadLine();
                if (line is null)
                {
                    state.ShouldExit = true;
                    return true;
                }

                if (string.IsNullOrWhiteSpace(line))
                    continue;

                string trimmed = line.Trim();
                if (IsClassicExploreModeInput(trimmed))
                    return false;

                char normalized = char.ToLowerInvariant(trimmed[0]);
                if (normalized is 'q' or 'x')
                {
                    state.ShouldExit = true;
                    return true;
                }

                ActionRpgDirection? direction = ActionRpgDirectionExtensions.FromMovementKey(normalized);
                if (direction is ActionRpgDirection moveDirection)
                    engine.TryMoveOnce(session, arena, moveDirection);
            }
            else
            {
                var input = ReadInputChar();
                var normalized = char.ToLowerInvariant(input);
                if (normalized is 'q' or 'x')
                {
                    state.ShouldExit = true;
                    return true;
                }

                ActionRpgDirection? direction = ActionRpgDirectionExtensions.FromMovementKey(normalized);
                if (direction is ActionRpgDirection moveDirection)
                    engine.TryMoveOnce(session, arena, moveDirection);
            }

            if (engine.TryRoomTransition(session, out char exitKey, out ActionRpgDirection enteredNext)
                && state.CurrentRoom.Exits is not null
                && state.CurrentRoom.Exits.TryGetValue(exitKey.ToString(), out string? nextRoomId)
                && roomsById.TryGetValue(nextRoomId.ToLowerInvariant(), out Room? nextRoom))
            {
                state.CurrentRoom = nextRoom;
                (session, arena) = engine.CreateSession(nextRoom, enteredNext);
            }

            ActionRpgRenderer.DrawFrame(
                terminal,
                console,
                state,
                state.CurrentRoom,
                session,
                arena,
                EquippedArmorRating(state));
        }

        return true;
    }

    private enum ActionRpgInputResult
    {
        None,
        SwitchToClassic,
        Quit,
    }

    private ActionRpgInputResult DrainActionRpgInput(HashSet<char> heldKeys)
    {
        heldKeys.Clear();
        ActionRpgInputResult result = ActionRpgInputResult.None;

        while (true)
        {
            ConsoleKeyInfo? key = console.TryReadKey(intercept: true);
            if (key is null)
                break;

            if (key.Value.Key == ConsoleKey.Tab)
                return ActionRpgInputResult.SwitchToClassic;

            if (key.Value.Key == ConsoleKey.Escape)
                return ActionRpgInputResult.SwitchToClassic;

            char c = char.ToLowerInvariant(key.Value.KeyChar);
            if (c == '\0')
                continue;

            if (c is 'q' or 'x')
                return ActionRpgInputResult.Quit;

            if (c is 'w' or 'a' or 's' or 'd')
                heldKeys.Add(c);
        }

        console.MergeHeldMovementKeys(heldKeys);
        return result;
    }
}
