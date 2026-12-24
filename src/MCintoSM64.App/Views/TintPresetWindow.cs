using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MCintoSM64.Core.Blocks;

namespace MCintoSM64.App.Views;

/// <summary>
/// Preset popup of the Section colours: the built-in presets, the user's
/// saved presets, and the buttons to apply, save or delete one. Applying a
/// preset returns its four colours; the caller changes nothing else.
/// </summary>
public sealed class TintPresetWindow : Window
{
    private static readonly SolidColorBrush PanelBrush = new(Color.Parse("#2A3240"));
    private static readonly SolidColorBrush HintBrush = new(Color.Parse("#9FB4C8"));
    private static readonly SolidColorBrush ErrorBrush = new(Color.Parse("#E5484D"));

    private readonly BlockTints _current;
    private readonly ListBox _list = new();
    private readonly Button _apply = new() { Content = "Appliquer" };
    private readonly Button _delete = new() { Content = "Supprimer" };
    private readonly Button _save = new() { Content = "Sauvegarder le preset actuel…" };
    private readonly TextBlock _status = new()
    {
        TextWrapping = TextWrapping.Wrap,
        FontSize = 11,
        Foreground = HintBrush,
        Margin = new Thickness(0, 0, 0, 4),
    };

    private List<BlockTintPreset> _presets = new();

    private TintPresetWindow(BlockTints current)
    {
        _current = current;
        Title = "Presets de couleurs";
        Icon = AppIcon.Load();
        Width = 640;
        Height = 540;
        MinWidth = 480;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#15181E"));

        _list.ItemTemplate = new FuncDataTemplate<BlockTintPreset>((item, _) => BuildRow(item), true);
        _list.SelectionChanged += (_, _) => UpdateButtons();
        _list.DoubleTapped += (_, _) => Apply();

        _apply.Click += (_, _) => Apply();
        _delete.Click += (_, _) => DeleteSelected();
        _save.Click += async (_, _) => await SaveCurrentAsync();

        var hint = new TextBlock
        {
            Text = "Appliquer un preset change seulement les quatre couleurs de la section "
                + "(feuilles, herbe, bloc d'herbe, eau). Les presets internes ne peuvent pas être supprimés. "
                + "Les presets sauvegardés sont gardés dans " + BlockTintPresets.PresetsDir(),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = HintBrush,
            Margin = new Thickness(0, 0, 0, 6),
        };

        var buttons = new WrapPanel();
        foreach (Control button in new Control[] { _apply, _save, _delete })
        {
            button.Margin = new Thickness(0, 0, 6, 6);
            buttons.Children.Add(button);
        }

        var close = new Button { Content = "Fermer", HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close(null);
        var bottom = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(close, Dock.Right);
        bottom.Children.Add(close);
        bottom.Children.Add(buttons);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(hint, Dock.Top);
        DockPanel.SetDock(_status, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(hint);
        root.Children.Add(_status);
        root.Children.Add(bottom);
        root.Children.Add(_list);
        Content = root;

        Refresh(null);
        Opened += (_, _) => _list.Focus();
    }

    private static Control BuildRow(BlockTintPreset preset)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("170,Auto,*,Auto"),
            Margin = new Thickness(0, 2),
        };
        var name = new TextBlock
        {
            Text = preset.Name,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontWeight = FontWeight.SemiBold,
        };
        ToolTip.SetTip(name, preset.Name);
        Grid.SetColumn(name, 0);
        grid.Children.Add(name);

        var swatches = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach ((string label, BlockTint tint) in new[]
                 {
                     ("Feuilles", preset.Tints.Leaves),
                     ("Herbe", preset.Tints.Grass),
                     ("Bloc d'herbe", preset.Tints.GrassBlock),
                     ("Eau", preset.Tints.Water),
                 })
        {
            var swatch = new Border
            {
                Width = 24,
                Height = 16,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(Color.FromRgb(tint.R, tint.G, tint.B)),
                BorderBrush = PanelBrush,
                BorderThickness = new Thickness(1),
            };
            ToolTip.SetTip(swatch, $"{label} {tint.Hex}");
            swatches.Children.Add(swatch);
        }

        Grid.SetColumn(swatches, 1);
        grid.Children.Add(swatches);

        var kind = new TextBlock
        {
            Text = preset.BuiltIn ? "interne" : "perso",
            FontSize = 10,
            Foreground = HintBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };
        Grid.SetColumn(kind, 3);
        grid.Children.Add(kind);
        return grid;
    }

