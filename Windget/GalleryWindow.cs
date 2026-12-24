using Windget.Kit;
using Windget.Widgets;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using XamlGrid = Microsoft.UI.Xaml.Controls.Grid;

namespace Windget;

/// <summary>Galerie : chercher un widget, l'ajouter d'un clic ou le glisser jusqu'à sa place.</summary>
public sealed class GalleryWindow : PanelWindow
{
    const int Columns = 3;
    const double DragDip = 6;

    readonly WidgetManager _manager;
    readonly List<IWidget> _previews = [];
    readonly TextBox _search = new() { PlaceholderText = "Rechercher un widget, une application ou un auteur", FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _allTitle = Heading("Tous les widgets");
    readonly StackPanel _recents = new() { Spacing = 10 };
    readonly XamlGrid _all = Cards();
    readonly TextBlock _empty = new() { Text = "Aucun widget installé ne correspond", Opacity = 0.7, Margin = new Thickness(0, 24, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
    readonly Dictionary<string, UIElement> _cards = [];
    readonly StackPanel _community = new() { Spacing = 10 };
    readonly XamlGrid _shared = Cards();
    readonly TextBlock _state = new() { Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
    List<WidgetInfo> _found = [];
    /// <summary>Widgets de GitHub, null tant qu'ils ne sont pas arrivés.</summary>
    List<CommunityWidget>? _published;
    string _problem = "";
    /// <summary>Résultats demandés à GitHub pour ce texte, en plus des widgets déjà listés.</summary>
    (string Query, List<CommunityWidget> Found) _more = ("", []);
    readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _ask;
    bool _closed, _busy;

    public GalleryWindow(WidgetManager manager) : base("Ajouter un widget", 780, 560)
    {
        _manager = manager;
        // GitHub limite les recherches : on attend que la personne ait fini d'écrire.
        _ask = DispatcherQueue.CreateTimer();
        _ask.Interval = TimeSpan.FromMilliseconds(700);
        _ask.IsRepeating = false;
        _ask.Tick += (_, _) => SearchMore();
        Catalog.Refresh();
        Build();
        Closed += (_, _) => { _closed = true; _ask.Stop(); StopPreviews(); };
        LoadCommunity();
    }

    void StopPreviews()
    {
        foreach (var p in _previews) p.Stop();
        _previews.Clear();
    }

    void Build()
    {
        var create = new Button { Content = "Créer un widget", VerticalAlignment = VerticalAlignment.Center };
        create.Click += (_, _) => { CreatePage.Open(); Dismiss(); };

        var header = new XamlGrid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new());
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.Children.Add(_search);
        XamlGrid.SetColumn(create, 1);
        header.Children.Add(create);

        FillRecents();
        var list = new StackPanel { Spacing = 20, Padding = new Thickness(0, 0, 14, 0) };
        list.Children.Add(_recents);
        var all = new StackPanel { Spacing = 10 };
        all.Children.Add(_allTitle); all.Children.Add(_all); all.Children.Add(_empty);
        list.Children.Add(all);
        _community.Children.Add(Heading("Communauté")); _community.Children.Add(_state); _community.Children.Add(_shared);
        list.Children.Add(_community);
        var scroll = new ScrollViewer { Content = list, Margin = new Thickness(0, 0, -14, 0) };

        var root = Root;
        root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        root.RowDefinitions.Add(new());
        root.Children.Add(header);
        XamlGrid.SetRow(scroll, 1);
        root.Children.Add(scroll);

        _search.TextChanged += (_, _) => { Refresh(); _ask.Stop(); _ask.Start(); };
        _search.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter && _found.Count > 0) _manager.Add(_found[0]); };
        root.Loaded += (_, _) => _search.Focus(FocusState.Programmatic);
        Refresh();
    }

    void FillRecents()
    {
        _recents.Children.Clear();
        var recents = Catalog.Recents();
        if (recents.Count == 0) return;
        var grid = Cards();
        Fill(grid, recents.Select(Card).ToList());
        _recents.Children.Add(Heading("Récents"));
        _recents.Children.Add(grid);
    }

    /// <summary>Après une installation ou une désinstallation : les aperçus sont recréés.</summary>
    void Rebuild()
    {
        StopPreviews();
        _cards.Clear();
        FillRecents();
        Refresh();
    }

    void Refresh()
    {
        var query = _search.Text.Trim();
        _found = Catalog.Search(query);
        _recents.Visibility = query == "" && _recents.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _allTitle.Text = query == "" ? "Tous les widgets" : "Résultats";
        Fill(_all, _found.Select(w => _cards.TryGetValue(w.Id, out var c) ? c : _cards[w.Id] = Card(w)).ToList());
        RefreshCommunity(query);
    }

    void RefreshCommunity(string query)
    {
        var link = Community.FromLink(query);
        var shown = link != null ? [link]
            : (_published ?? []).Where(w => Catalog.Matches(query, $"{w.Name} {w.Repo} {w.Manifest?.App}"))
                .Concat(_more.Query == query ? _more.Found : []).DistinctBy(w => w.Id)
                .Where(w => !Community.Installed(w) || Community.Outdated(w)).ToList();
        _state.Text = shown.Count > 0 ? "" : _problem != "" ? _problem : _published == null ? "Recherche sur GitHub…"
            : query != "" ? "Aucun autre widget de la communauté ne correspond."
            : _published.Count == 0 ? "Aucun widget publié pour l'instant." : "Tu as déjà installé tous les widgets publiés.";
        _state.Visibility = _state.Text == "" ? Visibility.Collapsed : Visibility.Visible;
        _empty.Visibility = _found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Fill(_shared, shown.Select(SharedCard).ToList());
    }

    async void LoadCommunity()
    {
        try { _published = await Community.List(); }
        catch (CommunityException e) { _problem = e.Message; }
        catch (Exception) { _problem = "La réponse de GitHub est illisible."; }
        if (_closed) return;
        RefreshCommunity(_search.Text.Trim());
        SearchMore();
    }

    async void SearchMore()
    {
        var query = _search.Text.Trim();
        if (_published == null || query == "" || query == _more.Query || Community.FromLink(query) != null) return;
        try
        {
            var found = await Community.Search(query);
            if (_closed || query != _search.Text.Trim()) return; // Le texte a changé entre-temps.
            _more = (query, found);
            if (found.Count > 0) RefreshCommunity(query);
        }
        catch (Exception) { } // Les widgets déjà listés restent affichés.
    }

    static TextBlock Heading(string text) => new() { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold };

    static XamlGrid Cards()
    {
        var g = new XamlGrid { ColumnSpacing = 12, RowSpacing = 12 };
        for (var i = 0; i < Columns; i++) g.ColumnDefinitions.Add(new());
        return g;
    }

    static void Fill(XamlGrid grid, List<UIElement> cards)
    {
        grid.Children.Clear(); grid.RowDefinitions.Clear();
        for (var i = 0; i < cards.Count; i++)
        {
            if (i % Columns == 0) grid.RowDefinitions.Add(new() { Height = GridLength.Auto });
            XamlGrid.SetColumn((FrameworkElement)cards[i], i % Columns);
            XamlGrid.SetRow((FrameworkElement)cards[i], i / Columns);
            grid.Children.Add(cards[i]);
        }
    }

    /// <summary>Carte avec un aperçu vivant du widget.</summary>
    UIElement Card(WidgetInfo info)
    {
        var widget = info.Create();
        if (widget is IConfigurable c) c.Preview = true;
        _previews.Add(widget);
        var size = widget.DefaultSize;
        widget.Resize(size);
        var frame = new Border
        {
            Width = size.W * 96 - 10, Height = size.H * 103 - 10, CornerRadius = new CornerRadius(12), Child = widget.View,
            Background = (Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"],
        };
        var content = new StackPanel { Spacing = 2 };
        content.Children.Add(new Viewbox { Child = frame, Height = 112, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 0, 8), IsHitTestVisible = false });
        content.Children.Add(new TextBlock { Text = info.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        content.Children.Add(new TextBlock { Text = info.App, FontSize = 12, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis });
        var card = new Button { Content = content, Padding = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(8) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(card, $"Ajouter {info.Name}");
        card.Click += (_, _) => _manager.Add(info);
        if (info.Repo is { } repo)
        {
            var menu = new MenuFlyout();
            var see = new MenuFlyoutItem { Text = "Voir sur GitHub" };
            see.Click += (_, _) => CreatePage.Browse($"https://github.com/{repo}");
            var remove = new MenuFlyoutItem { Text = "Désinstaller" };
            remove.Click += (_, _) => { StopPreviews(); _manager.Uninstall(info); Rebuild(); };
            menu.Items.Add(see); menu.Items.Add(remove);
            card.ContextFlyout = menu;
        }

        // Glisser la carte sort le widget de la galerie, qui s'efface pour laisser voir le bureau.
        Windows.Foundation.Point? pressed = null;
        card.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) => pressed = e.GetCurrentPoint(card).Properties.IsLeftButtonPressed ? e.GetCurrentPoint(null).Position : null), true);
        card.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => pressed = null), true);
        card.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
        {
            if (pressed is not { } from) return;
            var p = e.GetCurrentPoint(null).Position;
            if (Math.Abs(p.X - from.X) < DragDip && Math.Abs(p.Y - from.Y) < DragDip) return;
            pressed = null;
            card.ReleasePointerCaptures();
            _manager.DragNew(info);
            Dismiss();
        }), true);
        return card;
    }

    /// <summary>Carte d'un widget pas encore installé : une image, car son code n'a pas à tourner avant l'accord.</summary>
    UIElement SharedCard(CommunityWidget w)
    {
        var picture = new Border { Height = 112, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 8), Background = (Brush)Application.Current.Resources["CardBackgroundFillColorSecondaryBrush"] };
        picture.Child = w.Preview != null
            ? new Image { Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage { DecodePixelHeight = 224, UriSource = w.Preview }, Stretch = Stretch.Uniform }
            : new FontIcon { Glyph = "\uE74C", FontSize = 32, Opacity = 0.6 };
        var note = w.Manifest is { } m && Community.TooRecent(m) ? $"Demande Windget {m.Windget} · {w.Owner}" : w.Manifest == null ? $"Installer depuis GitHub · {w.Owner}" : Community.Outdated(w) ? $"Mise à jour disponible · {w.Owner}" : $"par {w.Owner} · ★ {w.Stars}";
        var content = new StackPanel { Spacing = 2 };
        content.Children.Add(picture);
        content.Children.Add(new TextBlock { Text = w.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        content.Children.Add(new TextBlock { Text = note, FontSize = 12, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis });
        var card = new Button { Content = content, Padding = new Thickness(12), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(8) };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(card, $"Installer {w.Name}, par {w.Owner}");
        card.Click += (_, _) => Install(w);
        return card;
    }

    /// <summary>Télécharge, montre ce que le widget demande, et n'installe que si l'utilisateur accepte.</summary>
    async void Install(CommunityWidget w)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var package = await Community.Download(w.Repo);
            if (_closed || !await Accepted(package) || _closed) return;
            StopPreviews();
            var update = Community.Installed(w);
            try { Community.Install(package); }
            finally { Catalog.Refresh(); Rebuild(); }
            if (update) _manager.Reload(w.Id);
            else if (Catalog.Find(w.Id) is { } info) _manager.Add(info);
        }
        catch (CommunityException e)
        {
            if (!_closed) await new ContentDialog { XamlRoot = Root.XamlRoot, Title = "Installation impossible", Content = new TextBlock { Text = e.Message, TextWrapping = TextWrapping.Wrap }, CloseButtonText = "Fermer" }.ShowAsync();
        }
        finally { _busy = false; }
    }

    async Task<bool> Accepted(Package p)
    {
        static TextBlock Line(string text, double opacity = 1) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Opacity = opacity };
        var list = new StackPanel { Spacing = 8 };
        list.Children.Add(Line($"Publié sur GitHub par {p.Repo.Split('/')[0]}. Windget ne l'a pas vérifié.", 0.7));
        if (p.Manifest.Permissions.Length > 0)
        {
            list.Children.Add(new TextBlock { Text = "Il pourra :", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
            foreach (var permission in p.Manifest.Permissions.Distinct()) list.Children.Add(Line("•  " + Community.Describe(permission)));
        }
        else list.Children.Add(Line("Il ne demande aucun accès."));
        list.Children.Add(Line("Il ne peut pas lire tes fichiers.", 0.7));
        var code = new HyperlinkButton { Content = "Voir le code", Padding = new Thickness(0) };
        code.Click += (_, _) => CreatePage.Browse($"https://github.com/{p.Repo}{(p.Commit == "" ? "" : $"/tree/{p.Commit}")}");
        list.Children.Add(code);
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot, Title = p.Manifest.Name, Content = new ScrollViewer { Content = list },
            PrimaryButtonText = Catalog.Find(Community.IdOf(p.Repo)) == null ? "Installer" : "Mettre à jour", CloseButtonText = "Annuler", DefaultButton = ContentDialogButton.Primary,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }
}
