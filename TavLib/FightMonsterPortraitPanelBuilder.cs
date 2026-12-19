using System.Text;
using Tav.Models;
using Tav.Store;

namespace Tav;

/// <summary>Builds the fight UI right column: HP, portrait art from <see cref="IMonsterImageStore"/> (embedded ANSI in <c>res/monsters/*.ans</c>), name, gray thin frame.</summary>
public static class FightMonsterPortraitPanelBuilder
{
    public static string[] Build(
        ITerminal terminal,
        IMonsterImageStore monsterImages,
        int currentHp,
        Monster monster,
        bool silhouetteArt = false,
        int deathCrossPortraitArtRows = 0)
    {
        int outer = AdventureLayout.PortraitCardOuterWidth;
        int inner = AdventureLayout.PortraitCardInnerWidth;
        MonsterPortraitLayout laid = LayoutMonsterCard(
            terminal,
            monsterImages,
            currentHp,
            monster,
            silhouetteArt,
            inner);
        string[] cells = AdventureLayout.BuildPortraitPanelCells(terminal, laid.Lines, inner);
        int artRows = Math.Min(deathCrossPortraitArtRows, laid.ArtCount);
        if (artRows > 0 && cells.Length > laid.ArtStart)
            ApplyDeathCrossOverlay(terminal, cells, laid.ArtStart, artRows, inner);
        string[] boxed = AdventureLayout.WrapThinBoxAroundInnerRows(terminal, cells, outer);
        if (boxed.Length > 1)
            boxed[1] = AdventureLayout.HealthBarPinMark + boxed[1];
        return boxed;
    }

    /// <summary>
    /// Health bar stays on the first row. The picture, name, and threat stay together and sit in the
    /// middle of the space under the bar, with any extra room mostly above the picture.
    /// </summary>
    private static MonsterPortraitLayout LayoutMonsterCard(
        ITerminal terminal,
        IMonsterImageStore monsterImages,
        int currentHp,
        Monster monster,
        bool silhouetteArt,
        int innerWidth)
    {
        int target = AdventureLayout.PortraitCardInnerLineCount;
        string blank = AdventureLayout.CenterVisual(terminal, "", innerWidth);
        int shown = Math.Max(0, currentHp);
        string barLine = AdventureLayout.BuildHealthBar(
            terminal,
            shown,
            monster.HitPoints,
            innerWidth,
            pinToCardTop: true);
        var art = monsterImages.Lines(monster.Id)
            .Select(line => StyleMonsterPortraitLine(terminal, line, silhouetteArt))
            .ToList();
        const int chrome = 4;
        while (art.Count > target - chrome && art.Count > 0)
            art.RemoveAt(art.Count / 2);

        int pad = Math.Max(0, target - (chrome + art.Count));
        int below = pad / 2;
        int above = pad - below;
        var lines = new List<string>(target) { barLine };
        for (int i = 0; i < above; i++)
            lines.Add(blank);
        int artStart = lines.Count;
        lines.AddRange(art);
        lines.Add(blank);
        lines.Add(AdventureLayout.CenterVisual(terminal, terminal.Combat(monster.Name), innerWidth));
        lines.Add(AdventureLayout.CenterVisual(terminal, terminal.Muted($"Threat {monster.DifficultyRating}"), innerWidth));
        for (int i = 0; i < below; i++)
            lines.Add(blank);

        return new MonsterPortraitLayout
        {
            Lines = lines,
            ArtStart = artStart,
            ArtCount = art.Count,
        };
    }

    private class MonsterPortraitLayout
    {
        public List<string> Lines { get; init; } = [];
        public int ArtStart { get; init; }
        public int ArtCount { get; init; }
    }

    /// <summary>Same convention as <see cref="InventoryManipulativePortraitPanelBuilder"/>: embedded SGR in <c>.ans</c> lines when ANSI is on; strip for plain output.</summary>
    private static string StyleMonsterPortraitLine(ITerminal terminal, string line, bool silhouetteArt)
    {
        string body = terminal.UseAnsi ? line : terminal.StripAnsi(line);
        return silhouetteArt
            ? terminal.Silhouette(body)
            : terminal.PortraitArt(body);
    }

    /// <summary>Very dim dark red X on both diagonals across the art block; non-X glyphs muted so the body stays visible underneath.</summary>
    private static void ApplyDeathCrossOverlay(
        ITerminal terminal,
        string[] panel,
        int artStartIndex,
        int artRowCount,
        int panelOuter)
    {
        if (artRowCount <= 0)
            return;

        for (int r = 0; r < artRowCount; r++)
        {
            int idx = artStartIndex + r;
            if (idx < panel.Length)
                panel[idx] = OverlayDeathCrossOnPanelLine(terminal, panel[idx], r, artRowCount, panelOuter);
        }
    }

    private static bool VisibleCellOnDeathCross(int row, int col, int artRows, int cols)
    {
        if (cols <= 1)
            return col == 0;
        if (artRows <= 1)
            return col >= cols / 5 && col < cols - cols / 5;

        int backslashCol = (int)Math.Round((double)row * (cols - 1) / (artRows - 1));
        int forwardCol = (int)Math.Round((cols - 1) - (double)row * (cols - 1) / (artRows - 1));
        const int thickness = 2;
        return Math.Abs(col - backslashCol) <= thickness
               || Math.Abs(col - forwardCol) <= thickness;
    }

    private static string OverlayDeathCrossOnPanelLine(
        ITerminal terminal,
        string panelLine,
        int rowInArt,
        int artRows,
        int outer)
    {
        string plain = terminal.StripAnsi(panelLine);
        if (plain.Length > outer)
            plain = plain[..outer];
        plain = plain.PadRight(outer);

        var sb = new StringBuilder();
        for (int c = 0; c < outer; c++)
        {
            if (VisibleCellOnDeathCross(rowInArt, c, artRows, outer))
            {
                sb.Append(terminal.CombatDark("X"));
                continue;
            }

            char ch = plain[c];
            if (ch == ' ')
                sb.Append(' ');
            else
                sb.Append(terminal.Muted(ch.ToString()));
        }

        return sb.ToString();
    }
}
