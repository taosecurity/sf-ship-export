using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace ShipExport.Core.Drawing;

/// <summary>What a page is drawn on: black for the screen, white for a printer.</summary>
internal enum Paper { Black, White }

/// <summary>Ship pictures on black or white pages, with the ship's name, a scale its statistics and who made the program. All text but that last one is in capitals.</summary>
internal static class PicturePage
{
    /// <summary>A color of the text and the lines: on black, and on white.</summary>
    readonly record struct Ink(SKColor OnBlack, SKColor OnWhite) { public SKColor On(Paper paper) => paper == Paper.White ? OnWhite : OnBlack; }
    static readonly Ink Ground = new(SKColors.Black, SKColors.White), Text = new(new(212, 212, 212), new(30, 30, 30)), Quiet = new(new(156, 156, 156), new(69, 69, 69)), Rule = new(new(70, 70, 70), new(170, 170, 170)),
        Orange = new(new(232, 135, 40), new(232, 135, 40));   // as the decorations on a deck plan, ShipModel.Decoration
    /// <summary>Chakra Petch Medium comes with the program, so that a picture looks the same on every PC.</summary>
    static readonly SKTypeface Face = SKTypeface.FromStream(typeof(PicturePage).Assembly.GetManifestResourceStream("ChakraPetch-Medium.ttf"));
    const string NoBonuses = "Skill and crew bonuses not included";

    public static byte[] Png(Picture picture)
    {
        using var bitmap = Bitmap(picture);
        return Encoded(bitmap, SKEncodedImageFormat.Png, 100);
    }

    public static byte[] Jpeg(Picture picture)
    {
        using var bitmap = Bitmap(picture);
        return Encoded(bitmap, SKEncodedImageFormat.Jpeg, 88);
    }

    /// <param name="alpha">Premul lets the paper show where the ship covers only a part of a pixel, or none.</param>
    static SKBitmap Bitmap(Picture p, SKAlphaType alpha = SKAlphaType.Opaque)
    {
        var bitmap = new SKBitmap(new SKImageInfo(p.Width, p.Height, SKColorType.Rgba8888, alpha));
        Marshal.Copy(p.Rgba, 0, bitmap.GetPixels(), p.Rgba.Length);
        return bitmap;
    }

