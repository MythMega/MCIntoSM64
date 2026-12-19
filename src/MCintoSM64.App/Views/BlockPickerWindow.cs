using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MCintoSM64.App.Rendering;
using MCintoSM64.Core.Blocks;
using MCintoSM64.Core.Render;

namespace MCintoSM64.App.Views;

public sealed record BlockChoice(string Target, string Label, Bitmap? Thumb);

/// <summary>
/// Searchable block picker: every mapping target with its 16x16 texture, so a
/// replacement is chosen by sight, not by name only.
/// </summary>
public static class BlockPickerWindow
{
    public static Task<string?> PickAsync(Window owner, string title, Func<string, TextureImage?> thumbnail) =>
        PickerWindow<BlockChoice>.PickAsync(
            owner,
            title,
            Choices(thumbnail),
            choice => choice.Label + " " + choice.Target,
            choice => choice.Target,
            Template(),
            "Utiliser ce bloc",
            width: 520,
            height: 560);

    private static IEnumerable<BlockChoice> Choices(Func<string, TextureImage?> thumbnail)
    {
        foreach (string target in BlockCatalog.Targets)
        {
            if (target == BlockCatalog.NoneTarget)
            {
                yield return new BlockChoice(target, "Aucun rendu (collision seule)", null);
                continue;
            }

            if (target == BlockCatalog.IgnoreTarget)
            {
                yield return new BlockChoice(target, "Ignorer (bloc supprimé)", null);
                continue;
            }

            BlockDef? definition = BlockCatalog.Get(target);
            string label = definition is { LabelFr.Length: > 0 } ? definition.LabelFr : target;
            TextureImage? image = thumbnail(target);
            yield return new BlockChoice(target, label, image is null ? null : TextureBitmap.From(image));
        }
    }

    private static FuncDataTemplate<BlockChoice> Template() =>
        new((item, _) =>
        {
            var box = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(Color.Parse("#0E1116")),
                Child = item.Thumb is null
                    ? null
                    : new Image { Source = item.Thumb, Stretch = Stretch.Fill, Width = 30, Height = 30 },
            };
            var label = new TextBlock
            {
                Text = item.Label,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var row = new DockPanel();
            DockPanel.SetDock(box, Dock.Left);
            row.Children.Add(box);
            row.Children.Add(label);
            return row;
        }, true);
}
