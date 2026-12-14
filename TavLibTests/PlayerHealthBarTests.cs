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

        terminal.StripAnsi(bar).ShouldBe("██HP: 5/6███");
    }

    [Fact]
    public void BuildTitleBarFirstRow_puts_title_bar_and_stats_on_the_top_line()
    {
        ITerminal terminal = new Terminal(new ConsoleWrapper());
        var state = NewState(5, 6);

        string row = AdventureLayout.BuildTitleBarFirstRow(
            terminal,
            "== Adventure Game ==",
            state,
            AdventureLayout.ScreenWidth,
            equippedArmorRating: 3);
        string plain = terminal.StripAnsi(row);

        plain.ShouldStartWith("== Adventure Game ==");
        plain.ShouldContain("██HP: 5/6███");
        plain.ShouldNotContain("███ HP:");
        plain.ShouldContain("Gold:");
        plain.TrimEnd().ShouldEndWith("Armor 3");
        plain.IndexOf("== Adventure Game ==", StringComparison.Ordinal)
            .ShouldBeLessThan(plain.IndexOf('█'));

        string adventure = terminal.StripAnsi(
            AdventureLayout.BuildAdventureTitleRow(
                terminal, state, AdventureLayout.ScreenWidth, equippedArmorRating: 3));
        adventure.ShouldStartWith("Test");
        adventure.ShouldNotContain("Adventure Game");
    }

    [Fact]
    public void BuildTitleBarSecondRow_is_blank_under_the_top_line()
    {
        ITerminal terminal = new Terminal(new ConsoleWrapper());
        var state = NewState(5, 6);

        string first = AdventureLayout.BuildTitleBarFirstRow(
            terminal, "== Adventure Game ==", state, AdventureLayout.ScreenWidth, equippedArmorRating: 0);
        string second = AdventureLayout.BuildTitleBarSecondRow(
            terminal, state, AdventureLayout.ScreenWidth, equippedArmorRating: 0);

        second.Trim().ShouldBeEmpty();
        terminal.VisibleLength(second).ShouldBe(terminal.VisibleLength(first));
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