    static SKBitmap Blank(int width, int height, Paper paper)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        bitmap.Erase(Ground.On(paper));
        return bitmap;
    }

    static byte[] Encoded(SKBitmap bitmap, SKEncodedImageFormat format, int quality)
    {
        using var data = bitmap.Encode(format, quality) ?? throw new IOException("the picture couldn't be encoded");
        return data.ToArray();
    }

    /// <summary>Cuts a square picture down to the ship and a margin.</summary>
    public static Picture Crop(ShipModel model, ShipView view, Picture p, double scale)
    {
        int size = p.Width, pad = Math.Max(6, size / 50);
        var (low, high) = model.Extent(view.Basis());
        int w = Math.Min(size, (int)Math.Ceiling((high.X - low.X) * scale) + 2 * pad), h = Math.Min(size, (int)Math.Ceiling((high.Z - low.Z) * scale) + 2 * pad);
        return Cut(p, (size - w) / 2, (size - h) / 2, w, h);
    }

    /// <summary>Cuts a picture down to what is drawn in it.</summary>
    public static Picture Covered(Picture p)
    {
        int left = p.Width, right = -1, top = p.Height, bottom = -1;
        for (int y = 0; y < p.Height; y++)
            for (int x = 0; x < p.Width; x++)
                if (p.Rgba[4 * (y * p.Width + x) + 3] != 0) (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
        if (right < 0) return p;
        return Cut(p, left, top, right - left + 1, bottom - top + 1);
    }

    static Picture Cut(Picture p, int left, int top, int w, int h)
    {
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++) Array.Copy(p.Rgba, 4 * ((top + y) * p.Width + left), rgba, 4 * y * w, 4 * w);
        return new(w, h, rgba);
    }

    /// <summary>The smallest width of a page, so that its text can be read.</summary>
    const int Narrowest = 640;

    /// <summary>One view with its name, its scale and the statistics below it. The page grows where the text would touch the ship.</summary>
    /// <param name="ship">the view, cut down to the ship</param>
    /// <param name="scale">pixels a meter in the picture</param>
    /// <param name="size">the size of the uncut picture</param>
    /// <param name="part">the highlighted part, whose statistics stand below the ship in place of the ship's</param>
    public static byte[] Single(Picture ship, ShipView view, string name, string measured, StatBlock stats, double scale, int size, Paper paper = Paper.Black, PartKind? part = null)
    {
        int wide = Math.Max(size, Narrowest);
        float u = wide / 1024f, edge = 24 * u;
        bool tilted = view.Name == "tilted";
        double bar = Meters(scale, tilted ? size / 5.0 : size / 4.0);
        var arms = tilted ? Arms(view, bar * scale) : [];
        // the bars' corner is so far in that the ones to the left fit
        float corner = tilted ? edge + Math.Max(60 * u, 30 * u - arms.Min(a => a.Go.X)) : 0, below = tilted ? -arms.Min(a => a.Go.Y) + 90 * u : 80 * u;
        float above = tilted ? 140 * u : 105 * u;
        float top = Math.Max((size - ship.Height) / 2f, above), foot = top + ship.Height + Math.Max((size - ship.Height) / 2f, below);
        using var measure = new Pen(null, 19 * u, paper);
        Column[] upper = [new("Ship", stats.Ship), new("Systems", stats.Systems)], lower = [new("Weapons", stats.Weapons, NoBonuses)];
        if (part != null) (upper, lower) = ([new("Highlighted", [new("Part", ShipFacts.Short(part.Name)), new("On this ship", ShipFacts.Number(part.Count))])],
            [new(part.Count > 1 ? "Statistics per part" : "Statistics", part.Lines.Count > 0 ? part.Lines : [new(null, "none")], NoBonuses)]);
        float upperHigh = High(measure, upper), credit = foot + 16 * u + upperHigh + 24 * u + High(measure, lower), high = credit + 14 * u + MadeWithHigh(u) + edge;

        using var page = Blank(wide, (int)Math.Ceiling(high), paper);
        using var canvas = new SKCanvas(page);
        Put(canvas, ship, (wide - ship.Width) / 2, (int)top);
        using (var big = new Pen(canvas, 33 * u, paper)) big.Write(name, edge, 14 * u, Text, most: wide - 2 * edge);
        using (var middle = new Pen(canvas, 22 * u, paper)) middle.Write(view.Name, edge, 64 * u, Quiet);
        using var pen = new Pen(canvas, 19 * u, paper);
        if (tilted)
        {
            pen.Write(measured, edge, 100 * u, Quiet);
            float y = foot - 39 * u;
            foreach (var (label, go) in arms)
            {
                var (x1, y1) = (corner + go.X, y + go.Y);
                var side = Vector2.Normalize(new(-go.Y, go.X)) * 7 * u;
                pen.Line(corner, y, x1, y1, Text);
                pen.Line(x1 - side.X, y1 - side.Y, x1 + side.X, y1 + side.Y, Text);
                float w = pen.Width(label);
                if (label == "Length") pen.Write(label, x1 + 12 * u, y1 - 12 * u, Quiet);
                else pen.Write(label, Math.Max(edge, x1 - w / 2), y1 - 34 * u, Quiet);
            }
            pen.Write($"Each bar {Number(bar)} m", corner + 40 * u, y - 10 * u, Text);
        }
        else Bar(pen, edge, foot - 39 * u, bar, scale);
        float at = foot + 16 * u;
        Columns(pen, upper, edge, at, wide - 2 * edge);
        Columns(pen, lower, edge, at + upperHigh + 24 * u, wide - 2 * edge);
        MadeWith(canvas, edge, credit + 14 * u, u, paper);
        canvas.Flush();
        return Encoded(page, SKEncodedImageFormat.Png, 100);
    }

    /// <summary>Where a bar of this length along the ship, across it and up ends in the picture, in pixels.</summary>
    static (string Label, Vector2 Go)[] Arms(ShipView view, double length)
    {
        var rows = view.Basis();
        Vector2 Flat(Vector3 v) => new Vector2(Vector3.Dot(v, rows[0]), -Vector3.Dot(v, rows[2])) * (float)length;
        return [("Length", Flat(-Vector3.UnitY)), ("Width", Flat(Vector3.UnitX)), ("Height", Flat(Vector3.UnitZ))];
    }

    /// <summary>All views on one page, in rows, with one scale. For deck plans: with labels and without statistics.</summary>
    /// <param name="scale">pixels a meter in the pictures</param>
    /// <param name="size">the size of one uncut picture, which the text and the margins follow</param>
    public static byte[] Sheet(IReadOnlyList<IReadOnlyList<(string Label, Picture Picture)>> rows, string title, string subtitle, IReadOnlyList<string> notes, StatBlock? stats, double scale, int size, Paper paper = Paper.Black)
    {
        float u = Math.Max(size, 512) / 1024f, edge = 30 * u, gap = 60 * u;
        title = ShipFacts.Short(title);   // the page is as wide as its title
        bool labels = rows.Any(r => r.Any(c => c.Label != ""));
        using var big = new Pen(null, 38 * u, paper);
        using var middle = new Pen(null, 22 * u, paper);
        using var small = new Pen(null, 19 * u, paper);
        using var block = new Pen(null, 27 * u, paper);
        Column[] columns = stats == null ? [] : [new("Ship", stats.Ship), new("Systems", stats.Systems), new("Weapons", stats.Weapons), .. stats.Equipment.Count > 0 ? [new Column("Equipment", stats.Equipment)] : Array.Empty<Column>()];
        float label = labels ? 34 * u : 0;
        var widths = rows.Select(r => r.Sum(c => c.Picture.Width) + (r.Count - 1) * gap).ToList();
        var heights = rows.Select(r => r.Max(c => c.Picture.Height) + label).ToList();
        int wide = (int)Math.Ceiling(2 * edge + new[] { widths.Max(), big.Width(title), middle.Width(subtitle), Smallest * Needed(block, columns), MadeWithWide(u) }.Concat(notes.Select(note => small.Width(note))).Max());
        float head = 130 * u, foot = 80 * u + notes.Count * 32 * u, statsHigh = columns.Length == 0 ? 0 : High(block, columns) + 60 * u;
        using var page = Blank(wide, (int)Math.Ceiling(head + heights.Sum() + (rows.Count - 1) * gap + foot + statsHigh + 14 * u + MadeWithHigh(u) + edge), paper);
        using var canvas = new SKCanvas(page);
        big.On(canvas); middle.On(canvas); small.On(canvas); block.On(canvas);
        big.Write(title, edge, 18 * u, Text);
        middle.Write(subtitle, edge, 78 * u, Quiet);
        float top = head;
        for (int r = 0; r < rows.Count; r++)
        {
            float left = (wide - widths[r]) / 2;
            foreach (var (name, picture) in rows[r])
            {
                small.Write(name, left, top, Quiet);
                Put(canvas, picture, (int)left, (int)(top + label + (heights[r] - label - picture.Height) / 2));
                left += picture.Width + gap;
            }
            top += heights[r] + gap;
        }
        float y = top - gap + 45 * u;
        Bar(small, edge, y, Meters(scale, wide / 4.0), scale);
        for (int n = 0; n < notes.Count; n++) small.Write(notes[n], edge, y + 30 * u + n * 32 * u, Quiet);
        if (columns.Length > 0)
        {
            float at = y + 40 * u + notes.Count * 32 * u + 30 * u;
            Columns(block, columns, edge, at, wide - 2 * edge);
            small.Write(NoBonuses, edge, at + High(block, columns) + 8 * u, Quiet);
        }
        MadeWith(canvas, edge, page.Height - edge - MadeWithHigh(u), u, paper);
        canvas.Flush();
        return Encoded(page, SKEncodedImageFormat.Png, 100);
    }

    /// <summary>The page of a movie without the ship, whose square fills the left side.</summary>
    /// <param name="high">the movie's height; its width is 16 to 9</param>
    public static Picture Movie(string name, string measured, StatBlock stats, int high)
    {
        float u = high / 1080f, left = 1200 * u, wide = 680 * u;
        using var page = Blank(high * 16 / 9, high, Paper.Black);
        using var canvas = new SKCanvas(page);
        using (var big = new Pen(canvas, 58 * u, Paper.Black)) big.Write(name, left, 58 * u, Text, most: wide);
        using (var middle = new Pen(canvas, 22 * u, Paper.Black)) middle.Write(measured, left, 142 * u, Quiet, most: wide);
        Column[] columns = [new("Ship", stats.Ship), new("Systems", stats.Systems), new("Weapons", stats.Weapons)];
        // a ship with many kinds of parts has more lines, so the letters get smaller until all of them fit
        float rows = columns.Sum(c => c.Rows.Count + 2.2f) + 1, credit = high - 30 * u - MadeWithHigh(u), room = credit - 14 * u - 215 * u;
        using var pen = new Pen(canvas, Math.Min(21 * u, room / rows / Step), Paper.Black);
        float y = 215 * u;
        foreach (var c in columns)
        {
            Columns(pen, [c], left, y, wide);
            y += High(pen, [c]) + pen.Size;
        }
        pen.Write(NoBonuses, left, y, Quiet, most: wide);
        MadeWith(canvas, left, credit, u, Paper.Black);
        canvas.Flush();
        var rgba = new byte[page.Width * page.Height * 4];
        Marshal.Copy(page.GetPixels(), rgba, 0, rgba.Length);
        return new(page.Width, page.Height, rgba);
    }

    static void Put(SKCanvas canvas, Picture picture, int x, int y)
    {
        using var bitmap = Bitmap(picture, SKAlphaType.Premul);
        canvas.DrawBitmap(bitmap, x, y);
    }

    // ---- who made the program ----

    const float CreditSize = 17;
    static float MadeWithHigh(float u) => ProductInfo.MadeWith.Length * CreditSize * u * Step;
    static float MadeWithWide(float u)
    {
        using var pen = new Pen(null, CreditSize * u, Paper.Black);
        return ProductInfo.MadeWith.Max(line => pen.Width(line, asIs: true));
    }

    /// <summary>Writes the lines as they are, without capitals, so that the address can be read and typed.</summary>
    static void MadeWith(SKCanvas canvas, float x, float y, float u, Paper paper)
    {
        using var pen = new Pen(canvas, CreditSize * u, paper);
        foreach (var line in ProductInfo.MadeWith)
        {
            pen.Write(line, x, y, Orange, asIs: true);
            y += pen.Size * Step;
        }
    }

    static string Number(double v) => v.ToString(CultureInfo.InvariantCulture);
    static double Meters(double scale, double most) => new[] { 1, 2, 5, 10, 20, 50, 100 }.Where(m => m * scale <= most).DefaultIfEmpty(1).Max();

    static void Bar(Pen pen, float x, float y, double meters, double scale)
    {
        float end = x + (float)(meters * scale), tick = pen.Size * 0.47f;
        pen.Line(x, y, end, y, Text);
        pen.Line(x, y - tick, x, y + tick, Text);
        pen.Line(end, y - tick, end, y + tick, Text);
        pen.Write($"{Number(meters)} m", end + pen.Size * 0.6f, y - pen.Size * 0.62f, Text);
    }

    // ---- statistics ----

    /// <param name="Right">a remark at the right end of the title's line</param>
    sealed record Column(string Title, IReadOnlyList<StatLine> Rows, string Right = "");

    /// <summary>The height of a line, in letter sizes.</summary>
    const float Step = 1.5f;
    /// <summary>How much smaller the letters get before a text is cut.</summary>
    const float Smallest = 0.7f;

    static float High(Pen pen, IReadOnlyList<Column> columns) => (columns.Max(c => c.Rows.Count) + 1) * pen.Size * Step + pen.Size * 0.4f;

    static float LabelWidth(Pen pen, Column c) => c.Rows.Where(r => r.Label != null).Select(r => pen.Width(r.Label!) + pen.Size).DefaultIfEmpty(0).Max();
    /// <summary>The width that a column takes with nothing cut.</summary>
    static float Natural(Pen pen, Column c) => Math.Max(pen.Width(c.Title) + (c.Right == "" ? 0 : pen.Width(c.Right) + pen.Size),
        LabelWidth(pen, c) + c.Rows.Select(r => pen.Width(r.Value) + (r.End == "" ? 0 : pen.Width(r.End) + pen.Size)).DefaultIfEmpty(0).Max());
    static float Needed(Pen pen, IReadOnlyList<Column> columns) => columns.Sum(c => Natural(pen, c)) + Math.Max(0, columns.Count - 1) * pen.Size * 2.2f;

    /// <summary>Writes columns side by side across a width. They share the room that is over; without enough, all letters get smaller.</summary>
    static void Columns(Pen pen, IReadOnlyList<Column> columns, float left, float top, float wide)
    {
        float usual = pen.Size, step = usual * Step;
        if (Needed(pen, columns) > wide) pen.Size = Math.Max(usual * Smallest, usual * wide / Needed(pen, columns) * 0.99f);
        float gap = pen.Size * 2.2f, natural = columns.Sum(c => Natural(pen, c)), share = (wide - gap * (columns.Count - 1)) / Math.Max(1, natural);
        foreach (var c in columns)
        {
            float w = Natural(pen, c) * share, y = top, value = left + LabelWidth(pen, c), end = left + w;
            pen.Write(c.Title, left, y, Quiet);
            if (c.Right != "") pen.Write(c.Right, end - pen.Width(c.Right), y, Quiet);
            y += step;
            pen.Line(left, y - usual * 0.15f, end, y - usual * 0.15f, Rule);
            y += usual * 0.3f;
            foreach (var r in c.Rows)
            {
                if (r.Label != null) pen.Write(r.Label, left, y, Quiet);
                float last = r.End == "" ? 0 : pen.Width(r.End);
                pen.Write(r.Value, value, y, Text, most: end - value - (last > 0 ? last + pen.Size : 0));
                if (last > 0) pen.Write(r.End, end - last, y, Text);
                y += step;
            }
            left = end + gap;
        }
        pen.Size = usual;
    }

    /// <summary>Writes in one size; without a canvas it only measures.</summary>
    sealed class Pen(SKCanvas? canvas, float size, Paper paper) : IDisposable
    {
        readonly SKFont font = new(Face, size) { Subpixel = true };
        readonly SKPaint paint = new() { IsAntialias = true };
        SKCanvas? canvas = canvas;

        public float Size { get => font.Size; set => font.Size = value; }
        public void On(SKCanvas c) => canvas = c;
        public float Width(string text, bool asIs = false) => Letters(asIs ? text : text.ToUpperInvariant(), 0, 0, null);

        /// <param name="y">the top of the letters' line</param>
        /// <param name="most">a longer text is cut, and ends in "..."</param>
        /// <param name="asIs">without capitals</param>
        public void Write(string text, float x, float y, Ink ink, float most = float.PositiveInfinity, bool asIs = false)
        {
            if (!asIs) text = text.ToUpperInvariant();
            if (Letters(text, 0, 0, null) > most)
            {
                var runes = text.EnumerateRunes().Select(r => r.ToString()).ToList();
                int fits = 0, over = runes.Count;   // so many letters fit, and so many don't
                while (over - fits > 1)
                {
                    int half = (fits + over) / 2;
                    if (Letters(string.Concat(runes.Take(half)) + "...", 0, 0, null) > most) over = half; else fits = half;
                }
                text = string.Concat(runes.Take(fits)) + "...";
            }
            paint.Color = ink.On(paper);
            Letters(text, x, y + font.Size, canvas);
        }

        public void Line(float x0, float y0, float x1, float y1, Ink ink)
        {
            paint.Color = ink.On(paper);
            paint.StrokeWidth = Math.Max(1, font.Size / 10);
            canvas!.DrawLine(x0, y0, x1, y1, paint);
        }

        /// <summary>A letter that the font lacks comes from any installed font that has it.</summary>
        /// <returns>the width</returns>
        float Letters(string text, float x, float y, SKCanvas? on)
        {
            if (font.ContainsGlyphs(text))
            {
                on?.DrawText(text, x, y, font, paint);
                return font.MeasureText(text);
            }
            float start = x;
            foreach (var rune in text.EnumerateRunes())
            {
                var letter = rune.ToString();
                using var other = font.ContainsGlyph(rune.Value) ? null : SKFontManager.Default.MatchCharacter(rune.Value);
                using var its = other == null ? null : new SKFont(other, font.Size);
                on?.DrawText(letter, x, y, its ?? font, paint);
                x += (its ?? font).MeasureText(letter);
            }
            return x - start;
        }

        public void Dispose()
        {
            font.Dispose();
            paint.Dispose();
        }
    }
}
