using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Windget.Widgets;

/// <summary>Petit : heure et date. Moyen : avec cadran. Grand : avec cadran et fuseaux.</summary>
public sealed class ClockWidget : IWidget, IPausable
{
    static readonly (string City, string Zone)[] Cities =
        [("New York", "Eastern Standard Time"), ("Londres", "GMT Standard Time"), ("Tokyo", "Tokyo Standard Time")];

    readonly Microsoft.UI.Xaml.Controls.Grid _view = new() { Padding = new Thickness(16) };
    readonly DispatcherQueueTimer _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
    readonly TextBlock _day = Text(13, 0.7), _time = Text(44, 1, FontWeights.SemiBold), _date = Text(13, 0.7);
    readonly StackPanel _digital = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly StackPanel _zones = new() { VerticalAlignment = VerticalAlignment.Center, Spacing = 10 };
    readonly List<(TextBlock Text, TimeZoneInfo Zone)> _zoneTimes = [];
    readonly RotateTransform _h = new(), _m = new(), _s = new();
    readonly Viewbox _dial;
    Size _size;
    bool _paused;

    public string Name => "Horloge";
    public Size DefaultSize => new(4, 2);
    public Size MinSize => new(2, 2);
    public Size MaxSize => new(6, 6);
    public FrameworkElement View => _view;
    public bool Paused
    {
        get => _paused;
        set
        {
            if (value == _paused) return;
            _paused = value;
            if (value) _timer.Stop(); else Tick();
        }
    }

    public ClockWidget()
    {
        _digital.Children.Add(_day); _digital.Children.Add(_time); _digital.Children.Add(_date);
        _dial = BuildDial();
        foreach (var (city, id) in Cities)
        {
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)) continue;
            var row = new Microsoft.UI.Xaml.Controls.Grid();
            var time = Text(14, 1, FontWeights.SemiBold); time.HorizontalAlignment = HorizontalAlignment.Right;
            row.Children.Add(Text(14, 0.7, null, city)); row.Children.Add(time);
            _zones.Children.Add(row); _zoneTimes.Add((time, zone));
        }
        _view.Children.Add(_digital); _view.Children.Add(_dial); _view.Children.Add(_zones);
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => Tick();
        Resize(DefaultSize);
    }

    static TextBlock Text(double size, double opacity, Windows.UI.Text.FontWeight? weight = null, string text = "") => new()
    {
        Text = text, FontSize = size, Opacity = opacity, FontWeight = weight ?? FontWeights.Normal,
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), TextWrapping = TextWrapping.NoWrap,
    };

    public void Resize(Size size)
    {
        if (size == _size) return;
        _size = size;
        bool wide = size.W >= 4, tall = size.H >= 4, large = wide && tall;
        _view.ColumnDefinitions.Clear(); _view.RowDefinitions.Clear();
        _view.ColumnSpacing = _view.RowSpacing = 14;
        _dial.Visibility = wide || tall ? Visibility.Visible : Visibility.Collapsed;
        _zones.Visibility = large ? Visibility.Visible : Visibility.Collapsed;
        if (wide) { _view.ColumnDefinitions.Add(new()); _view.ColumnDefinitions.Add(new()); }
        if (tall) { _view.RowDefinitions.Add(new()); _view.RowDefinitions.Add(large ? new() { Height = GridLength.Auto } : new()); }
        Microsoft.UI.Xaml.Controls.Grid.SetColumn(_dial, wide ? 1 : 0);
        Microsoft.UI.Xaml.Controls.Grid.SetRow(_dial, tall && !wide ? 1 : 0);
        Microsoft.UI.Xaml.Controls.Grid.SetRow(_zones, large ? 1 : 0);
        Microsoft.UI.Xaml.Controls.Grid.SetColumnSpan(_zones, wide ? 2 : 1);
        Tick();
    }

    void Tick()
    {
        var now = DateTime.Now;
        var fr = CultureInfo.CurrentCulture;
        var day = now.ToString("dddd", fr);
        _day.Text = char.ToUpper(day[0], fr) + day[1..];
        _time.Text = now.ToString("t", fr);
        _date.Text = now.ToString("M", fr);
        _h.Angle = now.Hour % 12 * 30 + now.Minute * 0.5;
        _m.Angle = now.Minute * 6;
        _s.Angle = now.Second * 6;
        foreach (var (text, zone) in _zoneTimes) text.Text = TimeZoneInfo.ConvertTime(now, zone).ToString("t", fr);

        if (_paused) return;
        // Sans trotteuse visible, un seul réveil par minute suffit.
        var wait = _dial.Visibility == Visibility.Visible ? 1000 - now.Millisecond : 60000 - now.Second * 1000 - now.Millisecond;
        _timer.Interval = TimeSpan.FromMilliseconds(wait + 5);
        _timer.Start();
    }

    Viewbox BuildDial()
    {
        var ink = (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        var accent = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        var c = new Canvas { Width = 200, Height = 200 };
        void Hand(double angle, RotateTransform? turn, double from, double to, double width, Brush brush, double opacity = 1) =>
            c.Children.Add(new Line
            {
                X1 = 100, X2 = 100, Y1 = 100 - from, Y2 = 100 - to, StrokeThickness = width, Stroke = brush, Opacity = opacity,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                RenderTransform = Center(turn ?? new RotateTransform { Angle = angle }),
            });
        for (var i = 0; i < 12; i++) Hand(i * 30, null, i % 3 == 0 ? 82 : 88, 94, i % 3 == 0 ? 5 : 3, ink, i % 3 == 0 ? 0.9 : 0.4);
        Hand(0, _h, 0, 50, 8, ink); Hand(0, _m, 0, 74, 6, ink); Hand(0, _s, -14, 80, 2.5, accent);
        var hub = new Ellipse { Width = 12, Height = 12, Fill = accent };
        Canvas.SetLeft(hub, 94); Canvas.SetTop(hub, 94); c.Children.Add(hub);
        return new Viewbox { Child = c, Stretch = Stretch.Uniform };
    }

    static RotateTransform Center(RotateTransform r) { r.CenterX = r.CenterY = 100; return r; }

    public void Stop() => _timer.Stop();
}
