using Shouldly;
using Tav;
using Tav.Models;
using Xunit;

namespace Tav.Tests;

public class PlayerHealthBarTests
{
    [Fact]
    public void BuildHealthBar_matches_monster_portrait_style_at_partial_hp()
    {
        ITerminal terminal = new Terminal(new ConsoleWrapper());

        string bar = AdventureLayout.BuildHealthBar(terminal, 5, 6);

        terminal.StripAnsi(bar).ShouldBe("████████████");
    }

    [Fact]
    public void BuildTitleBarFirstRow_aligns_health_bar_above_hp()
    {
        ITerminal terminal = new Terminal(new ConsoleWrapper());
        var state = NewState(5, 6);

        string row1 = AdventureLayout.BuildTitleBarFirstRow(
            terminal,
            "== Adventure Game ==",
            state,
            AdventureLayout.ScreenWidth,
            equippedArmorRating: 0);
        string row2 = AdventureLayout.BuildTitleBarSecondRow(
            terminal,
            state,
            AdventureLayout.ScreenWidth,
            equippedArmorRating: 0);

        string plain1 = terminal.StripAnsi(row1);
        string plain2 = terminal.StripAnsi(row2);
        int barStart = plain1.IndexOf('█');
        int hpStart = plain2.IndexOf("HP:", StringComparison.Ordinal);
        barStart.ShouldBe(hpStart);
    }

    [Fact]
    public void BuildTitleBarFirstRow_puts_health_bar_on_the_stats_row()
    {
        ITerminal terminal = new Terminal(new ConsoleWrapper());
        var state = NewState(5, 6);

        string row = AdventureLayout.BuildTitleBarFirstRow(
            terminal,
            "== Adventure Game ==",
            state,
            AdventureLayout.ScreenWidth,
            equippedArmorRating: 0);

        terminal.VisibleLength(row).ShouldBe(AdventureLayout.ScreenWidth);
        terminal.StripAnsi(row).ShouldContain("████████████");
        terminal.StripAnsi(row).ShouldStartWith("== Adventure Game ==");
    }

    [Fact]
    public void BuildTitleBarSecondRow_puts_hp_and_stats_on_their_own_row()
    {
        ITerminal terminal = new Terminal(new ConsoleWrapper());
        var state = NewState(5, 6);

        string row = AdventureLayout.BuildTitleBarSecondRow(terminal, state, AdventureLayout.ScreenWidth, equippedArmorRating: 0);

        terminal.VisibleLength(row).ShouldBe(AdventureLayout.ScreenWidth);
        terminal.StripAnsi(row).ShouldContain("HP: 5/6");
        terminal.StripAnsi(row).ShouldContain("Gold:");
    }

    private static GameState NewState(int hp, int maxHp)
    {
        var room = new Room
        {
            Id = "test_room",
            Name = "Test",
            Description = "Test room.",
            IsInitialRoom = true,
        };
        return new GameState(room, []) { HitPoints = hp, MaxHitPoints = maxHp };
    }
}