    private BlockTintPreset? Selected =>
        _list.SelectedIndex >= 0 && _list.SelectedIndex < _presets.Count
            ? _presets[_list.SelectedIndex]
            : null;

    private void Refresh(string? selectName)
    {
        BlockTintPreset? previous = Selected;
        string? wanted = selectName ?? previous?.Name;
        _presets = BlockTintPresets.List();
        _list.ItemsSource = _presets;
        int index = wanted is null
            ? -1
            : _presets.FindIndex(preset => preset.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase));
        if (index < 0 && selectName is null)
        {
            // no name asked: start on the preset that matches the section colours
            index = _presets.FindIndex(preset => preset.Tints == _current);
        }

        _list.SelectedIndex = index >= 0 ? index : (_presets.Count > 0 ? 0 : -1);
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        BlockTintPreset? selected = Selected;
        _apply.IsEnabled = selected is not null;
        bool custom = selected is { BuiltIn: false };
        _delete.IsEnabled = custom;
        ToolTip.SetTip(_delete, selected is null
            ? "Sélectionnez un preset"
            : selected.BuiltIn
                ? "Un preset interne ne peut pas être supprimé"
                : $"Supprimer le preset « {selected.Name} »");
    }

    private void Apply()
    {
        if (Selected is { } preset)
        {
            Close(preset);
        }
    }

    private async Task SaveCurrentAsync()
    {
        string? name = await SaveTintPresetWindow.AskAsync(this, _current);
        if (name is null)
        {
            return;
        }

        if (!BlockTintPresets.SaveCustom(name, _current, out string? error))
        {
            _status.Foreground = ErrorBrush;
            _status.Text = error ?? "sauvegarde impossible.";
            return;
        }

        _status.Foreground = HintBrush;
        _status.Text = $"Preset « {name.Trim()} » sauvegardé.";
        Refresh(name.Trim());
    }

    private async void DeleteSelected()
    {
        BlockTintPreset? selected = Selected;
        if (selected is null || selected.BuiltIn)
        {
            _status.Foreground = ErrorBrush;
            _status.Text = "Un preset interne ne peut pas être supprimé.";
            return;
        }

        if (!await ConfirmAsync(this, "Supprimer le preset", $"Supprimer le preset « {selected.Name} » ?"))
        {
            return;
        }

        if (!BlockTintPresets.DeleteCustom(selected.Name))
        {
            _status.Foreground = ErrorBrush;
            _status.Text = $"Suppression de « {selected.Name} » impossible.";
            return;
        }

        _status.Foreground = HintBrush;
        _status.Text = $"Preset « {selected.Name} » supprimé.";
        Refresh(null);
    }

    private static async Task<bool> ConfirmAsync(Window owner, string title, string text)
    {
        bool result = false;
        var window = new Window
        {
            Title = title,
            Icon = AppIcon.Load(),
            Width = 420,
            Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.Parse("#15181E")),
        };
        var yes = new Button { Content = "Supprimer" };
        var no = new Button { Content = "Annuler" };
        yes.Click += (_, _) => { result = true; window.Close(); };
        no.Click += (_, _) => window.Close();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
        };
        buttons.Children.Add(no);
        buttons.Children.Add(yes);
        window.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                buttons,
            },
        };
        await window.ShowDialog(owner);
        return result;
    }

    /// <summary>Returns the chosen preset, or null when the user closes the popup.</summary>
    public static Task<BlockTintPreset?> PickAsync(Window owner, BlockTints current) =>
        new TintPresetWindow(current).ShowDialog<BlockTintPreset?>(owner);
}

/// <summary>
/// Save popup of a preset: shows the four current colours and asks for a
/// name. Returns the trimmed name, or null when the user cancels.
/// </summary>
public sealed class SaveTintPresetWindow : Window
{
    private static readonly SolidColorBrush HintBrush = new(Color.Parse("#9FB4C8"));
    private static readonly SolidColorBrush LineBrush = new(Color.Parse("#3D4A5E"));

