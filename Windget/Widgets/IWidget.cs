using Microsoft.UI.Xaml;

namespace Windget.Widgets;

public readonly record struct Size(int W, int H);

/// <summary>Réglage d'un widget : un texte à saisir ou, avec des choix, un sous-menu du clic droit.</summary>
public sealed record SettingField(string Key, string Label, string? Placeholder = null, SettingChoice[]? Choices = null);

/// <param name="Value">Vide pour le choix par défaut.</param>
public sealed record SettingChoice(string Value, string Label);

/// <summary>Widget qui a des réglages, conservés par l'app pour chaque exemplaire.</summary>
public interface IConfigurable
{
    IReadOnlyList<SettingField> Fields { get; }
    Dictionary<string, string> Settings { get; set; }
    /// <summary>Aperçu dans la galerie : le widget montre un exemple au lieu de vraies données.</summary>
    bool Preview { get; set; }
    /// <summary>Le widget demande l'ouverture de ses réglages.</summary>
    event Action? SettingsRequested;
}

/// <summary>Widget qui cesse tout travail tant que personne ne peut le voir, et se remet à jour dès son retour.</summary>
public interface IPausable { bool Paused { get; set; } }

/// <summary>Contenu d'un widget. Le cadre, la grille et l'ancrage sont gérés par l'app.</summary>
public interface IWidget
{
    string Name { get; }
    Size DefaultSize { get; }
    Size MinSize { get; }
    Size MaxSize { get; }
    FrameworkElement View { get; }
    /// <summary>Appelé quand le widget change de taille, en cases de la grille.</summary>
    void Resize(Size size);
    void Stop();
}
