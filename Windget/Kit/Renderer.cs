using System.Globalization;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using XamlGrid = Microsoft.UI.Xaml.Controls.Grid;

namespace Windget.Kit;

/// <summary>
/// Transforme la description renvoyée par un widget en contrôles Windows. Les contrôles déjà affichés
/// sont réutilisés quand leur type n'a pas changé : pas de clignotement, et un bouton survolé le reste.
/// </summary>
sealed class Renderer(string folder, HoverTracker hover, Action<JsValue, JsValue[]> call)
{
    public const string CoverSource = "windget:cover#";

    sealed class Info { public string Type = ""; public string? Source, Color; public JsValue? OnClick, OnHover, OnChange; public bool Tracked, Drawing; }

    static readonly Dictionary<string, string> Icons = new()
    {
        ["play"] = "\uF5B0", ["pause"] = "\uF8AE", ["next"] = "\uF8AD", ["previous"] = "\uF8AC", ["music"] = "\uE8D6",
        ["add"] = "\uE710", ["remove"] = "\uE738", ["close"] = "\uE711", ["check"] = "\uE73E", ["refresh"] = "\uE72C",
        ["heart"] = "\uEB51", ["star"] = "\uE734", ["search"] = "\uE721", ["settings"] = "\uE713", ["volume"] = "\uE995", ["volumeLow"] = "\uE993", ["mute"] = "\uE74F", ["calendar"] = "\uE787", ["clock"] = "\uE823",
    };

