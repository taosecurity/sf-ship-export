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
    /// <summary>The most triangles drawn, so that their numbers fit in an int. A large ship has about 2 million, and one with many mod parts can have over 100 million.</summary>
    const int MaxTriangles = 2_000_000_000;
    /// <summary>How many triangles are looked at before their pixels are filled. It bounds the memory that a picture of a very large ship takes.</summary>
    const int Batch = 4_000_000;
    /// <summary>Caps of two parts this close, in meters, cover a joint between them.</summary>
    const float Joined = 0.25f;
    /// <summary>What a deck plan shows above and below the deck's floor, in meters.</summary>
    internal const float CutAbove = 1.8f, CutBelow = 0.6f;
    /// <summary>A part is on a deck when its inside rises this far over the deck's floor, in meters, so that a person can stand there. Every hab and
    /// cockpit of Starfield.esm rises over 2.2 m where it belongs. What comes up from the deck below ends under 1.3 m, most of it under the floor.</summary>
    const float Standing = 1.5f;
    /// <summary>Built-in furniture has a piece of the floor in its model. What is this low over a deck's floor is gray, in meters.</summary>
    const float Underfoot = 0.1f;
    /// <summary>Each picture is drawn this much finer and then averaged.</summary>
    const int Finer = 2;
    internal static readonly Vector3 Gray = new(150, 150, 155), Glass = new(48, 66, 88), Structure = new(178, 180, 186), Decoration = new(232, 135, 40), Background = new(0);
    /// <summary>The color of highlighted parts, of their windows, and of the rest of the ship.</summary>
    internal static readonly Vector3 Lit = Decoration, LitGlass = new(150, 78, 20), Unlit = new(84, 86, 92);
    /// <summary>How strong a highlighted part's color is where something hides it.</summary>
    const float Through = 0.45f;

    /// <summary>A model in its place. The triangles of a model are in memory once, however often the ship has it.</summary>
    /// <param name="Color">the color of what isn't glass</param>
    /// <param name="First">the number of its first triangle in the ship; the solid ones come first, then the glass</param>
    sealed record Placing(SceneItem Item, ModelShape Shape, Vector3 Color, int First)
    {
        public int Part => Item.Part ?? -1;    // -1 for a decoration
        public int End => First + (Shape.Solid.Length + Shape.Glass.Length) / 3;
        public Vector3 ColorOf(int triangle) => 3 * (triangle - First) < Shape.Solid.Length ? Color : Glass;

        /// <summary>A triangle's corners in the ship's space.</summary>
        public (Vector3 A, Vector3 B, Vector3 C) Corners(int triangle)
        {
            var points = Shape.Solid;
            int at = 3 * (triangle - First);
            if (at >= points.Length) (points, at) = (Shape.Glass, at - points.Length);
            return (Placed(Item, points[at]), Placed(Item, points[at + 1]), Placed(Item, points[at + 2]));
        }

        public Vector3 Normal(int triangle)
        {
            var (a, b, c) = Corners(triangle);
            var n = Vector3.Cross(b - a, c - a);
            return n.Length() is > 0 and var l ? n / l : n;
        }
    }

    /// <summary>A triangle in the picture: each corner's pixel x, pixel y and depth.</summary>
    readonly record struct Flat(Vector3 A, Vector3 B, Vector3 C, int Triangle, bool Loose);

    readonly Placing[] models;                 // in the order of their triangles; none is empty
    readonly int parts;                        // one more than the highest part number
    float[] tops = [];                         // how high the decorations reach, and then each part
    // Draw's working memory, at most about 300 MB, and about 550 MB for the page of a small deck. A movie uses it 600 times, and one model draws one picture at a time.
    int[] owner = [];
    float[] depth = [];
    int[] litOwner = [];                       // the same for the highlighted parts alone
    float[] litDepth = [];
    List<Flat>[][] sorted = [];

    /// <summary>The models that can't be drawn: name and reason.</summary>
    public IReadOnlyList<(string Model, string Why)> Missing { get; }
    public int Triangles => models[^1].End;
    /// <summary>In meters: x across, y along, z up.</summary>
    public Vector3 Size { get; }
    /// <summary>The middle of the box around the ship.</summary>
    public Vector3 Middle { get; }

    ShipModel(Placing[] models, IReadOnlyList<(string, string)> missing)
    {
        (this.models, parts, Missing) = (models, models.Max(m => m.Part) + 1, missing);
        var (low, high) = Extent([Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ]);
        (Size, Middle) = (high - low, (high + low) / 2);
    }

    /// <summary>Puts the models in their places.</summary>
    /// <param name="plan">colors for a deck plan: gray for the ship, orange for furniture and decorations</param>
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
        var models = new List<Placing>();
        foreach (var item in items)
        {
            if (shapes[item.Model] is not { } shape || shape.Solid.Length + shape.Glass.Length == 0) continue;
            var color = plan ? item.Part == null || Furniture.Is(item.Model) ? Decoration : Structure : item.Paint ?? Gray;
            models.Add(new(item, shape, color, models.Count == 0 ? 0 : models[^1].End));
        }
        return new([.. models], missing);
    }

    /// <summary>A point of a model in the ship's space.</summary>
    internal static Vector3 Placed(SceneItem item, Vector3 p) =>
        new Vector3(Vector3.Dot(item.Turn[0], p), Vector3.Dot(item.Turn[1], p), Vector3.Dot(item.Turn[2], p)) * item.Scale + item.Position;

    /// <summary>The place in the list of the model that a triangle belongs to.</summary>
    int IndexOf(int triangle)
    {
        int low = 0, high = models.Length - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (models[middle].First <= triangle) low = middle; else high = middle - 1;
        }
        return low;
    }

    /// <summary>The models of the triangles from one number up to another, and which of each model's triangles are among them.</summary>
    IEnumerable<(Placing Model, int From, int To)> Between(int from, int to)
    {
        for (int i = IndexOf(from); i < models.Length && models[i].First < to; i++)
            yield return (models[i], Math.Max(from, models[i].First), Math.Min(to, models[i].End));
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
            void Add(Vector3 p)
            {
                var q = new Vector3(Vector3.Dot(p, rows[0]), Vector3.Dot(p, rows[1]), Vector3.Dot(p, rows[2]));
                (low, high) = (Vector3.Min(low, q), Vector3.Max(high, q));
            }
            foreach (var (model, from, to) in Between(Share(part, Triangles), Share(part + 1, Triangles)))
                for (int i = from; i < to; i++)
                {
                    var (a, b, c) = model.Corners(i);
                    Add(a); Add(b); Add(c);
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

    /// <summary>Whether any of these parts has a shape in the model.</summary>
    public bool Shows(IReadOnlySet<int> parts) => models.Any(m => parts.Contains(m.Part));

    /// <summary>Draws the ship, centered, at this many pixels a meter. Not for two threads at once.</summary>
    /// <param name="turning">for a movie: the ship's own middle stays in the picture's, so that it doesn't sway</param>
    /// <param name="floor">For a deck plan: the height of the deck's floor. Only that deck is drawn, without its ceiling.</param>
    /// <param name="next">Up to where the deck's decorations are drawn all the same: where the next deck's plan begins.</param>
    /// <param name="lit">The parts to highlight. The rest of the ship is gray, and a highlighted part shows through what hides it.</param>
    public Picture Draw(ShipView view, double scale, int size, float? floor = null, float next = float.PositiveInfinity, bool turning = false, IReadOnlySet<int>? lit = null)
    {
        var rows = view.Basis();
        int w = size * Finer;
        float k = (float)(scale * Finer);
        var (low, high) = turning ? (Middle, Middle) : Extent(rows);
        float midX = turning ? Vector3.Dot(Middle, rows[0]) : (float)(((double)low.X + high.X) / 2), midY = turning ? Vector3.Dot(Middle, rows[2]) : (float)(((double)low.Z + high.Z) / 2);
        if (owner.Length != w * w) (owner, depth) = (new int[w * w], new float[w * w]);
        Vector3 Flatten(Vector3 p) => new(w / 2f + (Vector3.Dot(p, rows[0]) - midX) * k, w / 2f - (Vector3.Dot(p, rows[2]) - midY) * k, Vector3.Dot(p, rows[1]));
        float farthest = floor is { } f1 ? -(f1 - CutBelow) : float.PositiveInfinity;
        // Each thread draws all triangles in its own rows, in their order, so the picture doesn't depend on the threads.
        int bands = Environment.ProcessorCount * 4;
        void FillAll(int[] owner, float[] depth, bool[]? only)
        {
            for (int start = 0; start < Triangles; start += Batch)
            {
                Sort(w, bands, only, start, Math.Min(Batch, Triangles - start), Flatten);
                Parallel.For(0, bands, band =>
                {
                    int top = w * band / bands, end = w * (band + 1) / bands;
                    if (start == 0)
                    {
                        owner.AsSpan(top * w, (end - top) * w).Fill(-1);
                        depth.AsSpan(top * w, (end - top) * w).Fill(float.PositiveInfinity);
                    }
                    Fill(w, owner, depth, sorted.Select(s => s[band]), top, end - 1, floor is { } f2 ? -(f2 + CutAbove) : float.NegativeInfinity, floor == null ? float.NegativeInfinity : -next, farthest);
                });
            }
        }
        FillAll(owner, depth, floor is { } deck ? StandingOn(deck) : null);
        bool[] isLit = [];
        if (lit != null)
        {
            isLit = [.. Enumerable.Range(-1, parts + 1).Select(lit.Contains)];
            if (litOwner.Length != w * w) (litOwner, litDepth) = (new int[w * w], new float[w * w]);
            FillAll(litOwner, litDepth, isLit);
        }
        bool IsLit(int triangle) => isLit[models[IndexOf(triangle)].Part + 1];

        var light = Vector3.Normalize(new Vector3(-0.45f, -0.75f, 0.55f));   // fixed to the camera: upper left, in front
        var toLight = rows[0] * light.X + rows[1] * light.Y + rows[2] * light.Z;
        // A line goes where the depth jumps by more than this, so one surface in front of another of the same color still shows.
        float limit = (float)Math.Max(0.3, 3 / (double)k);
        Vector3 Shade(int[] owner, float[] depth, int x, int y)
        {
            int at = y * w + x;
            var model = models[IndexOf(owner[at])];
            float bright = Math.Abs(Vector3.Dot(model.Normal(owner[at]), toLight));
            var paint = model.ColorOf(owner[at]);
            if (lit != null) paint = !isLit[model.Part + 1] ? Unlit : paint == Glass ? LitGlass : Lit;
            if (floor is { } under && paint == Decoration && -depth[at] - under < Underfoot) paint = Structure;
            // the last term lifts dark paint, or its shapes would be lost in black
            var c = Vector3.Clamp(paint * (0.36f + 0.68f * bright) + new Vector3(6) + 62 * bright * bright * (Vector3.One - paint / 255), Vector3.Zero, new(255));
            if (floor is { } f3) c *= 0.62f + 0.38f * Math.Clamp((-depth[at] - f3) / CutAbove, 0, 1);   // the floor darker than what stands on it
            bool edge = false;
            foreach (int n in (ReadOnlySpan<int>)[(y + w - 1) % w * w + x, (y + 1) % w * w + x, y * w + (x + w - 1) % w, y * w + (x + 1) % w])
                edge |= owner[n] < 0 || depth[at] - depth[n] > limit;
            return edge ? c * 0.45f : c;
        }
        Vector3 Color(int x, int y)
        {
            int at = y * w + x;
            if (owner[at] < 0) return Background;
            var c = Shade(owner, depth, x, y);
            return lit == null || litOwner[at] < 0 || IsLit(owner[at]) ? c : Vector3.Lerp(c, Shade(litOwner, litDepth, x, y), Through);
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

    /// <summary>Which parts are on a deck, in the order that <see cref="Sort"/> takes. The roofs of the deck below aren't. Decorations always count.</summary>
    bool[] StandingOn(float floor)
    {
        if (tops.Length == 0)
        {
            tops = new float[parts + 1];
            Array.Fill(tops, float.MinValue);
            foreach (var model in models)
                foreach (var points in new[] { model.Shape.Solid, model.Shape.Glass })
                    foreach (var p in points) tops[model.Part + 1] = Math.Max(tops[model.Part + 1], Placed(model.Item, p).Z);
            tops[0] = float.PositiveInfinity;
        }
        return [.. tops.Select(z => z - floor >= Standing)];
    }

    /// <summary>Sorts the triangles that can have a pixel in each band of rows, in their order: a list for each of 64 parts of them and
    /// each band. In a picture of a whole ship most triangles lie between the pixels, and they are left out here.</summary>
    /// <param name="only">whether the decorations' triangles count, and then the same for each part; null for all</param>
    /// <param name="start">the first triangle to sort</param>
    /// <param name="count">how many to sort from there on</param>
    /// <param name="flatten">gives a point's pixel x, pixel y and depth</param>
    void Sort(int w, int bands, bool[]? only, int start, int count, Func<Vector3, Vector3> flatten)
    {
        if (sorted.Length == 0) sorted = [.. Enumerable.Range(0, 64).Select(_ => Enumerable.Range(0, bands).Select(_ => new List<Flat>()).ToArray())];
        var bandOf = new int[w];
        for (int band = 0; band < bands; band++) Array.Fill(bandOf, band, w * band / bands, w * (band + 1) / bands - w * band / bands);
        Parallel.For(0, sorted.Length, part =>
        {
            var mine = sorted[part];
            foreach (var list in mine) list.Clear();
            foreach (var (model, from, to) in Between(start + Share(part, count), start + Share(part + 1, count)))
            {
                if (only != null && !only[model.Part + 1]) continue;
                for (int i = from; i < to; i++)
                {
                    var (a, b, c) = model.Corners(i);
                    Vector3 A = flatten(a), B = flatten(b), C = flatten(c);
                    int y0 = Math.Max(0, First(A.Y, B.Y, C.Y)), y1 = Math.Min(w - 1, Last(A.Y, B.Y, C.Y));
                    if (y1 < y0 || Math.Min(w - 1, Last(A.X, B.X, C.X)) < Math.Max(0, First(A.X, B.X, C.X))) continue;
                    for (int band = bandOf[y0]; band <= bandOf[y1]; band++) mine[band].Add(new(A, B, C, i, model.Part < 0));
                }
            }
        });
    }

    /// <summary>The first and the last row or column whose middle a triangle can cover.</summary>
    static int First(float a, float b, float c) => (int)Math.Ceiling(Math.Min(a, Math.Min(b, c)) - 0.5f);
    static int Last(float a, float b, float c) => (int)Math.Floor(Math.Max(a, Math.Max(b, c)) - 0.5f);

    /// <summary>Finds the nearest triangle of each pixel in some rows. Nearer than <paramref name="nearest"/> (for a decoration
    /// <paramref name="nearestLoose"/>) or past <paramref name="farthest"/> is cut away.</summary>
    void Fill(int w, int[] owner, float[] depth, IEnumerable<List<Flat>> triangles, int top, int bottom, float nearest, float nearestLoose, float farthest)
    {
        foreach (var some in triangles)
        foreach (var (A, B, C, i, loose) in some)
        {
            int y0 = Math.Max(top, First(A.Y, B.Y, C.Y)), y1 = Math.Min(bottom, Last(A.Y, B.Y, C.Y));
            int x0 = Math.Max(0, First(A.X, B.X, C.X)), x1 = Math.Min(w - 1, Last(A.X, B.X, C.X));
            float byc = B.Y - C.Y, cxb = C.X - B.X, cya = C.Y - A.Y, axc = A.X - C.X;
            float area = byc * axc + cxb * (A.Y - C.Y);
            if (!(Math.Abs(area) > 1e-9f)) continue;
            float cut = loose ? nearestLoose : nearest;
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
