using System.Numerics;

namespace ShipExport.Core.Drawing;

/// <summary>One model in its place in the ship.</summary>
/// <param name="Turn">The rows of its rotation.</param>
/// <param name="Part">The part it belongs to, or null for a decoration.</param>
/// <param name="Paint">The first paint color that is set, 0 to 255, or null.</param>
internal sealed record SceneItem(string Model, string Record, Vector3 Position, Vector3[] Turn, float Scale, int? Part, Vector3? Paint);

/// <summary>A side to look from: the direction the camera looks and what is up, in the ship's space (+y is the bow, +x starboard).</summary>
public sealed record ShipView(string Name, Vector3 Forward, Vector3 Up)
{
    /// <summary>The tilted view looks from the port side, so the bow is on the left.</summary>
    public static readonly IReadOnlyList<ShipView> All =
    [
        new("bow", new(0, -1, 0), Vector3.UnitZ), new("stern", new(0, 1, 0), Vector3.UnitZ),
        new("port", new(1, 0, 0), Vector3.UnitZ), new("starboard", new(-1, 0, 0), Vector3.UnitZ),
        new("top", new(0, 0, -1), Vector3.UnitY), new("bottom", new(0, 0, 1), Vector3.UnitY),
        new("tilted", new(0.62f, -0.68f, -0.39f), Vector3.UnitZ),
    ];
    public static ShipView Of(string name) => All.First(v => v.Name == name);

    /// <summary>The picture's right, the camera's forward and the picture's up.</summary>
    internal Vector3[] Basis()
    {
        var forward = Vector3.Normalize(Forward);
        var right = Vector3.Normalize(Vector3.Cross(forward, Up));
        return [right, forward, Vector3.Cross(right, forward)];
    }
}

/// <summary>A square picture, four bytes a pixel: red, green, blue and 255.</summary>
public sealed record Picture(int Width, int Height, byte[] Rgba);

/// <summary>A ship's triangles and colors, ready to draw from any side. A port of ship_render.py's Model.</summary>
internal sealed class ShipModel
{
    /// <summary>The most triangles drawn. A large ship has about 2 million.</summary>
    const int MaxTriangles = 30_000_000;
    /// <summary>Caps of two parts this close, in meters, cover a joint between them.</summary>
    const float Joined = 0.25f;
    /// <summary>What a deck plan shows above and below the deck's floor, in meters.</summary>
    internal const float CutAbove = 1.8f, CutBelow = 0.6f;
    /// <summary>Each picture is drawn this much finer and then averaged.</summary>
    const int Finer = 2;
    internal static readonly Vector3 Gray = new(150, 150, 155), Glass = new(48, 66, 88), Structure = new(178, 180, 186), Decoration = new(232, 135, 40), Background = new(0);

    readonly Vector3[] corners, colors, normals;
    readonly bool[] loose;
    // Draw's working memory, about 100 MB. A movie uses it 600 times, and one model draws one picture at a time.
    Vector3[] flat = [];                       // pixel x, pixel y, depth
    int[] owner = [];
    float[] depth = [];
    List<int>[][] sorted = [];

    /// <summary>The models that can't be drawn: name and reason.</summary>
    public IReadOnlyList<(string Model, string Why)> Missing { get; }
    public int Triangles => colors.Length;
    /// <summary>In meters: x across, y along, z up.</summary>
    public Vector3 Size { get; }
    /// <summary>The middle of the box around the ship.</summary>
    public Vector3 Middle { get; }

    ShipModel(Vector3[] corners, Vector3[] colors, bool[] loose, IReadOnlyList<(string, string)> missing)
    {
        (this.corners, this.colors, this.loose, Missing) = (corners, colors, loose, missing);
        normals = new Vector3[colors.Length];
        Parallel.For(0, colors.Length, i =>
        {
            var n = Vector3.Cross(corners[3 * i + 1] - corners[3 * i], corners[3 * i + 2] - corners[3 * i]);
            normals[i] = n.Length() is > 0 and var l ? n / l : n;
        });
        var (low, high) = Extent([Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ]);
        (Size, Middle) = (high - low, (high + low) / 2);
    }

