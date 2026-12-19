using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MCintoSM64.Core.Export;
using MCintoSM64.Core.Models;

namespace MCintoSM64.App.Views;

/// <summary>
/// Star settings of one zone: the order in which the star sources fill the six
/// pause-menu slots, and the name shown for each slot.
/// </summary>
public sealed class StarConfigWindow : Window
{
    private readonly List<(string Key, string Kind, int Index)> _sources;
    private readonly ListBox _list = new();
    private readonly TextBox[] _names = new TextBox[LevelObjects.MaxStarSlots];

    private StarConfigWindow(Zone zone)
    {
        _sources = LevelObjects.StarSources(zone);
        string[] existing = Enumerable.Range(0, LevelObjects.MaxStarSlots)
            .Select(i => i < zone.StarNames.Count ? zone.StarNames[i] ?? "" : "")
            .ToArray();

        if (zone.StarOrder.Count > 0)
        {
            var rank = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < zone.StarOrder.Count; i++)
            {
                rank.TryAdd(zone.StarOrder[i], i);
            }

            _sources = _sources
                .OrderBy(source => rank.TryGetValue(source.Key, out int value) ? value : int.MaxValue)
                .ToList();
        }

        Title = $"Étoiles de {zone.Name}";
        Icon = AppIcon.Load();
        Width = 620;
        Height = 520;
        MinWidth = 460;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#15181E"));

        var up = new Button { Content = "Monter" };
        var down = new Button { Content = "Descendre" };
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);

        var orderButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 6, 0, 0),
        };
        orderButtons.Children.Add(up);
        orderButtons.Children.Add(down);

        var hint = new TextBlock
        {
            Text = "L'ordre de la liste donne l'ordre des étoiles du menu pause. "
                   + "Un nom vide garde le nom automatique. Le nom suit son étoile quand on la déplace.",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#9FB4C8")),
            Margin = new Thickness(0, 8, 0, 0),
        };

        var left = new DockPanel { Width = 260 };
        DockPanel.SetDock(hint, Dock.Bottom);
        DockPanel.SetDock(orderButtons, Dock.Bottom);
        left.Children.Add(hint);
        left.Children.Add(orderButtons);
        left.Children.Add(_list);

        var namesPanel = new StackPanel { Spacing = 6, Margin = new Thickness(12, 0, 0, 0) };
        namesPanel.Children.Add(new TextBlock { Text = "Nom de chaque étoile", FontWeight = FontWeight.SemiBold });
        for (int i = 0; i < _names.Length; i++)
        {
            _names[i] = new TextBox { Text = existing[i], Watermark = $"STAR {i + 1}" };
            _names[i].TextChanged += (_, _) => RefreshList();
            namesPanel.Children.Add(new TextBlock { Text = $"Étoile {i + 1}", FontSize = 11 });
            namesPanel.Children.Add(_names[i]);
        }

        var ok = new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Annuler", HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => Close(BuildResult());
        cancel.Click += (_, _) => Close(null);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0),
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var right = new ScrollViewer { Content = namesPanel };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*") };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        body.Children.Add(left);
        body.Children.Add(right);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(body);
        Content = root;

        RefreshList();
    }

    private void RefreshList()
    {
        int selected = Math.Max(0, _list.SelectedIndex);
        _list.ItemsSource = _sources
            .Select((source, index) =>
            {
                string custom = index < _names.Length ? (_names[index].Text ?? "").Trim() : "";
                string label = PaletteWindow.LabelFor(source.Kind);
                return custom.Length > 0
                    ? $"{index + 1}. {custom} ({label})"
                    : $"{index + 1}. {label}";
            })
            .ToList();
        _list.SelectedIndex = Math.Min(selected, _sources.Count - 1);
    }

    private void Move(int delta)
    {
        int index = _list.SelectedIndex;
        int target = index + delta;
        if (index < 0 || target < 0 || target >= _sources.Count)
        {
            return;
        }

        (_sources[index], _sources[target]) = (_sources[target], _sources[index]);
        // a custom name belongs to its star, so it moves with the source
        (_names[index].Text, _names[target].Text) = (_names[target].Text, _names[index].Text);
        RefreshList();
        _list.SelectedIndex = target;
    }

    private (List<string> Order, List<string> Names) BuildResult()
    {
        List<string> order = _sources.Select(source => source.Key).ToList();
        List<string> names = _names.Select(box => (box.Text ?? "").Trim()).ToList();
        while (names.Count > 0 && names[^1].Length == 0)
        {
            names.RemoveAt(names.Count - 1);
        }

        return (order, names);
    }

    /// <summary>Returns the new order and names, or null when the user cancels.</summary>
    public static Task<(List<string> Order, List<string> Names)?> EditAsync(Window owner, Zone zone) =>
        new StarConfigWindow(zone).ShowDialog<(List<string> Order, List<string> Names)?>(owner);
}