    private readonly TextBox _name = new()
    {
        Watermark = "nom du preset",
        MaxLength = BlockTintPresets.MaxNameLength,
    };

    private readonly TextBlock _error = new()
    {
        FontSize = 11,
        Foreground = new SolidColorBrush(Color.Parse("#E5484D")),
        TextWrapping = TextWrapping.Wrap,
        IsVisible = false,
    };

    private readonly TextBlock _note = new()
    {
        Text = "Un preset porte déjà ce nom : il sera remplacé.",
        FontSize = 11,
        Foreground = HintBrush,
        TextWrapping = TextWrapping.Wrap,
        IsVisible = false,
    };

    private readonly HashSet<string> _customNames = new(
        BlockTintPresets.LoadCustom().Select(preset => preset.Name), StringComparer.OrdinalIgnoreCase);

    private SaveTintPresetWindow(BlockTints tints)
    {
        Title = "Sauvegarder le preset";
        Icon = AppIcon.Load();
        Width = 480;
        Height = 420;
        MinWidth = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#15181E"));

        var colours = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"),
            RowSpacing = 6,
            ColumnSpacing = 10,
        };
        (string Label, BlockTint Tint)[] rows =
        {
            ("Feuilles (leaves)", tints.Leaves),
            ("Herbe (grass)", tints.Grass),
            ("Bloc d'herbe (grass_block)", tints.GrassBlock),
            ("Eau (water)", tints.Water),
        };
        for (int i = 0; i < rows.Length; i++)
        {
            var label = new TextBlock { Text = rows[i].Label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, i);
            Grid.SetColumn(label, 0);
            var swatch = new Border
            {
                Width = 44,
                Height = 20,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(Color.FromRgb(rows[i].Tint.R, rows[i].Tint.G, rows[i].Tint.B)),
                BorderBrush = LineBrush,
                BorderThickness = new Thickness(1),
            };
            Grid.SetRow(swatch, i);
            Grid.SetColumn(swatch, 1);
            var hex = new TextBlock
            {
                Text = rows[i].Tint.Hex,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = HintBrush,
                FontFamily = new FontFamily("Consolas"),
            };
            Grid.SetRow(hex, i);
            Grid.SetColumn(hex, 2);
            colours.Children.Add(label);
            colours.Children.Add(swatch);
            colours.Children.Add(hex);
        }

        _name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Accept();
                e.Handled = true;
            }
        };
        _name.TextChanged += (_, _) =>
        {
            _error.IsVisible = false;
            _note.IsVisible = _customNames.Contains((_name.Text ?? string.Empty).Trim());
        };

        var save = new Button { Content = "Sauvegarder" };
        var cancel = new Button { Content = "Annuler" };
        save.Click += (_, _) => Accept();
        cancel.Click += (_, _) => Close(null);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0),
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);

        var body = new StackPanel { Spacing = 6, Margin = new Thickness(12) };
        body.Children.Add(new TextBlock { Text = "Couleurs du preset", FontWeight = FontWeight.SemiBold });
        body.Children.Add(colours);
        body.Children.Add(new TextBlock { Text = "Nom du preset", Margin = new Thickness(0, 10, 0, 0) });
        body.Children.Add(_name);
        body.Children.Add(_note);
        body.Children.Add(_error);
        body.Children.Add(new TextBlock
        {
            Text = "Le preset est enregistré dans " + BlockTintPresets.PresetsDir(),
            FontSize = 11,
            Foreground = HintBrush,
            TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(buttons);
        Content = new ScrollViewer { Content = body };
        Opened += (_, _) => _name.Focus();
    }

    private void Accept()
    {
        string name = (_name.Text ?? string.Empty).Trim();
        string? error = BlockTintPresets.ValidateName(name);
        if (error is not null)
        {
            ShowError(error);
            return;
        }

        Close(name);
    }

    private void ShowError(string message)
    {
        _error.Text = message;
        _error.IsVisible = true;
    }

    public static Task<string?> AskAsync(Window owner, BlockTints tints) =>
        new SaveTintPresetWindow(tints).ShowDialog<string?>(owner);
}