    /// <summary>Puts the models in their places.</summary>
    /// <param name="plan">colors for a deck plan: gray for the ship, orange for decorations</param>
    /// <exception cref="UserError">Nothing can be drawn.</exception>
    public static ShipModel Of(IReadOnlyList<SceneItem> scene, ModelFiles files, bool plan, CancellationToken cancel)
    {
        var items = WithoutJoinedCaps(scene);
        var shapes = new Dictionary<string, ModelShape?>(StringComparer.OrdinalIgnoreCase);
        var missing = new List<(string, string)>();
        long total = 0;
        foreach (var item in items)
        {
            cancel.ThrowIfCancellationRequested();
            if (!shapes.TryGetValue(item.Model, out var shape))
            {
                shapes[item.Model] = shape = files.Load(item.Model, out var why);
                if (why != null) missing.Add((item.Model, why));
            }
            total += shape == null ? 0 : (shape.Solid.Length + shape.Glass.Length) / 3;
        }
        if (total == 0) throw new UserError("None of this ship's models can be read, so there is nothing to draw. Check that the game's archives are in the Data folder.");
        if (total > MaxTriangles) throw new UserError($"This ship has {total:N0} triangles, too many to draw (the most is {MaxTriangles:N0}).");
        var corners = new Vector3[3 * total];
        var colors = new Vector3[total];
        var loose = new bool[total];
        int at = 0;
        foreach (var item in items)
        {
            if (shapes[item.Model] is not { } shape) continue;
            var color = plan ? item.Part == null ? Decoration : Structure : item.Paint ?? Gray;
            foreach (var (points, paint) in new[] { (shape.Solid, color), (shape.Glass, Glass) })
            {
                Array.Fill(colors, paint, at, points.Length / 3);
                Array.Fill(loose, item.Part == null, at, points.Length / 3);
                for (int i = 0; i < points.Length; i++)
                    corners[3 * at + i] = new Vector3(Vector3.Dot(item.Turn[0], points[i]), Vector3.Dot(item.Turn[1], points[i]), Vector3.Dot(item.Turn[2], points[i])) * item.Scale + item.Position;
                at += points.Length / 3;
            }
        }
        return new(corners, colors, loose, missing);
    }

    /// <summary>Every part lists a cap for each of its snap points, also where a neighbor covers it.</summary>
    static List<SceneItem> WithoutJoinedCaps(IReadOnlyList<SceneItem> items)
    {
        static bool IsCap(SceneItem i) => i.Part != null && i.Record.StartsWith("SMOD_Plug_", StringComparison.OrdinalIgnoreCase);
        var caps = items.Where(IsCap).ToList();
        return [.. items.Where(a => !IsCap(a) || !caps.Any(b => b.Part != a.Part && Vector3.Distance(a.Position, b.Position) < Joined))];
    }

    /// <summary>The lowest and highest point along three directions.</summary>
    public (Vector3 Low, Vector3 High) Extent(Vector3[] rows)
    {
        var found = new (Vector3 Low, Vector3 High)[64];
        Parallel.For(0, found.Length, part =>
        {
            Vector3 low = new(float.MaxValue), high = new(float.MinValue);
            foreach (var p in corners.AsSpan(Share(part, corners.Length)..Share(part + 1, corners.Length)))
            {
                var q = new Vector3(Vector3.Dot(p, rows[0]), Vector3.Dot(p, rows[1]), Vector3.Dot(p, rows[2]));
                (low, high) = (Vector3.Min(low, q), Vector3.Max(high, q));
            }
            found[part] = (low, high);
        });
        return found.Aggregate((a, b) => (Vector3.Min(a.Low, b.Low), Vector3.Max(a.High, b.High)));
    }

