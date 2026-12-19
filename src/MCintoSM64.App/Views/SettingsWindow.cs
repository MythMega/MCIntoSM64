using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MCintoSM64.Core.App;

namespace MCintoSM64.App.Views;

/// <summary>
/// Settings window (Paramètre): a tab control shared by every project.
/// The first tab holds the export coin-grounding switches; each change is
/// written at once to the shared folders.ini.
/// </summary>
public sealed class SettingsWindow : Window
{
    private readonly Folders _folders;

    public SettingsWindow(Folders folders)
    {
        _folders = folders;
        Title = "Paramètres";
        Icon = AppIcon.Load();
        Width = 620;
        Height = 440;
        MinWidth = 440;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#15181E"));

        var blue = new CheckBox { Content = "Pièce bleue", IsChecked = folders.GroundBlueCoins };
        var red = new CheckBox { Content = "Pièce rouge", IsChecked = folders.GroundRedCoins };
        var yellow = new CheckBox { Content = "Pièces", IsChecked = folders.GroundYellowCoins };

        void SaveCoins()
        {
            _folders.SetGroundCoins(
                blue.IsChecked == true,
                red.IsChecked == true,
                yellow.IsChecked == true);
        }

        blue.Click += (_, _) => SaveCoins();
        red.Click += (_, _) => SaveCoins();
        yellow.Click += (_, _) => SaveCoins();

        var coinBox = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#1C2028")),
            BorderBrush = new SolidColorBrush(Color.Parse("#2A3240")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Poser les pièces au sol",
                        FontWeight = FontWeight.SemiBold,
                        FontSize = 14,
                    },
                    new TextBlock
                    {
                        Text = "À l'export, chaque pièce cochée est replacée sur le sol le plus proche en dessous. "
                            + "Une pièce dans l'air au-dessus de l'eau va à la surface de l'eau ; "
                            + "une pièce déjà dans l'eau ne bouge pas. "
                            + "Ce réglage est commun à tous les projets.",
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 11,
                        Foreground = new SolidColorBrush(Color.Parse("#9FB4C8")),
                    },
                    blue,
                    red,
                    yellow,
                },
            },
        };

        var general = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(12),
                Spacing = 10,
                Children = { coinBox },
            },
        };

        var about = new Border
        {
            Margin = new Thickness(12),
            Child = new TextBlock
            {
                Text = "MCintoSM64 — les paramètres sont enregistrés dans le fichier partagé\n"
                    + folders.Path_
                    + "\net s'appliquent à tous les projets.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.Parse("#C8D0DC")),
            },
        };

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Général", Content = general });
        tabs.Items.Add(new TabItem { Header = "À propos", Content = about });

        var close = new Button { Content = "Fermer", HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => Close();

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        root.Children.Add(tabs);
        Content = root;
        Opened += (_, _) => blue.Focus();
    }
}
