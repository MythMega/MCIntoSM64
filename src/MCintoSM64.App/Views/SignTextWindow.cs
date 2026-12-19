using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace MCintoSM64.App.Views;

/// <summary>
/// Sign text editor, like the Python panel: one page per dialog box, long
/// lines are wrapped by the exporter (26 characters, four lines per box).
/// </summary>
public sealed class SignTextWindow : Window
{
    private readonly List<string> _pages;
    private readonly ListBox _list = new();
    private readonly TextBox _text = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
    private int _current;

    private SignTextWindow(List<string> pages)
    {
        _pages = pages.Count > 0 ? pages : new List<string> { "" };
        Title = "Texte du panneau";
        Icon = AppIcon.Load();
        Width = 620;
        Height = 460;
        MinWidth = 420;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#15181E"));

        _list.Width = 140;
        _list.SelectionChanged += (_, _) =>
        {
            if (_list.SelectedIndex >= 0 && _list.SelectedIndex != _current)
            {
                Save();
                _current = _list.SelectedIndex;
                _text.Text = _pages[_current];
            }
        };

        var add = new Button { Content = "+ page" };
        var remove = new Button { Content = "− page" };
        add.Click += (_, _) =>
        {
            Save();
            _pages.Add("");
            Refresh(_pages.Count - 1);
        };
        remove.Click += (_, _) =>
        {
            if (_pages.Count <= 1)
            {
                return;
            }

            _pages.RemoveAt(_current);
            Refresh(Math.Min(_current, _pages.Count - 1));
        };

        var left = new StackPanel { Spacing = 4, Width = 150 };
        left.Children.Add(_list);
        left.Children.Add(add);
        left.Children.Add(remove);

        var hint = new TextBlock
        {
            Text = "Une page par boîte de dialogue. Les lignes longues sont coupées à 26 caractères (4 lignes par boîte).",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#9FB4C8")),
            Margin = new Thickness(0, 6, 0, 0),
        };

        var right = new DockPanel { Margin = new Thickness(10, 0, 0, 0) };
        DockPanel.SetDock(hint, Dock.Bottom);
        right.Children.Add(hint);
        right.Children.Add(_text);

        var ok = new Button { Content = "OK", HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Annuler", HorizontalAlignment = HorizontalAlignment.Right };
        ok.Click += (_, _) =>
        {
            Save();
            Close(_pages.ToList());
        };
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

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(buttons);
        root.Children.Add(left);
        root.Children.Add(right);
        Content = root;

        Refresh(0);
    }

    private void Refresh(int index)
    {
        _current = Math.Clamp(index, 0, _pages.Count - 1);
        _list.ItemsSource = Enumerable.Range(1, _pages.Count).Select(i => $"Page {i}").ToList();
        _list.SelectedIndex = _current;
        _text.Text = _pages[_current];
    }

    private void Save()
    {
        if (_current >= 0 && _current < _pages.Count)
        {
            _pages[_current] = _text.Text ?? string.Empty;
        }
    }

    /// <summary>Returns the new pages, or null when the user cancels.</summary>
    public static Task<List<string>?> EditAsync(Window owner, IEnumerable<string> pages) =>
        new SignTextWindow(pages.ToList()).ShowDialog<List<string>?>(owner);
}
