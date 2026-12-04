using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SubtitleForge;

public enum SeriesGlassKind
{
    None,
    Clear,
    Accent,
    Field
}

public static class SeriesGlass
{
    public static readonly DependencyProperty BackdropProperty = DependencyProperty.RegisterAttached(
        "Backdrop", typeof(FrameworkElement), typeof(SeriesGlass),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached(
        "Kind", typeof(SeriesGlassKind), typeof(SeriesGlass),
        new PropertyMetadata(SeriesGlassKind.None, ChangeKind));

    private static readonly DependencyPropertyKey FillPropertyKey = DependencyProperty.RegisterAttachedReadOnly(
        "Fill", typeof(Brush), typeof(SeriesGlass), new PropertyMetadata(null));

    public static readonly DependencyProperty FillProperty = FillPropertyKey.DependencyProperty;

    private static readonly DependencyProperty SurfaceProperty = DependencyProperty.RegisterAttached(
        "Surface", typeof(Surface), typeof(SeriesGlass));

    public static FrameworkElement? GetBackdrop(DependencyObject element) => (FrameworkElement?)element.GetValue(BackdropProperty);
    public static void SetBackdrop(DependencyObject element, FrameworkElement? value) => element.SetValue(BackdropProperty, value);
    public static SeriesGlassKind GetKind(DependencyObject element) => (SeriesGlassKind)element.GetValue(KindProperty);
    public static void SetKind(DependencyObject element, SeriesGlassKind value) => element.SetValue(KindProperty, value);
    public static Brush? GetFill(DependencyObject element) => (Brush?)element.GetValue(FillProperty);

    private static void ChangeKind(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        if (element.GetValue(SurfaceProperty) is Surface old)
            old.Dispose();

        var kind = (SeriesGlassKind)args.NewValue;
        if (kind == SeriesGlassKind.None)
        {
            element.ClearValue(SurfaceProperty);
            element.ClearValue(FillPropertyKey);
            return;
        }

        var surface = new Surface((FrameworkElement)element, kind);
        element.SetValue(SurfaceProperty, surface);
        element.SetValue(FillPropertyKey, surface.Fill);
    }

    private sealed class Surface : IDisposable
    {
        private static readonly Point RestingLight = new(0.28, 0.05);
        private readonly FrameworkElement _owner;
        private readonly VisualBrush _sample = new() { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, AutoLayoutContent = false };
        private readonly VisualBrush _edgeSample = new() { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, AutoLayoutContent = false };
        private readonly RadialGradientBrush _light = new()
        {
            Center = RestingLight,
            GradientOrigin = RestingLight,
            RadiusX = 0.31,
            RadiusY = 0.58,
            GradientStops =
            [
                new GradientStop(Color.FromArgb(161, 255, 255, 255), 0),
                new GradientStop(Color.FromArgb(30, 255, 255, 255), 0.64),
                new GradientStop(Colors.Transparent, 1)
            ]
        };

        public DrawingBrush Fill { get; }

        public Surface(FrameworkElement owner, SeriesGlassKind kind)
        {
            _owner = owner;
            var unit = new RectangleGeometry(new Rect(0, 0, 1, 1));
            var rim = new DrawingGroup
            {
                OpacityMask = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(0, 1),
                    GradientStops =
                    [
                        new GradientStop(Colors.White, 0),
                        new GradientStop(Colors.Transparent, 0.17),
                        new GradientStop(Colors.Transparent, 0.85),
                        new GradientStop(Colors.White, 1)
                    ]
                },
                Children = [new GeometryDrawing(_edgeSample, null, unit)]
            };
            var tint = new SolidColorBrush(kind switch
            {
                SeriesGlassKind.Accent => Color.FromArgb(78, 147, 201, 248),
                SeriesGlassKind.Field => Color.FromArgb(112, 255, 255, 255),
                _ => Color.FromArgb(49, 255, 255, 255)
            });

            Fill = new DrawingBrush(new DrawingGroup
            {
                Children =
                [
                    new GeometryDrawing(_sample, null, unit),
                    rim,
                    new GeometryDrawing(tint, null, unit),
                    new GeometryDrawing(_light, null, unit)
                ]
            }) { Stretch = Stretch.Fill };

            _owner.LayoutUpdated += UpdateSample;
            _owner.Loaded += AttachLayout;
            _owner.Unloaded += DetachLayout;
            _owner.MouseMove += MoveLight;
            _owner.MouseLeave += ResetLight;
            _owner.PreviewMouseLeftButtonDown += Press;
            _owner.PreviewMouseLeftButtonUp += Release;
            if (_owner is ComboBox)
                _owner.Resources["ComboBoxBackgroundPointerOver"] = Fill;
        }

        private void UpdateSample(object? sender, EventArgs args)
        {
            if (GetBackdrop(_owner) is not { } backdrop ||
                _owner.ActualWidth <= 2 || _owner.ActualHeight <= 2 ||
                _owner.FindCommonVisualAncestor(backdrop) is null)
                return;

            Rect bounds = _owner.TransformToVisual(backdrop).TransformBounds(new Rect(_owner.RenderSize));
            if (!ReferenceEquals(_sample.Visual, backdrop))
                _sample.Visual = _edgeSample.Visual = backdrop;

            var center = bounds;
            center.Inflate(-0.85, -0.5);
            if (_sample.Viewbox == center)
                return;

            _sample.Viewbox = center;
            bounds.Inflate(1.35, 1.25);
            bounds.Offset(0, -1);
            _edgeSample.Viewbox = bounds;
        }

        private void AttachLayout(object sender, RoutedEventArgs args)
        {
            _owner.LayoutUpdated -= UpdateSample;
            _owner.LayoutUpdated += UpdateSample;
            UpdateSample(sender, args);
        }

        private void DetachLayout(object sender, RoutedEventArgs args) => _owner.LayoutUpdated -= UpdateSample;

        private void MoveLight(object sender, MouseEventArgs args)
        {
            var point = args.GetPosition(_owner);
            _light.Center = _light.GradientOrigin = new Point(
                Math.Clamp(point.X / Math.Max(1, _owner.ActualWidth), 0.1, 0.9), 0.05);
        }

        private void ResetLight(object sender, MouseEventArgs args)
        {
            _light.Center = _light.GradientOrigin = RestingLight;
            AnimateLight(0.31);
        }

        private void Press(object sender, MouseButtonEventArgs args) => AnimateLight(0.22);
        private void Release(object sender, MouseButtonEventArgs args) => AnimateLight(0.31);

        private void AnimateLight(double radius)
        {
            if (SystemParameters.ClientAreaAnimation)
                _light.BeginAnimation(RadialGradientBrush.RadiusXProperty,
                    new DoubleAnimation(radius, TimeSpan.FromMilliseconds(140)));
            else
                _light.RadiusX = radius;
        }

        public void Dispose()
        {
            _owner.LayoutUpdated -= UpdateSample;
            _owner.Loaded -= AttachLayout;
            _owner.Unloaded -= DetachLayout;
            _owner.MouseMove -= MoveLight;
            _owner.MouseLeave -= ResetLight;
            _owner.PreviewMouseLeftButtonDown -= Press;
            _owner.PreviewMouseLeftButtonUp -= Release;
            if (_owner is ComboBox)
                _owner.Resources.Remove("ComboBoxBackgroundPointerOver");
        }
    }
}
