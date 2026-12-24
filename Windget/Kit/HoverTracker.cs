using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;

namespace Windget.Kit;

/// <summary>Suit la souris au-dessus des éléments. Tant qu'une barre est tenue, en sortir ne compte pas : elle disparaîtrait sous la main.</summary>
sealed class HoverTracker
{
    readonly List<(FrameworkElement Element, Action<bool> Changed)> _left = [];

    /// <summary>Une barre est tenue par la souris.</summary>
    public bool Held { get; private set; }

    public void Track(FrameworkElement e, Action<bool> changed)
    {
        e.PointerEntered += (_, _) => { _left.RemoveAll(x => x.Element == e); changed(true); };
        e.PointerExited += (_, _) => { if (Held) _left.Add((e, changed)); else changed(false); };
    }

    public void Hold(FrameworkElement bar)
    {
        // La barre garde ces événements pour elle : il faut demander à les voir quand même.
        bar.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, a) => Held = a.GetCurrentPoint(bar).Properties.IsLeftButtonPressed), true);
        bar.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, a) => Release(a)), true);
        bar.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, a) => Release(a)), true);
        bar.Unloaded += (_, _) => Release(null);
    }

    void Release(PointerRoutedEventArgs? a)
    {
        if (!Held) return;
        Held = false;
        var left = _left.ToList();
        _left.Clear();
        foreach (var (e, changed) in left)
        {
            if (a?.GetCurrentPoint(e).Position is { } p && p.X >= 0 && p.Y >= 0 && p.X < e.ActualWidth && p.Y < e.ActualHeight) continue;
            changed(false);
        }
    }
}
