using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using MCintoSM64.App.Rendering;
using MCintoSM64.Core.Icons;
using MCintoSM64.Core.Models;

namespace MCintoSM64.App.Views;

public sealed record PaletteItem(string Kind, string Label, Color Colour, string Letter);

/// <summary>
/// Searchable picker for one object family (mobs, items, decor, goals), like
/// the Python <c>_open_palette</c> popup. The chosen kind arms click-to-place.
/// </summary>
public static class PaletteWindow
{
    private static readonly Dictionary<string, string> French = new(StringComparer.Ordinal)
    {
        ["spawn"] = "Apparition de Mario",
        ["coin"] = "Pièce",
        ["coincircle"] = "Cercle de pièces",
        ["coinline"] = "Ligne de pièces",
        ["redcoin"] = "Pièce rouge",
        ["bluecoin"] = "Pièce bleue (interrupteur)",
        [ProjectNames.BlueCoinTrueKind] = "Pièce bleue (5)",
        ["star"] = "Étoile",
        ["oneup"] = "Vie 1-up",
        ["heart"] = "Cœur",
        ["starbox"] = "Boîte à étoile",
        ["coinbox"] = "Boîte à pièces",
        ["shellbox"] = "Boîte à carapaces",
        ["lifebox"] = "Boîte de vie",
        ["redstar"] = "Étoile rouge",
        [ProjectNames.RedstarSpotKind] = "Emplacement étoile rouge",
        [ProjectNames.SecretKind] = "Secret",
        [ProjectNames.SecretSpotKind] = "Emplacement secret",
        ["secretstar"] = "Étoile des 5 secrets",
        ["shell"] = "Carapace",
        ["blueswitch"] = "Interrupteur bleu",
        [ProjectNames.SignKind] = "Panneau",
        ["teleporter"] = "Téléporteur",
        ["goomba"] = "Goomba",
        ["koopa"] = "Koopa",
        ["bobomb"] = "Bob-omb",
        ["spindrift"] = "Spindrift",
        ["scuttlebug"] = "Scuttlebug",
        ["snufit"] = "Snufit",
        ["thwomp"] = "Thwomp",
        ["heaveho"] = "Heave-Ho",
        ["flyguy"] = "Fly Guy",
        ["piranha"] = "Piranha",
        ["boo"] = "Boo",
        ["amp"] = "Amp",
        ["bulletbill"] = "Boulet de canon",
        ["chuckya"] = "Chuckya",
        ["spiny"] = "Spiny",
        ["montymole"] = "Monty Mole",
        ["flame"] = "Flamme",
        ["blueflame"] = "Flamme bleue",
        ["whomp"] = "Whomp",
        ["giantgoomba"] = "Goomba géant",
        ["snowman"] = "Bonhomme de neige",
        ["blizzard"] = "Mr. Blizzard",
        ["chillbully"] = "Chill Bully",
        ["mri"] = "Mr. I (œil)",
        ["swoop"] = "Swoop",
        ["bully"] = "Bully",
        ["pokey"] = "Pokey",
        ["moneybag"] = "Sac de pièces",
        ["skeeter"] = "Skeeter",
        ["bigbobomb"] = "Big Bob-omb",
        ["whompking"] = "Roi Whomp",
        ["bigboo"] = "Big Boo",
        ["bigmri"] = "Big Mr. I",
        ["bigbully"] = "Big Bully",
        ["eyerok"] = "Eyerok",
        ["bigchillbully"] = "Big Chill Bully",
        ["fireball"] = "Boule de feu",
        ["crate"] = "Caisse",
        ["stake"] = "Pieu",
        ["tree"] = "Arbre",
        ["redblock"] = "Bloc rouge (casquette ailée)",
        ["greenblock"] = "Bloc vert (casquette métal)",
        ["blueblock"] = "Bloc bleu (casquette invisible)",
        [ProjectNames.WarpPipeKind] = "Tuyau de téléportation",
        [ProjectNames.SecretTpKind] = "Téléporteur secret (canal)",
    };

    /// <summary>French name of one kind, or the kind itself when it has none.</summary>
    public static string LabelFor(string kind) =>
        French.TryGetValue(kind, out string? french) ? french : kind;

    public static Task<string?> PickAsync(Window owner, string title, IEnumerable<string> kinds) =>
        PickerWindow<PaletteItem>.PickAsync(
            owner,
            title,
            kinds.Select(ToItem),
            item => item.Label + " " + item.Kind,
            item => item.Kind,
            Template(),
            "Placer ce type");

    private static PaletteItem ToItem(string kind)
    {
        ObjectStyle.Style style = ObjectStyle.For(kind);
        string label = LabelFor(kind);
        (byte R, byte G, byte B) colour = ItemIcons.For(kind)?.Colour ?? style.Colour;
        return new PaletteItem(
            kind,
            label,
            Color.FromRgb(colour.R, colour.G, colour.B),
            style.Label);
    }

    private static FuncDataTemplate<PaletteItem> Template() =>
        new((item, _) =>
        {
            // the same 22 px tile as both views: dark background, crisp 8x8
            // icon, the letter only when the icon file is missing
            var chip = new IconTileControl(item.Kind, item.Letter, item.Colour, badge: false);
            var label = new TextBlock
            {
                Text = item.Label,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            row.Children.Add(chip);
            row.Children.Add(label);
            return row;
        }, true);
}
