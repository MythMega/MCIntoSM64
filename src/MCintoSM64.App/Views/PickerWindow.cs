using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace MCintoSM64.App.Views;

/// <summary>
/// Searchable list with a confirm button: the shared shell of the object
/// palette and the block picker. The caller supplies the rows, how to match
/// them and the string a choice returns.
/// </summary>
public sealed class PickerWindow<T> : Window
{
    private readonly List<T> _all;
    private readonly List<T> _shown = new();
    private readonly Func<T, string> _searchText;
    private readonly Func<T, string> _value;
    private readonly ListBox _list = new();
    private readonly TextBox _search = new();

    private PickerWindow(
        string title,
        IEnumerable<T> items,
        Func<T, string> searchText,
        Func<T, string> value,
        FuncDataTemplate<T> template,
        string okText,
        double width,
        double height)
    {
        _all = items.ToList();
        _searchText = searchText;
        _value = value;

        Title = title;
        Icon = AppIcon.Load();
        Width = width;
        Height = height;
        MinWidth = 300;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#15181E"));

        _search.Watermark = "rechercher…";
        _search.Margin = new Thickness(10, 10, 10, 6);
        _search.TextChanged += (_, _) => Refill();

        _list.ItemTemplate = template;
        _list.Margin = new Thickness(10, 0, 10, 6);
        _list.DoubleTapped += (_, _) => Choose();
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Choose();
                e.Handled = true;
            }
        };

        var ok = new Button { Content = okText, HorizontalAlignment = HorizontalAlignment.Left };
        var cancel = new Button { Content = "Annuler", HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) => Choose();
        cancel.Click += (_, _) => Close(null);

        var buttons = new Grid
        {
            Margin = new Thickness(10, 0, 10, 10),
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        };
        Grid.SetColumn(ok, 0);
        Grid.SetColumn(cancel, 1);
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var root = new DockPanel();
        DockPanel.SetDock(_search, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(_search);
        root.Children.Add(buttons);
        root.Children.Add(_list);
        Content = root;

        Refill();
        Opened += (_, _) => _search.Focus();
    }

    private void Refill()
    {
        string needle = (_search.Text ?? string.Empty).Trim();
        _shown.Clear();
        foreach (T item in _all)
        {
            if (needle.Length == 0
                || _searchText(item).Contains(needle, StringComparison.OrdinalIgnoreCase))
            {
                _shown.Add(item);
            }
        }

        _list.ItemsSource = _shown.ToList();
        _list.SelectedIndex = _shown.Count > 0 ? 0 : -1;
    }

    private void Choose()
    {
        if (_list.SelectedIndex >= 0 && _list.SelectedIndex < _shown.Count)
        {
            Close(_value(_shown[_list.SelectedIndex]));
        }
    }

    /// <summary>Returns the value of the chosen row, or null when the user cancels.</summary>
    public static Task<string?> PickAsync(
        Window owner,
        string title,
        IEnumerable<T> items,
        Func<T, string> searchText,
        Func<T, string> value,
        FuncDataTemplate<T> template,
        string okText,
        double width = 380,
        double height = 480) =>
        new PickerWindow<T>(title, items, searchText, value, template, okText, width, height)
            .ShowDialog<string?>(owner);
}
