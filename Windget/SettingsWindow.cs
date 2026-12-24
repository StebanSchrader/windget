using Windget.Widgets;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Windget;

/// <summary>Réglages d'un widget, d'après les champs déclarés dans son manifeste.</summary>
public sealed class SettingsWindow : PanelWindow
{
    public SettingsWindow(string name, IConfigurable widget, Action<Dictionary<string, string>> save)
        : base($"Réglages de {name}", 400, 132 + 72 * widget.Fields.Count(f => f.Choices == null))
    {
        var boxes = widget.Fields.Where(f => f.Choices == null).ToDictionary(f => f.Key, f => new TextBox { Header = f.Label, PlaceholderText = f.Placeholder ?? "", Text = widget.Settings.GetValueOrDefault(f.Key, "") });
        void Save()
        {
            var values = new Dictionary<string, string>(widget.Settings); // Garde les choix faits au clic droit.
            foreach (var (key, box) in boxes) values[key] = box.Text.Trim();
            save(values);
            Dismiss();
        }

        var list = new StackPanel { Spacing = 14 };
        list.Children.Add(new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.SemiBold });
        foreach (var box in boxes.Values)
        {
            box.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) Save(); };
            list.Children.Add(box);
        }
        var ok = new Button { Content = "Enregistrer", HorizontalAlignment = HorizontalAlignment.Right, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
        ok.Click += (_, _) => Save();
        list.Children.Add(ok);
        Root.Children.Add(list);
        Root.Loaded += (_, _) => boxes.Values.FirstOrDefault()?.Focus(FocusState.Programmatic);
    }
}