    /// <summary>Where one of 64 equal parts of so many things begins.</summary>
    static int Share(int part, int count) => (int)((long)count * part / 64);

    /// <summary>Pixels a meter that fit every view into a square picture with a margin, so that all views have one scale.</summary>
    public double ScaleFor(int size)
    {
        double longest = ShipView.All.Max(v => Extent(v.Basis()) is var (low, high) ? Math.Max((double)high.X - low.X, (double)high.Z - low.Z) : 0);
        return 0.92 * size / (longest > 0 ? longest : 1);
    }

    /// <summary>Draws the ship, centered, at this many pixels a meter. Not for two threads at once.</summary>
    /// <param name="turning">for a movie: the ship's own middle stays in the picture's, so that it doesn't sway</param>
    /// <param name="floor">For a deck plan: the height of the deck's floor. Only that deck is drawn, without its ceiling.</param>
    /// <param name="next">Up to where the deck's decorations are drawn all the same: where the next deck's plan begins.</param>
    public Picture Draw(ShipView view, double scale, int size, float? floor = null, float next = float.PositiveInfinity, bool turning = false)
    {
        var rows = view.Basis();
        int w = size * Finer;
        float k = (float)(scale * Finer);
        var (low, high) = turning ? (Middle, Middle) : Extent(rows);
        float midX = turning ? Vector3.Dot(Middle, rows[0]) : (float)(((double)low.X + high.X) / 2), midY = turning ? Vector3.Dot(Middle, rows[2]) : (float)(((double)low.Z + high.Z) / 2);
        if (flat.Length == 0) flat = new Vector3[corners.Length];
        if (owner.Length != w * w) (owner, depth) = (new int[w * w], new float[w * w]);
        Parallel.For(0, 64, part =>
        {
            for (int i = Share(part, flat.Length), end = Share(part + 1, flat.Length); i < end; i++)
                flat[i] = new(w / 2f + (Vector3.Dot(corners[i], rows[0]) - midX) * k, w / 2f - (Vector3.Dot(corners[i], rows[2]) - midY) * k, Vector3.Dot(corners[i], rows[1]));
        });
        float farthest = floor is { } f1 ? -(f1 - CutBelow) : float.PositiveInfinity;
        // Each thread draws all triangles in its own rows, in their order, so the picture doesn't depend on the threads.
        int bands = Environment.ProcessorCount * 4;
        Sort(w, bands);
        Parallel.For(0, bands, band =>
        {
            int top = w * band / bands, end = w * (band + 1) / bands;
            owner.AsSpan(top * w, (end - top) * w).Fill(-1);
            depth.AsSpan(top * w, (end - top) * w).Fill(float.PositiveInfinity);
            Fill(w, sorted.Select(s => s[band]), top, end - 1, floor is { } f2 ? -(f2 + CutAbove) : float.NegativeInfinity, floor == null ? float.NegativeInfinity : -next, farthest);
        });

        var light = Vector3.Normalize(new Vector3(-0.45f, -0.75f, 0.55f));   // fixed to the camera: upper left, in front
        var toLight = rows[0] * light.X + rows[1] * light.Y + rows[2] * light.Z;
        // A line goes where the depth jumps by more than this, so one surface in front of another of the same color still shows.
        float limit = (float)Math.Max(0.3, 3 / (double)k);
        Vector3 Color(int x, int y)
        {
            int at = y * w + x;
            if (owner[at] < 0) return Background;
            float lit = Math.Abs(Vector3.Dot(normals[owner[at]], toLight));
            var paint = colors[owner[at]];
            // the last term lifts dark paint, or its shapes would be lost in black
            var c = Vector3.Clamp(paint * (0.36f + 0.68f * lit) + new Vector3(6) + 62 * lit * lit * (Vector3.One - paint / 255), Vector3.Zero, new(255));
            if (floor is { } f3) c *= 0.62f + 0.38f * Math.Clamp((-depth[at] - f3) / CutAbove, 0, 1);   // the floor darker than what stands on it
            bool edge = false;
            foreach (int n in (ReadOnlySpan<int>)[(y + w - 1) % w * w + x, (y + 1) % w * w + x, y * w + (x + w - 1) % w, y * w + (x + 1) % w])
                edge |= owner[n] < 0 || depth[at] - depth[n] > limit;
            return edge ? c * 0.45f : c;
        }
        var rgba = new byte[size * size * 4];
        Parallel.For(0, size, y =>
        {
            // only the part of the row that has the ship in it
            int from = w, to = -1;
            for (int j = 0; j < Finer; j++)
            {
                var row = owner.AsSpan((y * Finer + j) * w, w);
                if (row.IndexOfAnyExcept(-1) is >= 0 and var first) (from, to) = (Math.Min(from, first), Math.Max(to, row.LastIndexOfAnyExcept(-1)));
            }
            for (int x = from / Finer; x <= to / Finer && to >= 0; x++)
            {
                var sum = Vector3.Zero;
                int covered = 0;
                for (int j = 0; j < Finer; j++)
                    for (int i = 0; i < Finer; i++)
                    {
                        sum += Color(x * Finer + i, y * Finer + j);
                        if (owner[(y * Finer + j) * w + x * Finer + i] >= 0) covered++;
                    }
                sum = sum / (Finer * Finer) + new Vector3(0.5f);
                int o = 4 * (y * size + x);
                (rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]) = ((byte)sum.X, (byte)sum.Y, (byte)sum.Z, (byte)(255 * covered / (Finer * Finer)));   // how much of it the ship covers, so that it fits on any paper
            }
        });
        return new(size, size, rgba);
    }

    /// <summary>Sorts the triangles that can have a pixel in each band of rows, in their order: a list for each of 64 parts of them and
    /// each band. In a picture of a whole ship most triangles lie between the pixels, and they are left out here.</summary>
    void Sort(int w, int bands)
    {
        if (sorted.Length == 0) sorted = [.. Enumerable.Range(0, 64).Select(_ => Enumerable.Range(0, bands).Select(_ => new List<int>()).ToArray())];
        var p = flat;
        var bandOf = new int[w];
        for (int band = 0; band < bands; band++) Array.Fill(bandOf, band, w * band / bands, w * (band + 1) / bands - w * band / bands);
        Parallel.For(0, sorted.Length, part =>
        {
            var mine = sorted[part];
            foreach (var list in mine) list.Clear();
            for (int i = Share(part, colors.Length), end = Share(part + 1, colors.Length); i < end; i++)
            {
                Vector3 A = p[3 * i], B = p[3 * i + 1], C = p[3 * i + 2];
                int y0 = Math.Max(0, First(A.Y, B.Y, C.Y)), y1 = Math.Min(w - 1, Last(A.Y, B.Y, C.Y));
                if (y1 < y0 || Math.Min(w - 1, Last(A.X, B.X, C.X)) < Math.Max(0, First(A.X, B.X, C.X))) continue;
                for (int band = bandOf[y0]; band <= bandOf[y1]; band++) mine[band].Add(i);
            }
        });
    }

    /// <summary>The first and the last row or column whose middle a triangle can cover.</summary>
    static int First(float a, float b, float c) => (int)Math.Ceiling(Math.Min(a, Math.Min(b, c)) - 0.5f);
    static int Last(float a, float b, float c) => (int)Math.Floor(Math.Max(a, Math.Max(b, c)) - 0.5f);

    /// <summary>Finds the nearest triangle of each pixel in some rows. Nearer than <paramref name="nearest"/> (for a decoration
    /// <paramref name="nearestLoose"/>) or past <paramref name="farthest"/> is cut away.</summary>
    void Fill(int w, IEnumerable<List<int>> triangles, int top, int bottom, float nearest, float nearestLoose, float farthest)
    {
        var (p, owner, depth) = (flat, this.owner, this.depth);
        foreach (var some in triangles)
        foreach (int i in some)
        {
            Vector3 A = p[3 * i], B = p[3 * i + 1], C = p[3 * i + 2];
            int y0 = Math.Max(top, First(A.Y, B.Y, C.Y)), y1 = Math.Min(bottom, Last(A.Y, B.Y, C.Y));
            int x0 = Math.Max(0, First(A.X, B.X, C.X)), x1 = Math.Min(w - 1, Last(A.X, B.X, C.X));
            float byc = B.Y - C.Y, cxb = C.X - B.X, cya = C.Y - A.Y, axc = A.X - C.X;
            float area = byc * axc + cxb * (A.Y - C.Y);
            if (!(Math.Abs(area) > 1e-9f)) continue;
            float cut = loose[i] ? nearestLoose : nearest;
            for (int y = y0; y <= y1; y++)
            {
                double gy = y + 0.5 - C.Y;
                int from = x0, to = x1;
                if (to - from > 8)
                {
                    // a long thin triangle covers little of its box: only the row's part near it is looked at
                    double sa = byc / (double)area, sb = cya / (double)area, ka = cxb * gy / area, kb = axc * gy / area, left = from, right = to;
                    Narrow(sa, ka, C.X, ref left, ref right);
                    Narrow(sb, kb, C.X, ref left, ref right);
                    Narrow(-sa - sb, 1 - ka - kb, C.X, ref left, ref right);
                    if (!(left <= right)) continue;
                    (from, to) = (Math.Max(from, (int)left), Math.Min(to, (int)right));
                }
                for (int x = from; x <= to; x++)
                {
                    double gx = x + 0.5 - C.X, a = (byc * gx + cxb * gy) / area, b = (cya * gx + axc * gy) / area, c = 1 - a - b;
                    if (a < -1e-4 || b < -1e-4 || c < -1e-4) continue;
                    float z = (float)(a * A.Z + b * B.Z + c * C.Z);
                    int at = y * w + x;
                    if (z > depth[at] || z < cut || z > farthest) continue;
                    (depth[at], owner[at]) = (z, i);
                }
            }
        }
    }

    /// <summary>Cuts a row to the pixels where slope * gx + start can be at least -1e-4, and two pixels more on each side.</summary>
    static void Narrow(double slope, double start, float zero, ref double left, ref double right)
    {
        if (slope == 0) return;
        double edge = (-1e-4 - start) / slope + zero - 0.5;
        if (slope > 0) left = Math.Max(left, edge - 2); else right = Math.Min(right, edge + 2);
    }

    /// <summary>The floor heights of a ship's decks, lowest first: where most of each part's floor models are. A part whose second
    /// floor has over a third as many as its first counts for both.</summary>
    public static IReadOnlyList<float> Floors(IEnumerable<SceneItem> items)
    {
        var found = new Dictionary<double, int>();
        var floors = items.Where(i => i.Part != null && i.Record.Contains("floor", StringComparison.OrdinalIgnoreCase) && !i.Record.Contains("pipe", StringComparison.OrdinalIgnoreCase));
        foreach (var part in floors.GroupBy(i => i.Part))
        {
            var heights = part.GroupBy(i => Math.Round((double)i.Position.Z, 1)).ToDictionary(g => g.Key, g => g.Count());
            foreach (var (z, count) in heights) if (count > heights.Values.Max() / 3.0) found[z] = found.GetValueOrDefault(z) + 1;
        }
        var decks = new List<float>();
        foreach (var (z, _) in found.OrderByDescending(f => f.Value))
            if (decks.All(d => Math.Abs(z - d) >= 2.5)) decks.Add((float)z);   // decks are 3.5 m apart
        decks.Sort();
        return decks;
    }
}
