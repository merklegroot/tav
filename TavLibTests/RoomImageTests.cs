using Tav;
using Tav.Models;
using Xunit;

namespace Tav.Tests;

public class RoomImageTests
{
    [Fact]
    public void Keep_entrance_has_its_own_picture()
    {
        string[] lines = RoomImages.Lines("castle_entrance");
        Assert.NotEmpty(lines);
        Assert.Contains(lines, line => line.Contains('▒') || line.Contains('│') || line.Contains('|'));
    }

    [Fact]
    public void Rooms_without_a_picture_stay_empty()
    {
        Assert.NotEmpty(RoomImages.Lines("shop"));
        Assert.NotEmpty(RoomImages.Lines("inn"));
        Assert.NotEmpty(RoomImages.Lines("gatehouse"));
        Assert.NotEmpty(RoomImages.Lines("courtyard"));
        Assert.NotEmpty(RoomImages.Lines("armory_lane"));
        Assert.NotEmpty(RoomImages.Lines("collapsed_cell"));
        Assert.NotEmpty(RoomImages.Lines("great_hall"));
        Assert.NotEmpty(RoomImages.Lines("throne_room"));
        Assert.NotEmpty(RoomImages.Lines("servants_passage"));
        Assert.NotEmpty(RoomImages.Lines("kitchen"));
        Assert.NotEmpty(RoomImages.Lines("cellar"));
        Assert.NotEmpty(RoomImages.Lines("wine_vault"));
        Assert.NotEmpty(RoomImages.Lines("cooperage"));
        Assert.NotEmpty(RoomImages.Lines("salt_stores"));
        Assert.NotEmpty(RoomImages.Lines("cistern"));
        Assert.NotEmpty(RoomImages.Lines("smoke_locker"));
        Assert.NotEmpty(RoomImages.Lines("ossuary"));
        Assert.NotEmpty(RoomImages.Lines("black_sluice"));
        Assert.Empty(RoomImages.Lines("cobble_approach"));
    }

    [Fact]
    public void Pictured_gatehouse_marks_its_north_and_south_exits()
    {
        var rooms = new RoomStore().LoadAll();
        Room gatehouse = rooms.Single(r => r.Id == "gatehouse");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            gatehouse,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        string text = string.Join('\n', lines.Select(terminal.StripAnsi));

        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, lines.Length);
        Assert.DoesNotContain("─", text, StringComparison.Ordinal);
        Assert.DoesNotContain("←", text, StringComparison.Ordinal);
        Assert.DoesNotContain("→", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Gatehouse", text, StringComparison.Ordinal);
        Assert.Contains("↑", terminal.StripAnsi(lines[2]), StringComparison.Ordinal);
        Assert.Contains("↓", terminal.StripAnsi(lines[15]), StringComparison.Ordinal);
        Assert.Equal(AdventureLayout.MainRoomOuterWidth / 2, terminal.StripAnsi(lines[2]).IndexOf('↑'));
        Assert.Equal(AdventureLayout.MainRoomOuterWidth / 2, terminal.StripAnsi(lines[15]).IndexOf('↓'));
    }

    [Fact]
    public void Pictured_inn_marks_its_east_and_south_exits()
    {
        var rooms = new RoomStore().LoadAll();
        Room inn = rooms.Single(r => r.Id == "inn");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            inn,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        string text = string.Join('\n', lines.Select(terminal.StripAnsi));

        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, lines.Length);
        Assert.DoesNotContain("─", text, StringComparison.Ordinal);
        Assert.DoesNotContain("↑", text, StringComparison.Ordinal);
        Assert.DoesNotContain("←", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Roadside Inn", text, StringComparison.Ordinal);
        Assert.Contains("→", terminal.StripAnsi(lines[9]), StringComparison.Ordinal);
        Assert.Contains("↓", terminal.StripAnsi(lines[15]), StringComparison.Ordinal);
        Assert.Equal(AdventureLayout.MainRoomOuterWidth / 2, terminal.StripAnsi(lines[15]).IndexOf('↓'));
    }

