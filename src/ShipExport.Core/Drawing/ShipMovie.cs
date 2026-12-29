using System.Numerics;
using ShipExport.Core.Build;

namespace ShipExport.Core.Drawing;

/// <summary>A movie of the turning ship: once around it, then once over it, so that its underside shows too.</summary>
public sealed class ShipMovie
{
    public const int Frames = 20 * MovieFile.Rate, Rate = MovieFile.Rate, High = 1080;

    readonly ShipModel model;
    readonly string name, measured;
    readonly StatBlock stats;
    /// <summary>The largest distance, in meters, that a part of the ship has from its middle in any picture.</summary>
    readonly double reach;

    internal ShipMovie(ShipModel model, string name, StatBlock stats)
    {
        (this.model, this.name, this.stats, measured) = (model, name, stats, ShipPictures.Measured(model));
        for (int i = 0; i < 48; i++)
        {
            var rows = At(i * Frames / 48).Basis();
            var (low, high) = model.Extent(rows);
            float x = Vector3.Dot(model.Middle, rows[0]), y = Vector3.Dot(model.Middle, rows[2]);
            reach = new double[] { reach, high.X - x, x - low.X, high.Z - y, y - low.Z }.Max();
        }
    }

    /// <summary>The models that can't be drawn.</summary>
    public IReadOnlyList<string> Notes => ShipPictures.Notes(model);

    /// <summary>Reads the ship's models. After that the game isn't needed.</summary>
    public static ShipMovie Of(ShipDesign ship, Game game, ShipFacts facts, CancellationToken cancel = default) =>
        new(ShipModel.Of(Builder.Scene(ship, game, inside: false), game.Models, plan: false, cancel), ship.Name, facts.Stats);

    /// <summary>The first picture is the tilted view. The first half goes around the ship, the second half over it, around the
    /// picture's level axis.</summary>
    static ShipView At(int frame)
    {
        const int half = Frames / 2;
        var start = ShipView.Of("tilted");
        var turn = (float)(Math.Tau * Soft((double)(frame % half) / half));
        if (frame < half) return new("movie", Vector3.Transform(start.Forward, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, turn)), Vector3.UnitZ);
        var over = Quaternion.CreateFromAxisAngle(start.Basis()[0], turn);
        return new("movie", Vector3.Transform(start.Forward, over), Vector3.Transform(Vector3.UnitZ, over));
    }

    /// <summary>Each turn starts and stops softly: the speed grows over its first eighth and falls over its last.</summary>
    static double Soft(double t)
    {
        const double r = 0.125, v = 1 / (1 - r);
        return t < r ? v * t * t / (2 * r) : t > 1 - r ? 1 - v * (1 - t) * (1 - t) / (2 * r) : v * (t - r / 2);
    }

    /// <summary>Gives the movie's pictures one after the other, each as soon as it is drawn. The array is used again for the next one.</summary>
    IEnumerable<Picture> Pictures(int high, CancellationToken cancel)
    {
        var page = PicturePage.Movie(name, measured, stats, high);
        int left = 50 * high / 1080;
        for (int frame = 0; frame < Frames; frame++)
        {
            cancel.ThrowIfCancellationRequested();
            var ship = model.Draw(At(frame), 0.95 * high / (2 * reach), high, turning: true);
            for (int y = 0; y < high; y++) Array.Copy(ship.Rgba, 4 * y * high, page.Rgba, 4 * (y * page.Width + left), 4 * high);
            yield return page;
        }
    }

    /// <summary>The pictures for the window, as JPEG files of this height.</summary>
    public IEnumerable<byte[]> Preview(int high, CancellationToken cancel) => Pictures(high, cancel).Select(PicturePage.Jpeg);

    /// <summary>Writes the movie as ship-movie.mp4 into a folder.</summary>
    /// <param name="progress">how many pictures are done</param>
    /// <returns>the file</returns>
    public string Save(string folder, IProgress<int>? progress = null, CancellationToken cancel = default) =>
        OutputFile.WriteNew(folder, ShipPictures.Stem(name) + "-movie.mp4", "movie", path =>
        {
            using var file = MovieFile.Create(path, High * 16 / 9, High);
            int done = 0;
            foreach (var picture in Pictures(High, cancel))
            {
                file.Add(MovieFile.Nv12(picture.Rgba, picture.Width, picture.Height));
                progress?.Report(++done);
            }
            file.Finish();
        });
}
