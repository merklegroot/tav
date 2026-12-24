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
    public void Parse_keeps_a_floor_picture_through_a_save()
    {
        string[] source =
        [
            AdventureLayout.RoomFloorMark + "yard",
            AdventureLayout.RoomGroundMark + "sill",
        ];

        AnsiPicture picture = AnsiPicture.Parse(source);
        Assert.True(picture.Floor);
        Assert.Equal('y', picture.Rows[0][0].Glyph);

        string saved = picture.ToFileText();
        Assert.Contains(AdventureLayout.RoomFloorMark, saved, StringComparison.Ordinal);
        AnsiPicture again = AnsiPicture.Parse(ReadLines(saved));
        Assert.True(again.Floor);
        Assert.Equal('y', again.Rows[0][0].Glyph);
        Assert.False(AnsiPicture.Parse(["roof", "wall"]).Floor);
    }

    [Fact]
    public void Parse_keeps_depth_layers_through_a_save()
    {
        string[] source =
        [
            "far arch",
            AdventureLayout.RoomLayerMark,
            "portcullis",
            AdventureLayout.RoomLayerMark,
            AdventureLayout.RoomGroundMark + "near towers",
        ];

        AnsiPicture picture = AnsiPicture.Parse(source);
        Assert.Equal(2, picture.BehindLayers.Count);
        Assert.Equal('f', picture.BehindLayers[0].Rows[0][0].Glyph);
        Assert.Equal('p', picture.BehindLayers[1].Rows[0][0].Glyph);
        Assert.Equal('n', picture.Rows[0][0].Glyph);
        Assert.Equal(0, picture.GroundRow);

        string saved = picture.ToFileText();
        Assert.Contains(AdventureLayout.RoomLayerMark, saved, StringComparison.Ordinal);
        AnsiPicture again = AnsiPicture.Parse(ReadLines(saved));
        Assert.Equal(2, again.BehindLayers.Count);
        Assert.Equal('f', again.BehindLayers[0].Rows[0][0].Glyph);
        Assert.Equal('p', again.BehindLayers[1].Rows[0][0].Glyph);
        Assert.Equal('n', again.Rows[0][0].Glyph);
        Assert.Equal(0, again.GroundRow);
        Assert.Equal(3, picture.LayerCount);
        Assert.Equal('f', picture.LayerAt(0).Rows[0][0].Glyph);
        Assert.Equal('p', picture.LayerAt(1).Rows[0][0].Glyph);
        Assert.Equal('n', picture.LayerAt(2).Rows[0][0].Glyph);
    }

    [Fact]
    public void Copy_and_paste_keep_glyphs_and_colors()
    {
        AnsiPicture picture = AnsiPicture.Parse(
        [
            "\x1b[90mab\x1b[0m",
            "\x1b[31mcd\x1b[0m",
        ]);

        AnsiClip clip = picture.CopyRect(0, 0, 2, 2);
        picture.PasteClip(2, 1, clip);

        Assert.Equal('a', picture.Rows[1][2].Glyph);
        Assert.Equal(90, picture.Rows[1][2].ColorCode);
        Assert.Equal('d', picture.Rows[2][3].Glyph);
        Assert.Equal(31, picture.Rows[2][3].ColorCode);
        Assert.Equal('c', picture.Rows[1][0].Glyph);
    }

    [Fact]
    public void Move_relocates_a_block_and_clears_the_source()
    {
        AnsiPicture picture = AnsiPicture.Parse(
        [
            "ab..",
            "cd..",
            "....",
        ]);

        picture.MoveRect(0, 0, 2, 2, 2, 1);

        Assert.Equal(' ', picture.Rows[0][0].Glyph);
        Assert.Equal(' ', picture.Rows[1][1].Glyph);
        Assert.Equal('a', picture.Rows[1][2].Glyph);
        Assert.Equal('b', picture.Rows[1][3].Glyph);
        Assert.Equal('c', picture.Rows[2][2].Glyph);
        Assert.Equal('d', picture.Rows[2][3].Glyph);
    }

    [Fact]
    public void Move_keeps_cells_when_the_destination_overlaps_the_source()
    {
        AnsiPicture picture = AnsiPicture.Parse(["abcd"]);

        picture.MoveRect(0, 0, 3, 1, 1, 0);

        Assert.Equal(' ', picture.Rows[0][0].Glyph);
        Assert.Equal('a', picture.Rows[0][1].Glyph);
        Assert.Equal('b', picture.Rows[0][2].Glyph);
        Assert.Equal('c', picture.Rows[0][3].Glyph);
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