    [Fact]
    public void Pictured_courtyard_marks_its_west_and_north_exits()
    {
        var rooms = new RoomStore().LoadAll();
        Room courtyard = rooms.Single(r => r.Id == "courtyard");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            courtyard,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        string text = string.Join('\n', lines.Select(terminal.StripAnsi));

        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, lines.Length);
        Assert.DoesNotContain("─", text, StringComparison.Ordinal);
        Assert.DoesNotContain("→", text, StringComparison.Ordinal);
        Assert.DoesNotContain("↓", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Courtyard", text, StringComparison.Ordinal);
        Assert.Contains("↑", terminal.StripAnsi(lines[2]), StringComparison.Ordinal);
        Assert.Contains("←", terminal.StripAnsi(lines[9]), StringComparison.Ordinal);
        Assert.Equal(AdventureLayout.MainRoomOuterWidth / 2, terminal.StripAnsi(lines[2]).IndexOf('↑'));
    }

    [Fact]
    public void Pictured_armory_lane_marks_its_south_and_east_exits()
    {
        var rooms = new RoomStore().LoadAll();
        Room armory = rooms.Single(r => r.Id == "armory_lane");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            armory,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        string text = string.Join('\n', lines.Select(terminal.StripAnsi));

        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, lines.Length);
        Assert.DoesNotContain("─", text, StringComparison.Ordinal);
        Assert.DoesNotContain("↑", text, StringComparison.Ordinal);
        Assert.DoesNotContain("←", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Armory Lane", text, StringComparison.Ordinal);
        Assert.Contains("→", terminal.StripAnsi(lines[9]), StringComparison.Ordinal);
        Assert.Contains("↓", terminal.StripAnsi(lines[15]), StringComparison.Ordinal);
        Assert.Equal(AdventureLayout.MainRoomOuterWidth / 2, terminal.StripAnsi(lines[15]).IndexOf('↓'));
    }

    [Fact]
    public void Pictured_collapsed_cell_marks_its_west_exit()
    {
        var rooms = new RoomStore().LoadAll();
        Room cell = rooms.Single(r => r.Id == "collapsed_cell");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            cell,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        string text = string.Join('\n', lines.Select(terminal.StripAnsi));

        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, lines.Length);
        Assert.DoesNotContain("─", text, StringComparison.Ordinal);
        Assert.DoesNotContain("↑", text, StringComparison.Ordinal);
        Assert.DoesNotContain("→", text, StringComparison.Ordinal);
        Assert.DoesNotContain("↓", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Collapsed Cell", text, StringComparison.Ordinal);
        Assert.Contains("←", terminal.StripAnsi(lines[9]), StringComparison.Ordinal);
        Assert.Contains("\x1b[97m←", lines[9], StringComparison.Ordinal);
    }

    [Fact]
    public void Pictured_great_hall_marks_its_north_east_and_south_exits()
    {
        var rooms = new RoomStore().LoadAll();
        Room hall = rooms.Single(r => r.Id == "great_hall");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            hall,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        string text = string.Join('\n', lines.Select(terminal.StripAnsi));

        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, lines.Length);
        Assert.DoesNotContain("─", text, StringComparison.Ordinal);
        Assert.DoesNotContain("←", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Great Hall", text, StringComparison.Ordinal);
        Assert.Contains("↑", terminal.StripAnsi(lines[2]), StringComparison.Ordinal);
        Assert.Contains("→", terminal.StripAnsi(lines[9]), StringComparison.Ordinal);
        Assert.Contains("↓", terminal.StripAnsi(lines[15]), StringComparison.Ordinal);
        Assert.Equal(AdventureLayout.MainRoomOuterWidth / 2, terminal.StripAnsi(lines[2]).IndexOf('↑'));
        Assert.Equal(AdventureLayout.MainRoomOuterWidth / 2, terminal.StripAnsi(lines[15]).IndexOf('↓'));
        Assert.Contains("\x1b[97m↑", lines[2], StringComparison.Ordinal);
    }

