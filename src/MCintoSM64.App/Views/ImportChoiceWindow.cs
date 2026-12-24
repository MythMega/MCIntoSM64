using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MCintoSM64.App.Services;

namespace MCintoSM64.App.Views;

/// <summary>
/// Asked when a structure is imported while a section is already loaded:
/// replace the current section, add a section to the current level, create a
/// new parent level, or cancel the import.
/// </summary>
public sealed class ImportChoiceWindow : Window
{
    private ImportChoiceWindow(string levelName)
    {
        Title = "Importer une structure";
        Icon = AppIcon.Load();
        Width = 520;
        Height = 330;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#15181E"));

        var replace = new Button
        {
            Content = "Importer à la place de la section actuelle",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var newArea = new Button
        {
            Content = $"Importer en tant que nouvelle section du niveau {levelName}",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var newZone = new Button
        {
            Content = "Importer en tant que section parente d'un nouveau niveau",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var cancel = new Button
        {
            Content = "Abandonner l'import",
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        replace.Click += (_, _) => Close(ImportChoice.ReplaceArea);
        newArea.Click += (_, _) => Close(ImportChoice.NewArea);
        newZone.Click += (_, _) => Close(ImportChoice.NewZone);
        cancel.Click += (_, _) => Close(ImportChoice.Cancel);

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                new TextBlock
                {
                    Text = $"Le niveau « {levelName} » contient déjà une structure chargée. Que faire de l'import ?",
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brushes.Gainsboro,
                },
                replace,
                newArea,
                newZone,
                cancel,
            },
        };
    }

    public static Task<ImportChoice> AskAsync(Window owner, string levelName) =>
        new ImportChoiceWindow(levelName).ShowDialog<ImportChoice>(owner);
}
