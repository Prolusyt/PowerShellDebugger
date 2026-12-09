using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using PSDebugger.Core.Editing;

namespace PSDebugger.Gui.Services;

/// <summary>
/// Middle-click auto-scroll for every scrollable area of the application (editor, documentation, lists, output),
/// as in web browsers: press the middle mouse button once, move the mouse up or down – the further away, the faster
/// it scrolls. Any click, Escape or the mouse wheel ends it. Holding the middle button and dragging also works;
/// releasing it then ends scrolling. Only scrolls the view: never changes, selects or runs anything.
/// </summary>
public static class AutoScroll
{
    public static bool Enabled { get; set; } = true;

    private static ScrollViewer? _viewer;
    private static Point _origin;
    private static double _x, _y;
    private static bool _moved;
    private static bool _captured;
    private static Popup? _marker;
    private static TextBlock? _markerArrows;
    private static readonly Stopwatch _clock = new();
    private static TimeSpan _lastTick;
    private static Point? _testPointer;
    private static bool _installed;

    public static bool IsActive => _viewer != null;

    /// <summary>Registers the handlers once for all windows of the application.</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(OnPreviewMouseDown), true);
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseUpEvent, new MouseButtonEventHandler(OnPreviewMouseUp), true);
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnPreviewMouseWheel), true);
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnPreviewKeyDown), true);
        if (Application.Current != null) Application.Current.Deactivated += (_, _) => Stop();
    }

    private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsActive)
        {
            // any click while scrolling only ends scrolling (it does not also click, select or place the caret)
            Stop();
            e.Handled = true;
            return;
        }
        if (!Enabled || e.ChangedButton != MouseButton.Middle || e.ButtonState != MouseButtonState.Pressed) return;
        var viewer = FindScrollable(e.OriginalSource as DependencyObject);
        if (viewer == null) return;
        if (Start(viewer, e.GetPosition(viewer), captureMouse: true)) e.Handled = true;
    }

    private static void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!IsActive || e.ChangedButton != MouseButton.Middle) return;
        // "hold and drag": releasing the button after moving ends it; a plain click keeps scrolling until the next click
        if (_moved) Stop();
        e.Handled = true;
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (IsActive) Stop();
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsActive) return;
        Stop();
        if (e.Key == Key.Escape) e.Handled = true;
    }

    /// <summary>Starts auto-scroll in a scroll viewer, with the origin relative to it.</summary>
    public static bool Start(ScrollViewer viewer, Point origin, bool captureMouse = true)
    {
        Stop();
        if (viewer.ScrollableHeight <= 0 && viewer.ScrollableWidth <= 0) return false;
        _viewer = viewer;
        _origin = origin;
        _x = viewer.HorizontalOffset;
        _y = viewer.VerticalOffset;
        _moved = false;
        _testPointer = null;
        _captured = captureMouse && Mouse.Capture(viewer, CaptureMode.SubTree);
        if (_captured) viewer.LostMouseCapture += OnLostCapture;
        ShowMarker(viewer, origin);
        UpdateCursor(0, 0);
        _clock.Restart();
        _lastTick = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
        return true;
    }

    public static void Stop()
    {
        var viewer = _viewer;
        if (viewer == null) return;
        _viewer = null;
        CompositionTarget.Rendering -= OnRendering;
        _clock.Stop();
        viewer.LostMouseCapture -= OnLostCapture;
        if (_captured && Mouse.Captured == viewer) Mouse.Capture(null);
        _captured = false;
        Mouse.OverrideCursor = null;
        if (_marker != null) _marker.IsOpen = false;
    }

    /// <summary>Self-test: scrolls one step as if the mouse were at <paramref name="pointer"/> for <paramref name="seconds"/>.</summary>
    internal static bool StepForTest(Point pointer, double seconds)
    {
        _testPointer = pointer;
        return Step(seconds);
    }

    private static void OnLostCapture(object sender, MouseEventArgs e)
    {
        if (Mouse.Captured != _viewer) Stop();
    }

    private static void OnRendering(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed;
        double dt = Math.Min((now - _lastTick).TotalSeconds, 0.1); // a stalled frame must not jump pages
        _lastTick = now;
        if (dt > 0) Step(dt);
    }

    private static bool Step(double seconds)
    {
        var viewer = _viewer;
        if (viewer == null) return false;
        if (!viewer.IsVisible) { Stop(); return false; }
        var pointer = _testPointer ?? Mouse.GetPosition(viewer);
        double dx = pointer.X - _origin.X, dy = pointer.Y - _origin.Y;
        if (AutoScrollMath.LeftDeadZone(dx, dy)) _moved = true;
        var (vx, vy) = AutoScrollMath.Velocity(viewer.ScrollableWidth > 0 ? dx : 0, viewer.ScrollableHeight > 0 ? dy : 0);
        UpdateCursor(vx, vy);
        if (vx == 0 && vy == 0) return false;

        // lists scroll by items, not pixels: convert with the size of one unit
        double unitY = viewer.ViewportHeight > 0 && viewer.CanContentScroll ? Math.Max(1, viewer.ActualHeight / viewer.ViewportHeight) : 1;
        double unitX = viewer.ViewportWidth > 0 && viewer.CanContentScroll ? Math.Max(1, viewer.ActualWidth / viewer.ViewportWidth) : 1;
        // the user may have scrolled in between (keyboard, scroll bar): continue from where the view is
        if (Math.Abs(viewer.VerticalOffset - _y) > 1) _y = viewer.VerticalOffset;
        if (Math.Abs(viewer.HorizontalOffset - _x) > 1) _x = viewer.HorizontalOffset;
        double oldX = viewer.HorizontalOffset, oldY = viewer.VerticalOffset;
        _y = Math.Clamp(_y + vy * seconds / unitY, 0, viewer.ScrollableHeight);
        _x = Math.Clamp(_x + vx * seconds / unitX, 0, viewer.ScrollableWidth);
        if (vy != 0) viewer.ScrollToVerticalOffset(_y);
        if (vx != 0) viewer.ScrollToHorizontalOffset(_x);
        viewer.UpdateLayout();
        return Math.Abs(viewer.VerticalOffset - oldY) > 0.01 || Math.Abs(viewer.HorizontalOffset - oldX) > 0.01
               || Math.Abs(_y - oldY) > 0.01 || Math.Abs(_x - oldX) > 0.01;
    }

    /// <summary>Finds the nearest scroll viewer above the clicked element that can actually scroll.</summary>
    internal static ScrollViewer? FindScrollable(DependencyObject? start)
    {
        for (var d = start; d != null; d = Parent(d))
        {
            if (d is ScrollBar) return null; // the middle click on a scroll bar keeps its own meaning
            if (d is ScrollViewer sv && (sv.ScrollableHeight > 0 || sv.ScrollableWidth > 0)) return sv;
            if (d is FlowDocumentScrollViewer fv && FindChild<ScrollViewer>(fv) is { } inner && (inner.ScrollableHeight > 0 || inner.ScrollableWidth > 0))
                return inner;
            if (d is Window) break;
        }
        return null;
    }

    private static DependencyObject? Parent(DependencyObject d)
    {
        if (d is Visual or System.Windows.Media.Media3D.Visual3D)
            return VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d);
        if (d is FrameworkContentElement fce) return fce.Parent;
        return LogicalTreeHelper.GetParent(d);
    }

    internal static T? FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } found) return found;
        }
        return null;
    }

    private static void UpdateCursor(double vx, double vy)
    {
        if (_viewer == null) return;
        bool canV = _viewer.ScrollableHeight > 0, canH = _viewer.ScrollableWidth > 0;
        Cursor c = (Math.Sign(vx), Math.Sign(vy)) switch
        {
            (0, -1) => Cursors.ScrollN,
            (0, 1) => Cursors.ScrollS,
            (-1, 0) => Cursors.ScrollW,
            (1, 0) => Cursors.ScrollE,
            (-1, -1) => Cursors.ScrollNW,
            (1, -1) => Cursors.ScrollNE,
            (-1, 1) => Cursors.ScrollSW,
            (1, 1) => Cursors.ScrollSE,
            _ => canV && canH ? Cursors.ScrollAll : canV ? Cursors.ScrollNS : Cursors.ScrollWE,
        };
        if (_testPointer == null && Mouse.OverrideCursor != c) Mouse.OverrideCursor = c;
    }

    private static void ShowMarker(ScrollViewer viewer, Point origin)
    {
        const double size = 30;
        if (_marker == null)
        {
            var circle = new Ellipse { Width = size, Height = size, StrokeThickness = 1.5, Opacity = 0.92 };
            circle.SetResourceReference(Shape.FillProperty, "Bg.Panel");
            circle.SetResourceReference(Shape.StrokeProperty, "Fg.Subtle");
            _markerArrows = new TextBlock { FontSize = 9, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, LineHeight = 9, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            _markerArrows.SetResourceReference(TextBlock.ForegroundProperty, "Fg.Default");
            var dot = new Ellipse { Width = 4, Height = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(Shape.FillProperty, "Fg.Default");
            var grid = new Grid { Width = size, Height = size, IsHitTestVisible = false };
            grid.Children.Add(circle);
            grid.Children.Add(dot);
            grid.Children.Add(_markerArrows);
            _marker = new Popup { Child = grid, AllowsTransparency = true, Placement = PlacementMode.Relative, IsHitTestVisible = false, Focusable = false, StaysOpen = true };
        }
        bool canV = viewer.ScrollableHeight > 0, canH = viewer.ScrollableWidth > 0;
        _markerArrows!.Text = canV && canH ? "▲\n◀   ▶\n▼" : canV ? "▲\n\n▼" : "◀   ▶";
        _marker.IsOpen = false;
        _marker.PlacementTarget = viewer;
        _marker.HorizontalOffset = origin.X - size / 2;
        _marker.VerticalOffset = origin.Y - size / 2;
        _marker.IsOpen = true;
    }
}