    [Fact]
    public void Pictured_shop_marks_its_north_exit()
    {
        var rooms = new RoomStore().LoadAll();
        Room shop = rooms.Single(r => r.Id == "shop");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            shop,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        string text = string.Join('\n', lines.Select(terminal.StripAnsi));

        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, lines.Length);
        Assert.DoesNotContain("─", text, StringComparison.Ordinal);
        Assert.DoesNotContain("←", text, StringComparison.Ordinal);
        Assert.DoesNotContain("→", text, StringComparison.Ordinal);
        Assert.DoesNotContain("↓", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Roadside Shop", text, StringComparison.Ordinal);
        Assert.Contains("↑", terminal.StripAnsi(lines[2]), StringComparison.Ordinal);
        Assert.Equal(AdventureLayout.MainRoomOuterWidth / 2, terminal.StripAnsi(lines[2]).IndexOf('↑'));
    }

    [Fact]
    public void Pictured_throne_room_marks_its_south_exit()
    {
        var rooms = new RoomStore().LoadAll();
        Room throne = rooms.Single(r => r.Id == "throne_room");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            throne,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        string text = string.Join('\n', lines.Select(terminal.StripAnsi));

        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, lines.Length);
        Assert.DoesNotContain("─", text, StringComparison.Ordinal);
        Assert.DoesNotContain("↑", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Baron's Hall", text, StringComparison.Ordinal);
        Assert.Contains("↓", terminal.StripAnsi(lines[15]), StringComparison.Ordinal);
        Assert.Equal(AdventureLayout.MainRoomOuterWidth / 2, terminal.StripAnsi(lines[15]).IndexOf('↓'));
    }

    [Fact]
    public void Pictured_servants_passage_marks_its_west_and_north_exits()
    {
        var rooms = new RoomStore().LoadAll();
        Room passage = rooms.Single(r => r.Id == "servants_passage");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            passage,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        string text = string.Join('\n', lines.Select(terminal.StripAnsi));

        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, lines.Length);
        Assert.DoesNotContain("─", text, StringComparison.Ordinal);
        Assert.DoesNotContain("→", text, StringComparison.Ordinal);
        Assert.DoesNotContain("↓", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Servants' Passage", text, StringComparison.Ordinal);
        Assert.Contains("↑", terminal.StripAnsi(lines[2]), StringComparison.Ordinal);
        Assert.Contains("←", terminal.StripAnsi(lines[9]), StringComparison.Ordinal);
    }

