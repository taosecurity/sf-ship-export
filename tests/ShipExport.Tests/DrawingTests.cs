using System.Numerics;
using ShipExport.Core;
using ShipExport.Core.Drawing;
using SkiaSharp;

namespace ShipExport.Tests;

public sealed class DrawingTests(MadeUpGame game) : Sandbox, IClassFixture<MadeUpGame>
{
    static readonly Vector3[] Straight = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];

    static SceneItem Item(string model, Vector3 at, Vector3? paint = null) => new(model, "", at, Straight, 1, paint == null ? null : 0, paint);

    ShipModel Model(params SceneItem[] items) => ShipModel.Of(items, new ModelFiles([Dir]), plan: false, default);

    static (int Left, int Right, int Top, int Bottom) Box(Picture p, Func<byte, byte, byte, bool> is_)
    {
        var (l, r, t, b) = (int.MaxValue, -1, int.MaxValue, -1);
        for (int y = 0; y < p.Height; y++)
            for (int x = 0; x < p.Width; x++)
            {
                int i = 4 * (y * p.Width + x);
                if (is_(p.Rgba[i], p.Rgba[i + 1], p.Rgba[i + 2])) (l, r, t, b) = (Math.Min(l, x), Math.Max(r, x), Math.Min(t, y), Math.Max(b, y));
            }
        return (l, r, t, b);
    }

    [Fact]
    public void The_bow_is_on_the_left_in_the_tilted_view_and_the_picture_is_not_mirrored()
    {
        MadeUpModel.WriteBox(At("meshes", "box.nif"), 2, 2, 2);
        // red at the bow (+Y), green at the stern, blue to port (-X)
        var model = Model(Item("box.nif", new(0, 20, 0), new(255, 0, 0)), Item("box.nif", new(0, -20, 0), new(0, 255, 0)), Item("box.nif", new(-10, 0, 0), new(0, 0, 255)));
        var p = model.Draw(ShipView.Of("tilted"), model.ScaleFor(300), 300);
        var (red, green, blue) = (Box(p, (r, g, b) => r > g + 40 && r > b + 40), Box(p, (r, g, b) => g > r + 40 && g > b + 40), Box(p, (r, g, b) => b > r + 40 && b > g + 40));
        Assert.True(red.Right < green.Left, $"bow {red}, stern {green}");
        // the camera is on the port side, so a box to port is nearer: lower in a view from above
        Assert.True(blue.Bottom > Math.Min(red.Bottom, green.Bottom), $"port {blue}, bow {red}, stern {green}");
        var top = model.Draw(ShipView.Of("top"), model.ScaleFor(300), 300);
        Assert.True(Box(top, (r, g, b) => b > r + 40).Right < 150);   // seen from above with the bow up, port is on the left
    }

    [Fact]
    public void A_box_is_drawn_at_its_size()
    {
        MadeUpModel.WriteBox(At("meshes", "box.nif"), 10, 40, 5);
        var model = Model(Item("box.nif", default));
        Assert.Equal(12, model.Triangles);
        Assert.True(Vector3.Distance(new(10, 40, 5), model.Size) < 0.02f, model.Size.ToString());
        var p = model.Draw(ShipView.Of("top"), model.ScaleFor(400), 400);
        var (l, r, t, b) = Box(p, (x, _, _) => x != 0);
        Assert.Equal(4, (b - t + 1) / (double)(r - l + 1), 0.1);
    }

    [Fact]
    public void Every_cut_of_a_model_is_skipped_with_a_reason()
    {
        var whole = MadeUpModel.Box(1, 1, 1, "glass");
        Directory.CreateDirectory(At("meshes"));
        for (int n = 0; n < whole.Length; n += 7) File.WriteAllBytes(At("meshes", $"cut{n}.nif"), whole[..n]);
        using var files = new ModelFiles([Dir]);
        for (int n = 0; n < whole.Length - 8; n += 7)
            Assert.True(files.Load($"cut{n}.nif", out var problem) != null || problem != null, $"{n} bytes");
        Assert.Null(files.Load("gone.nif", out var gone));
        Assert.Contains("no such file", gone);
    }

    [Fact]
    public void A_missing_model_leaves_a_hole_and_a_note()
    {
        using var g = new Game(game.Data);
        var ship = ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(MadeUpGame.Ship), "test");
        Assert.Empty(ShipPictures.Outside(ship, g, new(ship, g), 128).Notes);
        MadeUpModel.WriteBox(At("meshes", "box.nif"), 1, 1, 1);
        Assert.Equal("gone.nif", Assert.Single(Model(Item("box.nif", default), Item("gone.nif", default)).Missing).Model);
    }

    [Fact]
    public void Each_deck_gets_a_plan_and_a_page_shows_them_all()
    {
        using var g = new Game(game.Data);
        var ship = ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(MadeUpGame.Ship), "test");
        var set = ShipPictures.Decks(ship, g, 128);
        Assert.Equal(["decks", "deck1", "deck2"], set.Pictures.Select(p => p.Name));
        Assert.Equal("", set.Size);   // it would be the size of the inside
        Assert.Empty(set.Notes);
    }

    [Fact]
    public void A_movie_says_which_models_are_missing()
    {
        MadeUpModel.WriteBox(At("meshes", "box.nif"), 1, 1, 1);
        Assert.Empty(new ShipMovie(Model(Item("box.nif", default)), "X", Many).Notes);
        Assert.Contains("gone.nif", Assert.Single(new ShipMovie(Model(Item("box.nif", default), Item("gone.nif", default)), "X", Many).Notes));
    }

    static readonly StatBlock Many = new([new("Class", "C"), new("Cargo", "3,410, 190 shielded")],
        [new("Reactor", "Pinch 8A Reactor", "37 power"), new("Grav drive", "SGD 3300 Grav Drive", "30 light years")],
        [.. Enumerable.Range(1, 6).Select(i => new StatLine(null, $"{i} x A weapon with quite a long name", "hull 86  shield 86"))], [new(null, "Repair System Overdrive")]);

    static SKBitmap Decoded(byte[] png) => SKBitmap.Decode(png);

    [Theory]
    [InlineData("tilted")]
    [InlineData("port")]
    public void No_text_covers_a_ship_that_fills_the_picture_and_the_page_is_black(string view)
    {
        var red = new Picture(500, 500, [.. Enumerable.Range(0, 250_000).SelectMany(_ => new byte[] { 200, 0, 0, 255 })]);
        using var page = Decoded(PicturePage.Single(red, ShipView.Of(view), "A ship with a very long name, longer than its picture is wide, and then some more", "Length 1.0 m", Many, 10, 512));
        Assert.Equal(250_000, page.Pixels.Count(p => p == new SKColor(200, 0, 0)));
        Assert.Equal(SKColors.Black, page.GetPixel(page.Width - 1, 0));
        Assert.Contains(page.Pixels, p => p == new SKColor(212, 212, 212));
        // no text runs out of the page
        Assert.All(Enumerable.Range(0, page.Height), y => Assert.Equal((SKColors.Black, SKColors.Black), (page.GetPixel(0, y), page.GetPixel(page.Width - 1, y))));
    }

    [Theory]
    [InlineData("tilted")]
    [InlineData("port")]
    public void A_page_for_a_printer_is_white_and_has_dark_text_and_no_dark_edge_around_the_ship(string view)
    {
        MadeUpModel.WriteBox(At("meshes", "box.nif"), 1, 1, 1);
        var model = Model(Item("box.nif", default));
        var v = ShipView.Of(view);
        double scale = model.ScaleFor(256);
        var ship = PicturePage.Crop(model, v, model.Draw(v, scale, 256), scale);
        using var black = Decoded(PicturePage.Single(ship, v, "Box", "Length 1.0 m", Many, scale, 256));
        using var white = Decoded(PicturePage.Single(ship, v, "Box", "Length 1.0 m", Many, scale, 256, Paper.White));
        Assert.Equal((black.Width, black.Height, SKColors.White), (white.Width, white.Height, white.GetPixel(0, 0)));
        Assert.Contains(white.Pixels, p => p == new SKColor(30, 30, 30));
        Assert.DoesNotContain(white.Pixels, p => p == SKColors.Black);
        // a pixel that the ship covers in part is as much lighter on white as the paper shows through; one that it fills is the same on both
        int left = (black.Width - ship.Width) / 2, mixed = 0, full = 0;
        int top = Enumerable.Range(0, black.Height - ship.Height).First(t => Enumerable.Range(0, ship.Height).All(y => black.GetPixel(left + ship.Width / 2, t + y).Red == ship.Rgba[4 * (y * ship.Width + ship.Width / 2)]));
        for (int y = 0; y < ship.Height; y++)
            for (int x = 0; x < ship.Width; x++)
            {
                int at = 4 * (y * ship.Width + x), covers = ship.Rgba[at + 3];
                if (covers == 0) continue;
                if (covers == 255) full++; else mixed++;
                Assert.InRange(white.GetPixel(left + x, top + y).Red - black.GetPixel(left + x, top + y).Red, 255 - covers - 1, 255 - covers + 1);
            }
        Assert.True(full > 100, $"{full} full");
        if (view == "tilted") Assert.True(mixed > 20, $"{mixed} mixed");
    }

    [Fact]
    public async Task Long_names_and_many_parts_in_a_ship_file_dont_hold_up_the_drawing()
    {
        using var g = new Game(game.Data);
        const string reactor = """{ "id": 1, "part": "000901:Starfield.esm", """;
        var many = string.Join("\n", Enumerable.Range(100, 200).Select(i => $$"""{ "id": {{i}}, "part": "000901:Starfield.esm", "name": "{{i}} {{new string('x', 5000)}}", "position": [0, 0, 0], "rotation": [0, 0, 0], "paint": null },"""));
        var ship = ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(MadeUpGame.Ship.Replace("Test Runner", new string('n', 13_000)).Replace(reactor, many + "\n" + reactor)), "test");
        var stats = new ShipFacts(ship, g).Stats;
        Assert.Equal(30, stats.Systems.Count);
        Assert.StartsWith("and ", stats.Systems[^1].Value);
        Assert.All(stats.All, l => Assert.True(l.Value.Length <= 103));
        // a name far longer than a ship file can have, so that the time tells even on a slow computer
        var drawing = Task.Run(() => PicturePage.Single(new(8, 8, new byte[256]), ShipView.Of("port"), new string('n', 60_000), "", stats, 1, 128));
        Assert.Same(drawing, await Task.WhenAny(drawing, Task.Delay(TimeSpan.FromSeconds(20))));
        await drawing;
        // 100 letters and the dots make a wide page, and 13,000 made one that no picture can have
        var sheet = PicturePage.Sheet([[("", new(8, 8, new byte[256]))]], new string('n', 13_000), "", [], stats, 1, 1024);
        using var page = SkiaSharp.SKBitmap.Decode(sheet);
        Assert.InRange(page.Width, 1000, 5000);
    }

    /// <summary>The orange lines are whole, at the bottom, and no other text is beside or over them.</summary>
    static void SaysWhatMadeIt(SKBitmap page, SKColor paper)
    {
        static bool orange(SKColor c) => c.Red > c.Blue + 60;
        var colors = page.Pixels;
        var rows = Enumerable.Range(0, page.Height).Where(y => colors.AsSpan(y * page.Width, page.Width).ToArray().Any(orange)).ToList();
        Assert.True(rows.Count > 8, $"{rows.Count} orange rows");
        Assert.InRange(rows[^1], page.Height * 8 / 10, page.Height - 2);
        for (int y = rows[0]; y < page.Height; y++)
        {
            var row = colors[(y * page.Width)..((y + 1) * page.Width)];
            Assert.Equal((paper, paper), (row[0], row[^1]));
            Assert.DoesNotContain(row, c => c != paper && Math.Abs(c.Red - c.Blue) < 3 && Math.Abs(c.Red - paper.Red) > 20);   // gray text
        }
    }

    [Fact]
    public void Every_picture_and_the_movie_say_what_made_them()
    {
        Assert.Equal(["Made with SF Ship Export by Richard Bejtlich (taosecurity)", "https://github.com/taosecurity/sf-ship-export"], ProductInfo.MadeWith);
        var ship = new Picture(8, 8, new byte[256]);
        foreach (var (paper, color) in new[] { (Paper.Black, SKColors.Black), (Paper.White, SKColors.White) })
            foreach (int size in new[] { ShipPictures.MinSize, ShipPictures.DefaultSize })
            {
                using var view = Decoded(PicturePage.Single(ship, ShipView.Of("port"), "Box", "", Many, 1, size, paper));
                using var sheet = Decoded(PicturePage.Sheet([[("", ship)]], "Box", "", [ShipPictures.Drawn], Many, 1, size, paper));
                using var deck = Decoded(PicturePage.Sheet([[("", ship)]], "Box", "", [], null, 1, size, paper));
                foreach (var page in new[] { view, sheet, deck }) SaysWhatMadeIt(page, color);
            }
        // also with more statistics than a movie has room for in the usual size
        var more = new StatBlock([.. Enumerable.Repeat(new StatLine("Class", "C"), 40)], Many.Systems, Many.Weapons, Many.Equipment);
        foreach (var stats in new[] { Many, more })
        {
            using var movie = Decoded(PicturePage.Png(PicturePage.Movie("Box", "", stats, 1080)));
            SaysWhatMadeIt(movie, SKColors.Black);
        }
    }

    [Fact]
    public void The_statistics_name_the_parts_that_do_the_work()
    {
        using var g = new Game(game.Data);
        var stats = new ShipFacts(ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(MadeUpGame.Ship), "test"), g).Stats;
        Assert.Equal(["Class", "Hull", "Mass", "Cargo", "Crew", "Passengers", "Fuel"], stats.Ship.Select(l => l.Label));
        Assert.Equal("B", stats.Ship[0].Value);
        Assert.Equal(new StatLine("Reactor", "Part901", "1 power"), stats.Systems[0]);
        Assert.Equal(new StatLine("Jammer", "none"), stats.Systems.First(l => l.Label == "Jammer"));
        Assert.StartsWith("1 x ", Assert.Single(stats.Weapons).Value);
    }

    [Fact]
    public void A_movie_starts_with_the_tilted_view_and_keeps_the_ship_in_the_picture()
    {
        using var g = new Game(game.Data);
        var ship = ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(MadeUpGame.Ship), "test");
        using var none = new CancellationTokenSource();
        var frames = ShipMovie.Of(ship, g, new(ship, g)).Preview(180, none.Token);
        int n = 0;
        foreach (var jpeg in frames)
        {
            if (n++ % 40 != 0) continue;
            using var page = Decoded(jpeg);
            Assert.Equal((320, 180), (page.Width, page.Height));
            var ink = Enumerable.Range(0, 180).SelectMany(y => Enumerable.Range(0, 195).Where(x => page.GetPixel(x, y).Red > 60).Select(x => (x, y))).ToList();
            Assert.True(ink.Count > 50 && ink.Min(p => p.x) >= 8 && ink.Max(p => p.x) <= 188 && ink.Min(p => p.y) >= 1 && ink.Max(p => p.y) <= 178, $"picture {n}: {ink.Count}");
        }
        Assert.Equal(ShipMovie.Frames, n);
    }

    /// <summary>On Linux a movie needs ffmpeg, which not every PC that runs the tests has.</summary>
    internal static bool CanWriteMovies => OperatingSystem.IsWindows() || FfmpegMovie.Installed() != null;

    [Fact]
    public void Ffmpeg_comes_from_the_path_and_never_from_the_current_folder()
    {
        var (path, was) = (Environment.GetEnvironmentVariable("PATH"), Environment.CurrentDirectory);
        File.WriteAllText(At("ffmpeg"), "not this one");
        try
        {
            Environment.CurrentDirectory = Dir;
            Environment.SetEnvironmentVariable("PATH", string.Join(Path.PathSeparator, "", ".", At("none")));
            Assert.Null(FfmpegMovie.Installed());
            Directory.CreateDirectory(At("bin"));
            File.WriteAllText(At("bin", "ffmpeg"), "this one");
            Environment.SetEnvironmentVariable("PATH", string.Join(Path.PathSeparator, ".", At("bin")));
            Assert.Equal(At("bin", "ffmpeg"), FfmpegMovie.Installed());
        }
        finally { Environment.SetEnvironmentVariable("PATH", path); Environment.CurrentDirectory = was; }
    }

    [Fact]
    public void A_movie_file_is_whole_or_not_there()
    {
        using var g = new Game(game.Data);
        var ship = ShipDesign.Read(System.Text.Encoding.UTF8.GetBytes(MadeUpGame.Ship), "test");
        var movie = ShipMovie.Of(ship, g, new(ship, g));
        using var stop = new CancellationTokenSource();
        var said = CanWriteMovies ? (Exception)Assert.ThrowsAny<OperationCanceledException>(() => movie.Save(At("movie"), new Now(n => { if (n == 3) stop.Cancel(); }), stop.Token))
            : Assert.Throws<UserError>(() => movie.Save(At("movie")));
        Assert.True(CanWriteMovies || said.Message.Contains("ffmpeg"), said.Message);
        Assert.Empty(Directory.GetFiles(At("movie")));
        File.WriteAllText(At("movie", ShipPictures.Stem(ship.Name) + "-movie.mp4"), "mine");
        Assert.Contains("already there", Assert.Throws<UserError>(() => movie.Save(At("movie"))).Message);
        if (!CanWriteMovies) return;
        using (var file = MovieFile.Create(At("small.mp4"), 320, 180))
        {
            for (int i = 0; i < 30; i++) file.Add(MovieFile.Nv12([.. Enumerable.Repeat((byte)(8 * i), 4 * 320 * 180)], 320, 180));
            file.Finish();
            file.Dispose();   // twice does no harm
        }
        Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(At("small.mp4")), 4, 4));
    }

    sealed class Now(Action<int> then) : IProgress<int> { public void Report(int value) => then(value); }

    [Fact]
    public void Video_colors_are_the_ones_of_the_standard()
    {
        byte[] Of(byte r, byte g, byte b) => MovieFile.Nv12([.. Enumerable.Repeat(new[] { r, g, b, (byte)255 }, 4).SelectMany(p => p)], 2, 2);
        Assert.Equal([16, 16, 16, 16, 128, 128], Of(0, 0, 0));
        Assert.Equal([235, 235, 235, 235, 128, 128], Of(255, 255, 255));
        Assert.Equal([63, 63, 63, 63, 102, 240], Of(255, 0, 0));   // BT.709: Y 0.2126, Cb -0.1146, Cr 0.5
    }

    [Fact]
    public void The_cache_gives_back_the_pictures_and_keeps_the_newest()
    {
        var why = new List<Exception>();
        var cache = new PictureCache(At("pictures"), why.Add);
        var set = new PictureSet([new("tilted", [1, 2, 3], [5, 6]), new("sheet", [4], [7])], "Length 1.0 m", ["a note"]);
        cache.Write("0123456789abcdef0123456789abcdef", set);
        var back = cache.Read("0123456789abcdef0123456789abcdef")!;
        Assert.True(back != null && why.Count == 0, string.Join("\n", why));
        Assert.Equal((set.Size, "a note"), (back.Size, back.Notes[0]));
        Assert.Equal(["tilted", "sheet"], back.Pictures.Select(p => p.Name));
        Assert.Equal([1, 2, 3], back.Pictures[0].Png);
        Assert.Equal([5, 6], back.Pictures[0].White);
        Assert.Null(cache.Read("ffffffffffffffffffffffffffffffff"));
        Assert.Empty(why);   // not kept is no failure
        File.Delete(At("pictures", "0123456789abcdef0123456789abcdef", "sheet-white.png"));
        Assert.Null(cache.Read("0123456789abcdef0123456789abcdef"));
        Assert.Contains("sheet-white.png", Assert.Single(why).Message);
        cache.Write("0123456789abcdef0123456789abcdef", set);   // drawn again, and kept in place of the damaged one
        Assert.Equal([7], cache.Read("0123456789abcdef0123456789abcdef")!.Pictures[1].White);
    }
}
