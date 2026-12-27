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
                Assert.Equal(picture.Rows[y][x].Color256, again.Rows[y][x].Color256);
                Assert.Equal(picture.Rows[y][x].Dim, again.Rows[y][x].Dim);
            }
        }
    }

    [Fact]
    public void Flood_fill_recolors_a_matching_region()
    {
        AnsiPicture picture = AnsiPicture.Parse(
        [
            "\x1b[90m██ \x1b[0m",
            "\x1b[90m█\x1b[31m█\x1b[90m█\x1b[0m",
            "\x1b[90m██ \x1b[0m",
        ]);

        picture.FloodFill(0, 0, '█', 130, color256: true, dim: false, recolorOnly: true);

        Assert.True(picture.Rows[0][0].Color256);
        Assert.Equal(130, picture.Rows[0][0].ColorCode);
        Assert.Equal(130, picture.Rows[1][0].ColorCode);
        Assert.Equal(31, picture.Rows[1][1].ColorCode);
        Assert.Equal(' ', picture.Rows[0][2].Glyph);
        Assert.Equal(90, picture.Rows[0][2].ColorCode);
    }

    [Fact]
    public void Flood_fill_paints_connected_spaces()
    {
        AnsiPicture picture = AnsiPicture.Parse(
        [
            "\x1b[90m  #\x1b[0m",
            "\x1b[90m #\x1b[31m \x1b[0m",
            "\x1b[90m  #\x1b[0m",
        ]);

        Assert.True(picture.FloodFill(0, 0, '░', 130, color256: true, dim: false, recolorOnly: false));
        Assert.Equal('░', picture.Rows[0][0].Glyph);
        Assert.Equal('░', picture.Rows[0][1].Glyph);
        Assert.Equal('░', picture.Rows[1][0].Glyph);
        Assert.Equal('#', picture.Rows[1][1].Glyph);
        Assert.Equal('#', picture.Rows[0][2].Glyph);
        Assert.Equal(' ', picture.Rows[1][2].Glyph);
        Assert.Equal(31, picture.Rows[1][2].ColorCode);
        Assert.False(picture.FloodFill(0, 0, '░', 130, color256: true, dim: false, recolorOnly: false));
    }

    [Fact]
    public void Flood_fill_paints_the_open_gap_between_two_shapes()
    {
        AnsiPicture picture = AnsiPicture.Parse(
        [
            "▒▒  ▒▒",
            "▒▒  ▒▒",
        ]);

        Assert.True(picture.FloodFill(2, 0, '▒', 90, color256: false, dim: false, recolorOnly: false));
        Assert.Equal('▒', picture.Rows[0][2].Glyph);
        Assert.Equal('▒', picture.Rows[0][3].Glyph);
        Assert.Equal('▒', picture.Rows[1][2].Glyph);
        Assert.Equal(90, picture.Rows[0][2].ColorCode);
        Assert.Equal('▒', picture.Rows[0][0].Glyph);
    }

    [Fact]
    public void Parse_keeps_256_color_brown_through_a_save()
    {
        AnsiPicture picture = AnsiPicture.Parse(["\x1b[38;5;130m##\x1b[0m"]);
        Assert.True(picture.Rows[0][0].Color256);
        Assert.Equal(130, picture.Rows[0][0].ColorCode);

        AnsiPicture again = AnsiPicture.Parse(ReadLines(picture.ToFileText()));
        Assert.True(again.Rows[0][0].Color256);
        Assert.Equal(130, again.Rows[0][0].ColorCode);
        Assert.Equal('#', again.Rows[0][0].Glyph);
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
    public void Insert_and_delete_layers_keep_depth_order()
    {
        AnsiPicture picture = AnsiPicture.Parse(
        [
            "far",
            AdventureLayout.RoomLayerMark,
            AdventureLayout.RoomGroundMark + "near",
        ]);

        Assert.Equal(1, picture.InsertBlankLayer(1));
        Assert.Equal(3, picture.LayerCount);
        Assert.Equal('f', picture.LayerAt(0).Rows[0][0].Glyph);
        Assert.Equal(' ', picture.LayerAt(1).Rows[0][0].Glyph);
        Assert.Equal('n', picture.LayerAt(2).Rows[0][0].Glyph);
        Assert.Equal(0, picture.GroundRow);

        Assert.Equal(0, picture.InsertBlankLayer(0));
        Assert.Equal(4, picture.LayerCount);
        Assert.Equal(' ', picture.LayerAt(0).Rows[0][0].Glyph);
        Assert.Equal('f', picture.LayerAt(1).Rows[0][0].Glyph);

        Assert.True(picture.TryDeleteLayer(0));
        Assert.True(picture.TryDeleteLayer(1));
        Assert.Equal(2, picture.LayerCount);
        Assert.Equal('f', picture.LayerAt(0).Rows[0][0].Glyph);
        Assert.Equal('n', picture.LayerAt(1).Rows[0][0].Glyph);
        Assert.True(picture.TryDeleteLayer(0));
        Assert.Equal(1, picture.LayerCount);
        Assert.False(picture.TryDeleteLayer(0));
        Assert.Equal('n', picture.Rows[0][0].Glyph);
        picture.Clear();
        Assert.Equal(' ', picture.Rows[0][0].Glyph);
        Assert.Equal(0, picture.GroundRow);
    }

    [Fact]
    public void Duplicate_slice_copies_the_current_plane_or_cut()
    {
        AnsiPicture picture = AnsiPicture.Parse(
        [
            "far",
            AdventureLayout.RoomLayerMark,
            AdventureLayout.RoomGroundMark + "near",
        ]);
        picture.MatchLayerSizes(4, 1);

        Assert.Equal(2, picture.DuplicateSlice(LayerAxis.Z, 1));
        Assert.Equal(3, picture.LayerCount);
        Assert.Equal('n', picture.LayerAt(1).Rows[0][0].Glyph);
        Assert.Equal('n', picture.LayerAt(2).Rows[0][0].Glyph);
        picture.LayerAt(2).Rows[0][0].Glyph = 'x';
        Assert.Equal('n', picture.LayerAt(1).Rows[0][0].Glyph);

        Assert.Equal(1, picture.DuplicateSlice(LayerAxis.X, 0));
        Assert.Equal('f', picture.LayerAt(0).Rows[0][0].Glyph);
        Assert.Equal('f', picture.LayerAt(0).Rows[0][1].Glyph);
        Assert.Equal('x', picture.Rows[0][1].Glyph);
    }

    [Fact]
    public void Blank_layers_survive_a_save()
    {
        AnsiPicture picture = AnsiPicture.Parse(["near"]);
        picture.InsertBlankLayer(0);
        picture.MatchLayerSizes(8, 4);

        string saved = picture.ToFileText();
        AnsiPicture again = AnsiPicture.Parse(ReadLines(saved));
        Assert.Equal(2, again.LayerCount);
        Assert.Equal(' ', again.LayerAt(0).Rows[0][0].Glyph);
        Assert.Equal('n', again.LayerAt(1).Rows[0][0].Glyph);
    }

    [Fact]
    public void Side_and_top_slices_read_and_write_the_depth_volume()
    {
        AnsiPicture picture = AnsiPicture.Parse(
        [
            "ab",
            "cd",
            AdventureLayout.RoomLayerMark,
            "wx",
            "yz",
        ]);
        picture.MatchLayerSizes(2, 2);

        AnsiPicture side = picture.ExtractSlice(LayerAxis.X, 0);
        Assert.Equal(2, side.Width);
        Assert.Equal(2, side.Height);
        Assert.Equal('a', side.Rows[0][0].Glyph);
        Assert.Equal('w', side.Rows[0][1].Glyph);
        Assert.Equal('c', side.Rows[1][0].Glyph);
        Assert.Equal('y', side.Rows[1][1].Glyph);

        side.Rows[0][1].Glyph = 'Q';
        picture.WriteSlice(LayerAxis.X, 0, side);
        Assert.Equal('Q', picture.LayerAt(1).Rows[0][0].Glyph);
        Assert.Equal('x', picture.Rows[0][1].Glyph);

        AnsiPicture top = picture.ExtractSlice(LayerAxis.Y, 1);
        Assert.Equal(2, top.Width);
        Assert.Equal(2, top.Height);
        Assert.Equal('c', top.Rows[0][0].Glyph);
        Assert.Equal('y', top.Rows[1][0].Glyph);
        Assert.Equal('z', top.Rows[1][1].Glyph);

        top.Rows[1][1].Glyph = 'Z';
        picture.WriteSlice(LayerAxis.Y, 1, top);
        Assert.Equal('Z', picture.Rows[1][1].Glyph);
    }

    [Fact]
    public void Insert_and_delete_slices_move_the_other_axes()
    {
        AnsiPicture picture = AnsiPicture.Parse(
        [
            AdventureLayout.RoomGroundMark + "ab",
            "cd",
        ]);
        picture.CenterColumn = 1;
        picture.MatchLayerSizes(2, 2);

        Assert.Equal(1, picture.InsertSlice(LayerAxis.X, 1));
        Assert.Equal(3, picture.Width);
        Assert.Equal(' ', picture.Rows[0][1].Glyph);
        Assert.Equal('b', picture.Rows[0][2].Glyph);
        Assert.Equal(2, picture.CenterColumn);

        Assert.True(picture.TryDeleteSlice(LayerAxis.X, 1));
        Assert.Equal(2, picture.Width);
        Assert.Equal('b', picture.Rows[0][1].Glyph);
        Assert.Equal(1, picture.CenterColumn);

        Assert.Equal(0, picture.InsertSlice(LayerAxis.Y, 0));
        Assert.Equal(3, picture.Height);
        Assert.Equal(' ', picture.Rows[0][0].Glyph);
        Assert.Equal('a', picture.Rows[1][0].Glyph);
        Assert.Equal(1, picture.GroundRow);

        Assert.True(picture.TryDeleteSlice(LayerAxis.Y, 0));
        Assert.Equal(2, picture.Height);
        Assert.Equal('a', picture.Rows[0][0].Glyph);
        Assert.Equal(0, picture.GroundRow);
        Assert.True(picture.TryDeleteSlice(LayerAxis.X, 0));
        Assert.Equal(1, picture.Width);
        Assert.False(picture.TryDeleteSlice(LayerAxis.X, 0));
    }

    [Fact]
    public void Move_slice_reorders_the_current_axis()
    {
        AnsiPicture picture = AnsiPicture.Parse(
        [
            "far",
            AdventureLayout.RoomLayerMark,
            "mid",
            AdventureLayout.RoomLayerMark,
            AdventureLayout.RoomGroundMark + "near",
        ]);
        picture.MatchLayerSizes(4, 1);
        picture.CenterColumn = 0;

        Assert.Equal(0, picture.MoveSlice(LayerAxis.Z, 2, 0));
        Assert.Equal('n', picture.LayerAt(0).Rows[0][0].Glyph);
        Assert.Equal('f', picture.LayerAt(1).Rows[0][0].Glyph);
        Assert.Equal('m', picture.LayerAt(2).Rows[0][0].Glyph);
        Assert.Equal(0, picture.GroundRow);

        Assert.Equal(1, picture.MoveSlice(LayerAxis.X, 0, 1));
        Assert.Equal('e', picture.LayerAt(0).Rows[0][0].Glyph);
        Assert.Equal('n', picture.LayerAt(0).Rows[0][1].Glyph);
        Assert.Equal(1, picture.CenterColumn);

        picture.GroundRow = 0;
        Assert.Equal(0, picture.MoveSlice(LayerAxis.Y, 0, 0));
        Assert.Equal(0, picture.GroundRow);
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