    public UIElement Build(UIElement? old, JsValue value)
    {
        if (value is not ObjectInstance n) return Build(old, value.IsNull() || value.IsUndefined() || value.IsBoolean() ? "" : value.ToString());
        var type = Text(n, "type");
        var e = old is FrameworkElement { Tag: Info i } f && i.Type == type ? f : Create(type);
        var info = (Info)e.Tag;

        e.Opacity = Number(n, "opacity") ?? 1;
        e.Width = Number(n, "width") ?? double.NaN;
        e.Height = Number(n, "height") ?? double.NaN;
        e.Margin = Space(n.Get("margin"));
        e.HorizontalAlignment = HorizontalAlignment.Stretch;
        e.VerticalAlignment = VerticalAlignment.Stretch;
        info.OnHover = n.Get("onHover");
        if (!info.Tracked && info.OnHover is Jint.Native.Function.Function)
        {
            info.Tracked = true;
            hover.Track(e, inside => { if (info.OnHover is Jint.Native.Function.Function h) call(h, [inside ? JsBoolean.True : JsBoolean.False]); });
        }

        switch (e)
        {
            case Canvas c: Draw(c, n.Get("shapes")); break;
            case XamlGrid g: Layout(g, n, type, info); break;
            case TextBlock t: Write(t, n); break;
            case FontIcon icon:
                icon.Glyph = Icons.GetValueOrDefault(Text(n, "name"), "\uE9CE");
                icon.FontSize = Number(n, "size") ?? 16;
                Paint(n, "color", b => icon.Foreground = b, () => icon.ClearValue(IconElement.ForegroundProperty));
                break;
            case Border b: Picture(b, n, info); break;
            case ProgressBar p:
                p.Maximum = Math.Max(0.001, Number(n, "max") ?? 1);
                p.Value = Math.Clamp(Number(n, "value") ?? 0, 0, p.Maximum);
                p.VerticalAlignment = VerticalAlignment.Center;
                Paint(n, "color", b => p.Foreground = b, () => p.ClearValue(Control.ForegroundProperty));
                break;
            case Slider s: Slide(s, n, info); break;
            case Button b:
                info.OnClick = n.Get("onClick");
                b.IsEnabled = !(n.Get("disabled") is var d && d.IsBoolean() && d.AsBoolean());
                b.Padding = n.Get("padding").IsUndefined() ? new Thickness(8) : Space(n.Get("padding"));
                b.CornerRadius = new CornerRadius(Number(n, "radius") ?? 6);
                Paint(n, "background", x => b.Background = x, () => b.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent));
                Paint(n, "color", x => b.Foreground = x, () => b.ClearValue(Control.ForegroundProperty));
                var content = Build(b.Content as UIElement, Children(n).FirstOrDefault() ?? JsValue.Undefined);
                if (!ReferenceEquals(content, b.Content)) b.Content = content;
                if (Text(n, "label") is { Length: > 0 } label) { Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b, label); ToolTipService.SetToolTip(b, label); }
                break;
        }
        return e;
    }

    FrameworkElement Create(string type)
    {
        var info = new Info { Type = type };
        FrameworkElement e = type switch
        {
            "row" or "column" or "stack" or "spacer" => new XamlGrid(),
            "text" => new TextBlock { FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI") },
            "icon" => new FontIcon(),
            "image" => new Border(),
            "progress" => new ProgressBar(),
            "canvas" => new Canvas(),
            "slider" => new Slider { IsThumbToolTipEnabled = false },
            "button" => new Button { BorderThickness = new Thickness(0) },
            _ => throw new InvalidOperationException($"Élément inconnu : « {type} »"),
        };
        e.Tag = info;
        if (e is Button b) b.Click += (_, _) => { if (info.OnClick is Jint.Native.Function.Function f) call(f, []); };
        if (e is Slider s)
        {
            hover.Hold(s);
            s.ValueChanged += (_, a) => { if (!info.Drawing && info.OnChange is Jint.Native.Function.Function f) call(f, [new JsNumber(a.NewValue)]); };
        }
        return e;
    }

    void Slide(Slider s, ObjectInstance n, Info info)
    {
        info.OnChange = n.Get("onChange");
        info.Drawing = true; // Afficher une valeur n'est pas la choisir.
        s.Maximum = Math.Max(0.001, Number(n, "max") ?? 1);
        s.StepFrequency = Number(n, "step") ?? s.Maximum / 100;
        if (!hover.Held) s.Value = Math.Clamp(Number(n, "value") ?? 0, 0, s.Maximum);
        info.Drawing = false;
        s.VerticalAlignment = VerticalAlignment.Center;
        if (Text(n, "label") is { Length: > 0 } label) Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(s, label);
        if (Text(n, "color") is not { Length: > 0 } color || color == info.Color) return;
        // Le modèle de Windows prend ses couleurs dans ces ressources, y compris au survol.
        info.Color = color;
        Paint(n, "color", b =>
        {
            foreach (var state in new[] { "", "PointerOver", "Pressed" })
            {
                s.Resources["SliderTrackValueFill" + state] = s.Resources["SliderThumbBackground" + state] = b;
                s.Resources["SliderTrackFill" + state] = b is SolidColorBrush { Color: var x } ? new SolidColorBrush(Windows.UI.Color.FromArgb(0x59, x.R, x.G, x.B)) : b;
            }
        }, () => { });
    }

    void Layout(XamlGrid g, ObjectInstance n, string type, Info info)
    {
        g.Padding = Space(n.Get("padding"));
        g.CornerRadius = new CornerRadius(Number(n, "radius") ?? 0);
        Paint(n, "background", b => g.Background = b, () => g.Background = info.Tracked ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : null); // Sans fond, pas de survol.

        var children = Children(n);
        for (var i = 0; i < children.Count; i++)
        {
            var old = i < g.Children.Count ? g.Children[i] : null;
            var e = (FrameworkElement)Build(old, children[i]);
            if (old == null) g.Children.Add(e); else if (!ReferenceEquals(old, e)) g.Children[i] = e;
        }
        while (g.Children.Count > children.Count) g.Children.RemoveAt(g.Children.Count - 1);
        if (type is "stack" or "spacer") return;

        var row = type == "row";
        g.ColumnSpacing = row ? Number(n, "gap") ?? 0 : 0;
        g.RowSpacing = row ? 0 : Number(n, "gap") ?? 0;
        g.ColumnDefinitions.Clear(); g.RowDefinitions.Clear();
        var align = Text(n, "align");
        for (var i = 0; i < children.Count; i++)
        {
            var grow = children[i] is ObjectInstance c ? Number(c, "grow") ?? 0 : 0;
            var length = grow > 0 ? new GridLength(grow, GridUnitType.Star) : GridLength.Auto;
            var e = (FrameworkElement)g.Children[i];
            XamlGrid.SetColumn(e, row ? i : 0); XamlGrid.SetRow(e, row ? 0 : i);
            if (row)
            {
                g.ColumnDefinitions.Add(new() { Width = length });
                e.VerticalAlignment = align switch { "start" => VerticalAlignment.Top, "center" => VerticalAlignment.Center, "end" => VerticalAlignment.Bottom, _ => e.VerticalAlignment };
            }
            else
            {
                g.RowDefinitions.Add(new() { Height = length });
                e.HorizontalAlignment = align switch { "start" => HorizontalAlignment.Left, "center" => HorizontalAlignment.Center, "end" => HorizontalAlignment.Right, _ => e.HorizontalAlignment };
            }
        }
    }

    static void Write(TextBlock t, ObjectInstance n)
    {
        t.Text = Text(n, "value");
        t.FontSize = Number(n, "size") ?? 14;
        t.FontWeight = new Windows.UI.Text.FontWeight(Text(n, "weight") switch { "bold" => 700, "semibold" => 600, "light" => 300, _ => 400 });
        var lines = (int)(Number(n, "lines") ?? 1);
        t.MaxLines = lines;
        t.TextWrapping = lines == 1 ? TextWrapping.NoWrap : TextWrapping.Wrap;
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        t.TextAlignment = Text(n, "align") switch { "center" => TextAlignment.Center, "end" => TextAlignment.Right, _ => TextAlignment.Left };
        Paint(n, "color", b => t.Foreground = b, () => t.ClearValue(TextBlock.ForegroundProperty));
    }

    void Picture(Border b, ObjectInstance n, Info info)
    {
        b.CornerRadius = new CornerRadius(Number(n, "radius") ?? 0);
        var source = Text(n, "src");
        if (source != info.Source)
        {
            info.Source = source;
            b.Background = Load(source) is { } image ? new ImageBrush { ImageSource = image } : null;
        }
        if (b.Background is ImageBrush brush) brush.Stretch = Text(n, "fit") == "contain" ? Stretch.Uniform : Stretch.UniformToFill;
    }

    ImageSource? Load(string source)
    {
        if (source == "") return null;
        if (source.StartsWith(CoverSource, StringComparison.Ordinal)) return MediaService.Shared.Cover;
        // Uniquement une image du dossier du widget : ni adresse Internet, ni remontée avec « .. ».
        var root = System.IO.Path.GetFullPath(folder) + System.IO.Path.DirectorySeparatorChar;
        var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, source));
        return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(path) ? new BitmapImage(new Uri(path)) : null;
    }

    static void Draw(Canvas c, JsValue shapes)
    {
        c.Children.Clear();
        if (shapes is not JsArray list) return;
        foreach (var item in list)
        {
            var o = item.Get("o").AsObject();
            var p = item.Get("p").AsArray();
            double N(int i) => (int)p.Length > i && p[(uint)i].IsNumber() ? p[(uint)i].AsNumber() : 0;
            var shape = item.Get("shape").ToString();
            if (shape == "text")
            {
                var t = new TextBlock { Text = p[0].ToString(), FontSize = Number(o, "size") ?? 14 };
                Paint(o, "fill", b => t.Foreground = b, () => { });
                Canvas.SetLeft(t, N(1)); Canvas.SetTop(t, N(2)); c.Children.Add(t);
                continue;
            }
            Shape s = shape switch
            {
                "circle" => new Ellipse { Width = 2 * Math.Max(0, N(2)), Height = 2 * Math.Max(0, N(2)) },
                "rect" => new Rectangle { Width = Math.Max(0, N(2)), Height = Math.Max(0, N(3)), RadiusX = Number(o, "radius") ?? 0, RadiusY = Number(o, "radius") ?? 0 },
                "line" => new Line { X1 = N(0), Y1 = N(1), X2 = N(2), Y2 = N(3), StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round },
                _ => new Microsoft.UI.Xaml.Shapes.Path { Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry), p[0].ToString()) },
            };
            if (shape == "circle") { Canvas.SetLeft(s, N(0) - N(2)); Canvas.SetTop(s, N(1) - N(2)); }
            if (shape == "rect") { Canvas.SetLeft(s, N(0)); Canvas.SetTop(s, N(1)); }
            Paint(o, "fill", b => s.Fill = b, () => { });
            Paint(o, "stroke", b => s.Stroke = b, () => { });
            s.StrokeThickness = Number(o, "width") ?? 1;
            s.Opacity = Number(o, "opacity") ?? 1;
            c.Children.Add(s);
        }
    }

    // --- Lecture des propriétés ---------------------------------------------

    static List<JsValue> Children(ObjectInstance n) =>
        n.Get("children") is JsArray a ? a.Where(c => !c.IsNull() && !c.IsUndefined() && !c.IsBoolean()).ToList() : [];

    static string Text(ObjectInstance n, string key) => n.Get(key) is var v && (v.IsUndefined() || v.IsNull()) ? "" : v.ToString();
    static double? Number(ObjectInstance n, string key) => n.Get(key) is var v && v.IsNumber() && double.IsFinite(v.AsNumber()) ? v.AsNumber() : null;

    /// <summary>16, ou [horizontal, vertical], ou [gauche, haut, droite, bas].</summary>
    static Thickness Space(JsValue v)
    {
        if (v.IsNumber()) return new Thickness(v.AsNumber());
        if (v is not JsArray a) return default;
        var s = a.Select(x => x.IsNumber() ? x.AsNumber() : 0).ToArray();
        return s.Length switch { 2 => new Thickness(s[0], s[1], s[0], s[1]), 4 => new Thickness(s[0], s[1], s[2], s[3]), _ => default };
    }

    /// <summary>« #rgb », « #rrggbb », « #rrggbbaa », « accent », ou une liste pour un dégradé de haut en bas.</summary>
    static void Paint(ObjectInstance n, string key, Action<Brush> set, Action clear)
    {
        var v = n.Get(key);
        if (v is JsArray a && a.Length > 1)
        {
            var g = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
            for (uint i = 0; i < a.Length; i++) g.GradientStops.Add(new GradientStop { Color = Color(a[i].ToString()), Offset = (double)i / (a.Length - 1) });
            set(g);
        }
        else if (!v.IsString()) clear();
        else if (v.ToString() == "accent") set((Brush)Application.Current.Resources["AccentFillColorDefaultBrush"]);
        else set(new SolidColorBrush(Color(v.ToString())));
    }

    static Windows.UI.Color Color(string s)
    {
        if (s == "transparent") return Microsoft.UI.Colors.Transparent;
        var h = s.TrimStart('#');
        if (h.Length is 3 or 4) h = string.Concat(h.Select(c => $"{c}{c}"));
        if (h.Length == 6) h += "ff";
        if (h.Length != 8 || !uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var x)) throw new InvalidOperationException($"Couleur inconnue : « {s} »");
        return Windows.UI.Color.FromArgb((byte)x, (byte)(x >> 24), (byte)(x >> 16), (byte)(x >> 8));
    }
}
