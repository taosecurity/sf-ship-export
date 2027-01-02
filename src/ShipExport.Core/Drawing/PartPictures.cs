using ShipExport.Core.Build;

namespace ShipExport.Core.Drawing;

/// <summary>Draws a ship with one kind of part highlighted. It keeps the ship's models, so that the next part is drawn sooner.</summary>
public sealed class PartPictures
{
    public const string HowItLooks = "The part is orange, and darker where something hides it.";

    readonly ShipModel model;
    readonly string name;
    PartPictures(ShipModel model, string name) => (this.model, this.name) = (model, name);

    /// <summary>Reads the ship's models. After that the game isn't needed.</summary>
    public static PartPictures Of(ShipDesign ship, Game game, CancellationToken cancel = default) =>
        new(ShipModel.Of(Builder.Scene(ship, game, inside: false), game.Models, plan: false, cancel), ship.Name);

    /// <summary>The seven views, each with the part's numbers below it. Not for two threads at once.</summary>
    /// <param name="progress">each view as soon as it is drawn</param>
    public PictureSet Draw(PartKind part, int size = ShipPictures.DefaultSize, IProgress<NamedPicture>? progress = null, CancellationToken cancel = default)
    {
        double scale = model.ScaleFor(size);
        string measured = ShipPictures.Measured(model);
        var none = new StatBlock([], [], [], []);
        var pictures = new List<NamedPicture>();
        // the tilted view first: it is the one that shows at once
        foreach (var view in ShipView.All.OrderByDescending(v => v.Name == "tilted"))
        {
            cancel.ThrowIfCancellationRequested();
            var drawn = PicturePage.Crop(model, view, model.Draw(view, scale, size, lit: part.Indexes), scale);
            pictures.Add(ShipPictures.OnBoth(view.Name, paper => PicturePage.Single(drawn, view, name, measured, none, scale, size, paper, part)));
            progress?.Report(pictures[^1]);
        }
        return new(pictures, measured, [model.Shows(part.Indexes) ? HowItLooks : "This part has no shape of its own, so nothing is highlighted.", .. ShipPictures.Notes(model)]);
    }
}
