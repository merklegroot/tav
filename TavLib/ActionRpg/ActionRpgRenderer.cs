using Tav.Models;

namespace Tav.ActionRpg;

public static class ActionRpgRenderer
{
    public static void DrawFrame(
        ITerminal terminal,
        IConsoleWrapper console,
        GameState state,
        Room room,
        ActionRpgSession session,
        ActionRpgArena arena,
        int equippedArmorRating)
    {
        int screenWidth = AdventureLayout.ScreenWidth;
        int arenaLeft = Math.Max(0, (screenWidth - ActionRpgArena.Width) / 2);

        int playerCellX = (int)(session.PlayerX + 0.5f);
        int playerCellY = (int)(session.PlayerY + 0.5f);

        bool useSmoothOverlay = console.SupportsSubCellPlayer;

        var arenaLines = new List<string>(ActionRpgArena.Height);
        for (int y = 0; y < ActionRpgArena.Height; y++)
        {
            var row = new char[ActionRpgArena.Width];
            for (int x = 0; x < ActionRpgArena.Width; x++)
            {
                bool isPlayerCell = x == playerCellX && y == playerCellY;
                // When the host can draw a sub-cell player overlay we leave the cell empty
                // (background tile only) so the smooth glyph can be composited on top without
                // a duplicate baked '@' in the character grid.
                bool bakePlayer = isPlayerCell && !useSmoothOverlay;
                row[x] = arena.RenderTile(x, y, bakePlayer);
            }

            string plain = new string(row);
            string styled = StyleArenaLine(terminal, plain);
            arenaLines.Add(new string(' ', arenaLeft) + styled);
        }

        // Tell a graphical host where the live player is so it can draw the glyph at fractional offset.
        console.SetActionRpgOverlay(
            useSmoothOverlay ? session.PlayerX : null,
            useSmoothOverlay ? session.PlayerY : null,
            ActionRpgArena.Width,
            ActionRpgArena.Height,
            arenaLeft);

        string desc = AdventureLayout.Truncate(room.Description, AdventureLayout.LeftColumnWidth);
        var bodyLines = new List<string>
        {
            terminal.Accent(room.Name),
            terminal.Muted(desc),
            "",
        };
        bodyLines.AddRange(arenaLines);
        bodyLines.Add("");

        if (session.StatusMessageMs > 0 && !string.IsNullOrEmpty(session.StatusMessage))
            bodyLines.Add(terminal.Ok(session.StatusMessage));

        bodyLines.Add(
            terminal.Muted("WASD move · Tab/Esc switch mode · Q quit"));

        int rowCount = 2 + bodyLines.Count;
        var buffer = ScreenBuffer.ForGameLayout(rowCount, terminal, console);
        buffer.DrawText(
            0,
            0,
            AdventureLayout.BuildTitleBarFirstRow(
                terminal,
                "== Explore ==",
                state,
                screenWidth,
                equippedArmorRating));
        buffer.DrawText(
            0,
            1,
            AdventureLayout.BuildTitleBarSecondRow(terminal, state, screenWidth, equippedArmorRating));

        for (int i = 0; i < bodyLines.Count; i++)
            buffer.DrawText(0, 2 + i, bodyLines[i]);

        buffer.RenderToConsole();
    }

    private static string StyleArenaLine(ITerminal terminal, string plain)
    {
        if (!terminal.UseAnsi)
            return plain;

        var sb = new System.Text.StringBuilder();
        foreach (char ch in plain)
        {
            string styled = ch switch
            {
                '@' => terminal.Accent("@"),
                '+' => terminal.Warn("+"),
                '#' => terminal.Border("#"),
                _ => terminal.Muted(ch.ToString()),
            };
            sb.Append(styled);
        }

        return sb.ToString();
    }
}
