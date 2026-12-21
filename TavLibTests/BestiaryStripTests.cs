using Xunit;

namespace Tav.Tests;

public class BestiaryStripTests
{
    [Fact]
    public void Six_creatures_keep_their_names_and_a_full_row_of_cards()
    {
        BestiaryStrip strip = AdventureLayout.FitBestiaryStrip(6);

        Assert.Equal(6, strip.CardsPerRow);
        Assert.Equal(1, strip.CardRows);
        Assert.Equal(6, strip.Cards);
        Assert.Equal(6, strip.ListLines);
        Assert.True(AdventureLayout.BestiaryCardColumns < AdventureLayout.PortraitCardOuterWidth);
        Assert.True(AdventureLayout.BestiaryCardRows < AdventureLayout.PortraitCardInnerLineCount + 2);
        Assert.True(2 + strip.ListLines + strip.CardRows * AdventureLayout.BestiaryCardRows <= AdventureLayout.ScreenRows);
    }

    [Fact]
    public void Seven_creatures_keep_every_name_and_page_the_cards()
    {
        BestiaryStrip strip = AdventureLayout.FitBestiaryStrip(7);

        Assert.Equal(7, strip.ListLines);
        Assert.Equal(6, strip.Cards);
        Assert.True(strip.Cards < 7);
        Assert.True(2 + strip.ListLines + strip.CardRows * AdventureLayout.BestiaryCardRows <= AdventureLayout.ScreenRows);
    }

    [Fact]
    public void A_short_list_still_shows_every_card()
    {
        BestiaryStrip strip = AdventureLayout.FitBestiaryStrip(2);

        Assert.Equal(2, strip.Cards);
        Assert.Equal(2, strip.ListLines);
        Assert.Equal(1, strip.CardRows);
    }
}