    [Fact]
    public void Pictured_kitchen_marks_its_south_and_east_exits()
    {
        var rooms = new RoomStore().LoadAll();
        Room kitchen = rooms.Single(r => r.Id == "kitchen");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] lines = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            kitchen,
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        string text = string.Join('\n', lines.Select(terminal.StripAnsi));

        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, lines.Length);
        Assert.DoesNotContain("─", text, StringComparison.Ordinal);
        Assert.DoesNotContain("↑", text, StringComparison.Ordinal);
        Assert.DoesNotContain("←", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Kitchen", text, StringComparison.Ordinal);
        Assert.Contains("→", terminal.StripAnsi(lines[9]), StringComparison.Ordinal);
        Assert.Contains("↓", terminal.StripAnsi(lines[15]), StringComparison.Ordinal);
    }

    [Fact]
    public void Pictured_basement_rooms_mark_their_exits()
    {
        var rooms = new RoomStore().LoadAll();
        var terminal = new Terminal(new AlwaysAnsiConsole());

        void Check(string id, bool north, bool east, bool south, bool west)
        {
            Room room = rooms.Single(r => r.Id == id);
            string[] lines = AdventureLayout.BuildMainViewRoomViewport(
                terminal,
                room,
                rooms,
                AdventureLayout.MainRoomOuterWidth,
                peekRows: AdventureLayout.MainViewNeighborPeekRows,
                panelRows: AdventureLayout.MainViewRoomPanelRows);
            string text = string.Join('\n', lines.Select(terminal.StripAnsi));
            Assert.Equal(AdventureLayout.MainViewRoomViewportRows, lines.Length);
            Assert.DoesNotContain(room.Name, text, StringComparison.Ordinal);
            Assert.Equal(north, terminal.StripAnsi(lines[2]).Contains('↑'));
            Assert.Equal(east, terminal.StripAnsi(lines[9]).Contains('→'));
            Assert.Equal(south, terminal.StripAnsi(lines[15]).Contains('↓'));
            Assert.Equal(west, terminal.StripAnsi(lines[9]).Contains('←'));
        }

        Check("cellar", north: true, east: true, south: true, west: true);
        Check("wine_vault", north: false, east: false, south: true, west: true);
        Check("cooperage", north: false, east: true, south: false, west: false);
        Check("salt_stores", north: false, east: true, south: true, west: true);
        Check("cistern", north: false, east: false, south: true, west: true);
        Check("smoke_locker", north: true, east: true, south: false, west: false);
        Check("ossuary", north: true, east: true, south: false, west: true);
        Check("black_sluice", north: true, east: false, south: false, west: true);
    }

    [Fact]
    public void Pictured_room_arrows_keep_one_color()
    {
        var rooms = new RoomStore().LoadAll();
        var terminal = new Terminal(new AlwaysAnsiConsole());
        string[] inn = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            rooms.Single(r => r.Id == "inn"),
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);
        string[] cell = AdventureLayout.BuildMainViewRoomViewport(
            terminal,
            rooms.Single(r => r.Id == "collapsed_cell"),
            rooms,
            AdventureLayout.MainRoomOuterWidth,
            peekRows: AdventureLayout.MainViewNeighborPeekRows,
            panelRows: AdventureLayout.MainViewRoomPanelRows);

        Assert.Contains("\x1b[97m→", inn[9], StringComparison.Ordinal);
        Assert.Contains("\x1b[97m↓", inn[15], StringComparison.Ordinal);
        Assert.Contains("\x1b[97m←", cell[9], StringComparison.Ordinal);
        Assert.DoesNotContain("\x1b[36m→", inn[9], StringComparison.Ordinal);
        Assert.DoesNotContain("\x1b[91m←", cell[9], StringComparison.Ordinal);
    }

    [Fact]
    public void Entrance_picture_is_marked_for_upright_drawing()
    {
        var rooms = new RoomStore().LoadAll();
        Room entrance = rooms.Single(r => r.Id == "castle_entrance");
        var terminal = new Terminal(new AlwaysAnsiConsole());
        ScaledPicture? picture = AdventureLayout.BuildRoomPicture(terminal, entrance);

        Assert.NotNull(picture);
        Assert.True(picture.UprightInRoom);
        Assert.Equal("castle_entrance", picture.RoomId);
        Assert.Equal(AdventureLayout.MainRoomOuterWidth, picture.CellWidth);
        Assert.Equal(AdventureLayout.MainViewRoomViewportRows, picture.CellHeight);
        Assert.All(picture.Lines, line => Assert.StartsWith(AdventureLayout.TitleArtMark, line, StringComparison.Ordinal));
        Assert.True(picture.SourceColumns > AdventureLayout.MainRoomOuterWidth);
        Assert.Equal("Keep Entrance", terminal.StripAnsi(picture.Title));
        Assert.Contains("\x1b[1m\x1b[32mKeep Entrance", picture.Title, StringComparison.Ordinal);
        Assert.Equal(6, picture.GroundRow);
        Assert.True(picture.GroundRow < picture.Lines.Length - 1);
        Assert.Equal(25, picture.CenterColumn);
        Assert.False(picture.FloorInRoom);
    }

    [Fact]
    public void Courtyard_picture_is_a_floor_and_facades_stay_upright()
    {
        var rooms = new RoomStore().LoadAll();
        var terminal = new Terminal(new AlwaysAnsiConsole());
        ScaledPicture? courtyard = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == "courtyard"));
        ScaledPicture? entrance = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == "castle_entrance"));
        ScaledPicture? inn = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == "inn"));
        ScaledPicture? gatehouse = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == "gatehouse"));

        Assert.NotNull(courtyard);
        Assert.True(courtyard.FloorInRoom);
        Assert.True(RoomImages.IsFloor(RoomImages.Lines("courtyard")));
        Assert.Contains(AdventureLayout.RoomFloorMark, RoomImages.Lines("courtyard")[0], StringComparison.Ordinal);
        Assert.NotNull(entrance);
        Assert.False(entrance.FloorInRoom);
        Assert.NotNull(inn);
        Assert.False(inn.FloorInRoom);
        Assert.NotNull(gatehouse);
        Assert.False(gatehouse.FloorInRoom);
        Assert.True(gatehouse.Layers.Length >= 1);
        Assert.Equal(gatehouse.Lines, gatehouse.Layers[^1]);
        Assert.True(RoomImages.Layers("gatehouse").Length >= 1);
        Assert.Single(RoomImages.Layers("inn"));
        Assert.False(RoomImages.IsFloor(["roof", "wall"]));
        Assert.True(RoomImages.IsFloor([AdventureLayout.RoomFloorMark + "yard"]));

        ScaledPicture? armory = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == "armory_lane"));
        ScaledPicture? cell = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == "collapsed_cell"));
        ScaledPicture? hall = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == "great_hall"));
        ScaledPicture? shop = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == "shop"));
        ScaledPicture? throne = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == "throne_room"));
        ScaledPicture? passage = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == "servants_passage"));
        ScaledPicture? kitchen = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == "kitchen"));
        Assert.NotNull(armory);
        Assert.True(armory.FloorInRoom);
        Assert.NotNull(cell);
        Assert.True(cell.FloorInRoom);
        Assert.NotNull(hall);
        Assert.True(hall.FloorInRoom);
        Assert.NotNull(shop);
        Assert.False(shop.FloorInRoom);
        Assert.NotNull(throne);
        Assert.True(throne.FloorInRoom);
        Assert.NotNull(passage);
        Assert.True(passage.FloorInRoom);
        Assert.NotNull(kitchen);
        Assert.True(kitchen.FloorInRoom);

        foreach (string id in new[] { "cellar", "wine_vault", "cooperage", "salt_stores", "cistern", "smoke_locker", "ossuary", "black_sluice" })
        {
            ScaledPicture? basement = AdventureLayout.BuildRoomPicture(terminal, rooms.Single(r => r.Id == id));
            Assert.NotNull(basement);
            Assert.True(basement.FloorInRoom);
            Assert.True(RoomImages.IsFloor(RoomImages.Lines(id)));
        }
    }

    [Fact]
    public void Room_pictures_name_the_row_that_meets_the_ground()
    {
        string[] entrance = RoomImages.Lines("castle_entrance");
        string[] inn = RoomImages.Lines("inn");
        string[] gatehouse = RoomImages.Lines("gatehouse");
        string[] courtyard = RoomImages.Lines("courtyard");
        string[] armory = RoomImages.Lines("armory_lane");
        string[] cell = RoomImages.Lines("collapsed_cell");
        string[] hall = RoomImages.Lines("great_hall");
        string[] shop = RoomImages.Lines("shop");
        string[] throne = RoomImages.Lines("throne_room");
        string[] passage = RoomImages.Lines("servants_passage");
        string[] kitchen = RoomImages.Lines("kitchen");
        string[] cellar = RoomImages.Lines("cellar");
        string[] vault = RoomImages.Lines("wine_vault");
        string[] cooperage = RoomImages.Lines("cooperage");
        string[] salt = RoomImages.Lines("salt_stores");
        string[] cistern = RoomImages.Lines("cistern");
        string[] smoke = RoomImages.Lines("smoke_locker");
        string[] ossuary = RoomImages.Lines("ossuary");
        string[] sluice = RoomImages.Lines("black_sluice");

        Assert.Equal(6, RoomImages.GroundRow(entrance));
        Assert.Equal(8, RoomImages.GroundRow(inn));
        Assert.Equal(9, RoomImages.GroundRow(gatehouse));
        Assert.Equal(10, RoomImages.GroundRow(courtyard));
        Assert.Equal(10, RoomImages.GroundRow(armory));
        Assert.Equal(9, RoomImages.GroundRow(cell));
        Assert.Equal(10, RoomImages.GroundRow(hall));
        Assert.Equal(7, RoomImages.GroundRow(shop));
        Assert.Equal(10, RoomImages.GroundRow(throne));
        Assert.Equal(10, RoomImages.GroundRow(passage));
        Assert.Equal(10, RoomImages.GroundRow(kitchen));
        Assert.Equal(10, RoomImages.GroundRow(cellar));
        Assert.Equal(10, RoomImages.GroundRow(vault));
        Assert.Equal(10, RoomImages.GroundRow(cooperage));
        Assert.Equal(10, RoomImages.GroundRow(salt));
        Assert.Equal(10, RoomImages.GroundRow(cistern));
        Assert.Equal(10, RoomImages.GroundRow(smoke));
        Assert.Equal(10, RoomImages.GroundRow(ossuary));
        Assert.Equal(10, RoomImages.GroundRow(sluice));
        Assert.True(RoomImages.GroundRow(entrance) < entrance.Length - 1);
        Assert.True(RoomImages.GroundRow(inn) < inn.Length - 1);
        Assert.Equal(gatehouse.Length - 1, RoomImages.GroundRow(gatehouse));
        Assert.True(RoomImages.GroundRow(courtyard) < courtyard.Length - 1);
        Assert.True(RoomImages.GroundRow(armory) < armory.Length - 1);
        Assert.True(RoomImages.GroundRow(cell) < cell.Length - 1);
        Assert.True(RoomImages.GroundRow(hall) < hall.Length - 1);
        Assert.True(RoomImages.GroundRow(shop) < shop.Length - 1);
        Assert.True(RoomImages.GroundRow(throne) < throne.Length - 1);
        Assert.True(RoomImages.GroundRow(passage) < passage.Length - 1);
        Assert.True(RoomImages.GroundRow(kitchen) < kitchen.Length - 1);
        Assert.True(RoomImages.GroundRow(cellar) < cellar.Length - 1);
        Assert.True(RoomImages.GroundRow(vault) < vault.Length - 1);
        Assert.True(RoomImages.GroundRow(cooperage) < cooperage.Length - 1);
        Assert.True(RoomImages.GroundRow(salt) < salt.Length - 1);
        Assert.True(RoomImages.GroundRow(cistern) < cistern.Length - 1);
        Assert.True(RoomImages.GroundRow(smoke) < smoke.Length - 1);
        Assert.True(RoomImages.GroundRow(ossuary) < ossuary.Length - 1);
        Assert.True(RoomImages.GroundRow(sluice) < sluice.Length - 1);
        Assert.Contains(AdventureLayout.RoomGroundMark, entrance[6], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, inn[8], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, gatehouse[9], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, courtyard[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, armory[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, cell[9], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, hall[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, shop[7], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, throne[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, passage[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, kitchen[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, cellar[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, vault[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, cooperage[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, salt[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, cistern[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, smoke[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, ossuary[10], StringComparison.Ordinal);
        Assert.Contains(AdventureLayout.RoomGroundMark, sluice[10], StringComparison.Ordinal);
        Assert.Equal(1, RoomImages.GroundRow(["roof", "wall"]));
        Assert.Equal(0, RoomImages.GroundRow([AdventureLayout.RoomGroundMark + "sill", "water"]));
    }

    [Fact]
    public void Room_pictures_name_the_column_that_sits_on_the_center()
    {
        string[] entrance = RoomImages.Lines("castle_entrance");
        string[] inn = RoomImages.Lines("inn");
        string[] gatehouse = RoomImages.Lines("gatehouse");
        string[] courtyard = RoomImages.Lines("courtyard");
        string[] armory = RoomImages.Lines("armory_lane");
        string[] cell = RoomImages.Lines("collapsed_cell");
        string[] hall = RoomImages.Lines("great_hall");
        string[] shop = RoomImages.Lines("shop");
        string[] throne = RoomImages.Lines("throne_room");
        string[] passage = RoomImages.Lines("servants_passage");
        string[] kitchen = RoomImages.Lines("kitchen");
        string[] cellar = RoomImages.Lines("cellar");
        string[] vault = RoomImages.Lines("wine_vault");
        string[] cooperage = RoomImages.Lines("cooperage");
        string[] salt = RoomImages.Lines("salt_stores");
        string[] cistern = RoomImages.Lines("cistern");
        string[] smoke = RoomImages.Lines("smoke_locker");
        string[] ossuary = RoomImages.Lines("ossuary");
        string[] sluice = RoomImages.Lines("black_sluice");
        var terminal = new Terminal(new AlwaysAnsiConsole());

        Assert.Equal(25, RoomImages.CenterColumn(entrance, entrance.Max(terminal.VisibleLength)));
        Assert.Equal(14, RoomImages.CenterColumn(inn, inn.Max(terminal.VisibleLength)));
        string[][] gatehouseLayers = RoomImages.Layers("gatehouse");
        int gatehouseColumns = RoomImages.SharedColumns(gatehouseLayers, terminal.VisibleLength);
        Assert.Equal(gatehouseColumns / 2.0, RoomImages.SharedCenterColumn(gatehouseLayers, gatehouseColumns));
        Assert.True(gatehouseColumns > 1);
        Assert.Equal(17, RoomImages.CenterColumn(courtyard, courtyard.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(armory, armory.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(cell, cell.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(hall, hall.Max(terminal.VisibleLength)));
        Assert.Equal(15, RoomImages.CenterColumn(shop, shop.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(throne, throne.Max(terminal.VisibleLength)));
        Assert.Equal(16.5, RoomImages.CenterColumn(passage, passage.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(kitchen, kitchen.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(cellar, cellar.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(vault, vault.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(cooperage, cooperage.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(salt, salt.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(cistern, cistern.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(smoke, smoke.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(ossuary, ossuary.Max(terminal.VisibleLength)));
        Assert.Equal(17, RoomImages.CenterColumn(sluice, sluice.Max(terminal.VisibleLength)));
        Assert.Equal(2, RoomImages.CenterColumn(["roof", "wall"], 4));
        Assert.Equal(1, RoomImages.CenterColumn(["a" + AdventureLayout.RoomCenterMark + "bc"], 3));
    }

    [Fact]
    public void Arriving_picture_slides_in_from_the_destination_side()
    {
        AdventureLayout.RoomPictureTravelShift(
            'w',
            0.25,
            AdventureLayout.MainRoomOuterWidth,
            AdventureLayout.MainViewRoomViewportRows,
            arriving: true,
            out double columns,
            out double rows);

        int steps = AdventureLayout.RoomTravelSteps(
            'w',
            AdventureLayout.MainRoomOuterWidth,
            AdventureLayout.MainViewRoomViewportRows);
        Assert.Equal(-0.75 * steps, columns, 3);
        Assert.Equal(0, rows);

        AdventureLayout.RoomPictureTravelShift(
            'w',
            1,
            AdventureLayout.MainRoomOuterWidth,
            AdventureLayout.MainViewRoomViewportRows,
            arriving: true,
            out columns,
            out rows);
        Assert.Equal(0, columns);
        Assert.Equal(0, rows);
    }

    private sealed class AlwaysAnsiConsole : IConsoleWrapper
    {
        public bool IsOutputRedirected => false;
        public bool IsInputRedirected => false;
        public int WindowWidth => 80;
        public bool SupportsHeldDirection => false;
        public bool SupportsSubCellScroll => false;
        public double CellHeightToWidthRatio => 2;
        public void SetCursorVisible(bool visible) { }
        public void Write(string? value) { }
        public void WriteLine(string? value) { }
        public void WriteLine() { }
        public string? ReadLine() => null;
        public ConsoleKeyInfo ReadKey(bool intercept) => default;
        public bool TryReadKey(out ConsoleKeyInfo key)
        {
            key = default;
            return false;
        }
        public bool TryGetHeldDirection(out int dx, out int dy)
        {
            dx = 0;
            dy = 0;
            return false;
        }
        public void SetSmoothScrollRegion(
            int firstRow,
            int rowCount,
            double offsetRows,
            int firstColumn,
            int columnCount,
            double offsetColumns,
            bool restoreOverflowRule = false,
            double fade = 0,
            string[]? fadeLines = null,
            bool fadeShrinks = false)
        { }
        public void FlushOutput() { }
    }
}
