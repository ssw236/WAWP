using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WAWP.Helpers;

namespace WAWP.Controls;

// Hold a bitmap only while this surface is in use. A Viewbox may resize the
// whole board without changing the logical width or height of this border.
public sealed class MapPanel : Border
{
    public static readonly DependencyProperty ArtworkProperty = DependencyProperty.Register(
        nameof(Artwork), typeof(Uri), typeof(MapPanel),
        new PropertyMetadata(null, (d, _) => ((MapPanel)d).Refresh()));
    public Uri Artwork { get => (Uri)GetValue(ArtworkProperty); set => SetValue(ArtworkProperty, value); }
    public int PixelLimit { get; set; } = 1920;
    private Window _window;
    private DispatcherTimer _resize;
    private (Uri Source, int Width, int Height) _current;

    public MapPanel()
    {
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window != null) _window.SizeChanged += Resized;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            if (_window != null) _window.SizeChanged -= Resized;
            _window = null;
            ClearImage();
        };
        SizeChanged += Resized;
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) Refresh();
            else ClearImage();
        };
    }

    private void ClearImage()
    {
        _resize?.Stop();
        _current = default;
        Background = null;
    }

    private void Resized(object sender, SizeChangedEventArgs e)
    {
        if (_window == null || Background == null) { Refresh(); return; }
        if (_resize == null)
        {
            _resize = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _resize.Tick += (_, _) => { _resize.Stop(); Refresh(); };
        }
        _resize.Stop();
        _resize.Start();
    }

    private void Refresh()
    {
        if (Artwork == null || ActualWidth < 1 || ActualHeight < 1 || (IsLoaded && !IsVisible))
        {
            ClearImage();
            return;
        }
        var size = new Rect(0, 0, ActualWidth, ActualHeight);
        if (PresentationSource.FromVisual(this)?.RootVisual is Visual root)
            size = TransformToAncestor(root).TransformBounds(size);
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = size.Width * dpi.DpiScaleX;
        var height = size.Height * dpi.DpiScaleY;
        var scale = Math.Min(1, Math.Min(PixelLimit / width, 1080 / height));
        var w = Math.Max(1, (int)Math.Ceiling(width * scale));
        var h = Math.Max(1, (int)Math.Ceiling(height * scale));
        if (_current == (Artwork, w, h)) return;
        ClearImage();
        try
        {
            if (MapImages.Read(Artwork, w, h) is not { } frame) return;
            var brush = new ImageBrush(frame) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            Background = brush;
            _current = (Artwork, w, h);
        }
        catch (Exception ex) { Constants.Log?.Warning("Map artwork unavailable: {Reason}", ex.Message); }
    }
}
