using Tav;
using Xunit;

namespace Tav.Tests;

public class AnsiArtTests
{
    [Fact]
    public void Parse_keeps_glyphs_and_colors_through_a_save()
    {
        string[] source =
        [
            "\x1b[90m  /\\\x1b[0m",
            "\x1b[90m |\x1b[31m░░\x1b[90m|\x1b[0m",
            "\x1b[2m dim\x1b[0m",
        ];

        AnsiPicture picture = AnsiPicture.Parse(source);
        AnsiPicture again = AnsiPicture.Parse(ReadLines(picture.ToFileText()));

        Assert.Equal(picture.Height, again.Height);
        for (int y = 0; y < picture.Height; y++)
        {
            for (int x = 0; x < picture.Rows[y].Count; x++)
            {
                if (picture.Rows[y][x].Glyph == ' ' && x >= VisibleEnd(picture.Rows[y]))
                    continue;

                Assert.Equal(picture.Rows[y][x].Glyph, again.Rows[y][x].Glyph);
                Assert.Equal(picture.Rows[y][x].ColorCode, again.Rows[y][x].ColorCode);
                Assert.Equal(picture.Rows[y][x].Dim, again.Rows[y][x].Dim);
            }
        }
    }

    [Fact]
    public void Parse_keeps_the_ground_row_through_a_save()
    {
        string[] source =
        [
            "roof",
            AdventureLayout.RoomGroundMark + "\x1b[90msill\x1b[0m",
            "water",
        ];

        AnsiPicture picture = AnsiPicture.Parse(source);
        Assert.Equal(1, picture.GroundRow);

        string saved = picture.ToFileText();
        Assert.Contains(AdventureLayout.RoomGroundMark, saved, StringComparison.Ordinal);
        AnsiPicture again = AnsiPicture.Parse(ReadLines(saved));
        Assert.Equal(1, again.GroundRow);
        Assert.Equal('s', again.Rows[1][0].Glyph);
    }

    [Fact]
    public void Parse_keeps_the_center_column_through_a_save()
    {
        string[] source =
        [
            "roof",
            AdventureLayout.RoomGroundMark + "si" + AdventureLayout.RoomCenterMark + "ll",
            "water",
        ];

        AnsiPicture picture = AnsiPicture.Parse(source);
        Assert.Equal(2, picture.CenterColumn);

        string saved = picture.ToFileText();
        Assert.Contains(AdventureLayout.RoomCenterMark, saved, StringComparison.Ordinal);
        AnsiPicture again = AnsiPicture.Parse(ReadLines(saved));
        Assert.Equal(2, again.CenterColumn);
        Assert.Equal('s', again.Rows[1][0].Glyph);
        Assert.Equal('l', again.Rows[1][2].Glyph);
    }

    [Fact]
    public void Source_root_is_the_repo_resource_folder()
    {
        string? root = AnsiSource.FindResRoot();
        Assert.False(string.IsNullOrEmpty(root));
        Assert.True(File.Exists(Path.Combine(root!, "title.ans")));
    }

    private static int VisibleEnd(List<AnsiCell> row)
    {
        int end = row.Count;
        while (end > 0 && row[end - 1].Glyph == ' ')
            end--;
        return end;
    }

    private static IEnumerable<string> ReadLines(string text)
    {
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) is not null)
            yield return line;
    }
}
