namespace ChemCalculationAndManagementApp.Controls;

public class PlanViewport : Grid
{
    private const double MinZoom = 0.25;
    private const double MaxZoom = 3.0;

    private double _zoom = 1.0;
    private double _offsetX;
    private double _offsetY;

    private double _lastPanX;
    private double _lastPanY;
    private double _lastPinchScale = 1.0;
    private bool _isPanning;

    public AbsoluteLayout Content { get; }

    public double Zoom => _zoom;
    public double OffsetX => _offsetX;
    public double OffsetY => _offsetY;

    private double _contentWidth;
    private double _contentHeight;

    public event EventHandler? TransformChanged;

    public PlanViewport()
    {
        IsClippedToBounds = true;
        BackgroundColor = Color.FromArgb("#fafbfc");

        Content = new AbsoluteLayout
        {
            AnchorX = 0,
            AnchorY = 0
        };

        Children.Add(Content);

        var pinch = new PinchGestureRecognizer();
        pinch.PinchUpdated += OnPinchUpdated;
        GestureRecognizers.Add(pinch);

        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnPanUpdated;
        GestureRecognizers.Add(pan);

#if WINDOWS
        Loaded += OnWindowsLoaded;
#endif
    }

    public void ApplyTransform()
    {
        Content.Scale = _zoom;
        Content.TranslationX = _offsetX;
        Content.TranslationY = _offsetY;
        TransformChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Pan(double dx, double dy)
    {
        _offsetX += dx;
        _offsetY += dy;
        ApplyTransform();
    }

    public void ZoomAt(Point viewportPoint, double factor)
    {
        var newZoom = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        if (Math.Abs(newZoom - _zoom) < 0.0001)
        {
            return;
        }

        var k = newZoom / _zoom;
        _offsetX = viewportPoint.X - (viewportPoint.X - _offsetX) * k;
        _offsetY = viewportPoint.Y - (viewportPoint.Y - _offsetY) * k;
        _zoom = newZoom;
        ApplyTransform();
    }

    public void ResetView()
    {
        if (_contentWidth > 0 && _contentHeight > 0)
        {
            FitToContent(_contentWidth, _contentHeight);
        }
        else
        {
            _zoom = 1.0;
            _offsetX = 0;
            _offsetY = 0;
            ApplyTransform();
        }
    }

    public void ScrollToContentPoint(Point contentPoint)
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        _offsetX = Width / 2.0 - contentPoint.X * _zoom;
        _offsetY = Height / 2.0 - contentPoint.Y * _zoom;
        ApplyTransform();
    }

    public void FitToContent(double contentWidth, double contentHeight)
    {
        if (Width <= 0 || Height <= 0)
        {
            return;
        }

        var zx = contentWidth > 0 ? Width / contentWidth : 1.0;
        var zy = contentHeight > 0 ? Height / contentHeight : 1.0;
        _zoom = Math.Min(Math.Min(zx, zy), 1.0);

        _offsetX = (Width - contentWidth * _zoom) / 2.0;
        _offsetY = (Height - contentHeight * _zoom) / 2.0;

        if (_offsetX < 0) _offsetX = 0;
        if (_offsetY < 0) _offsetY = 0;

        ApplyTransform();
    }

    public void SetContentSize(double width, double height)
    {
        _contentWidth = width;
        _contentHeight = height;
        Content.WidthRequest = width;
        Content.HeightRequest = height;
    }

    private void OnPinchUpdated(object? sender, PinchGestureUpdatedEventArgs e)
    {
        switch (e.Status)
        {
            case GestureStatus.Started:
                _lastPinchScale = 1.0;
                break;
            case GestureStatus.Running:
                var scaleChange = e.Scale / _lastPinchScale;
                _lastPinchScale = e.Scale;
                var center = new Point(e.ScaleOrigin.X * Width, e.ScaleOrigin.Y * Height);
                ZoomAt(center, scaleChange);
                break;
            case GestureStatus.Completed:
                _lastPinchScale = 1.0;
                break;
        }
    }

    private void OnPanUpdated(object? sender, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                _isPanning = true;
                _lastPanX = 0;
                _lastPanY = 0;
                break;
            case GestureStatus.Running:
                if (_isPanning)
                {
                    var dx = e.TotalX - _lastPanX;
                    var dy = e.TotalY - _lastPanY;
                    _lastPanX = e.TotalX;
                    _lastPanY = e.TotalY;
                    Pan(dx, dy);
                }
                break;
            case GestureStatus.Completed:
            case GestureStatus.Canceled:
                _isPanning = false;
                break;
        }
    }

#if WINDOWS
    private void OnWindowsLoaded(object? sender, EventArgs e)
    {
        if (Handler?.PlatformView is Microsoft.UI.Xaml.UIElement native)
        {
            native.PointerPressed += OnWindowsPointerPressed;
            native.PointerMoved += OnWindowsPointerMoved;
            native.PointerReleased += OnWindowsPointerReleased;
            native.PointerWheelChanged += OnWindowsPointerWheelChanged;
        }
    }

    private Microsoft.UI.Input.PointerPoint? _winPointerStart;
    private bool _winIsDragging;

    private void OnWindowsPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
    {
        if (sender is not Microsoft.UI.Xaml.UIElement element)
        {
            return;
        }

        if (args.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
        {
            var point = args.GetCurrentPoint(element);
            if (point.Properties.IsLeftButtonPressed)
            {
                _winPointerStart = point;
                _winIsDragging = true;
                element.CapturePointer(args.Pointer);
                args.Handled = true;
            }
        }
    }

    private void OnWindowsPointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
    {
        if (!_winIsDragging || _winPointerStart is null || sender is not Microsoft.UI.Xaml.UIElement element)
        {
            return;
        }

        var point = args.GetCurrentPoint(element);
        var dx = point.Position.X - _winPointerStart.Position.X;
        var dy = point.Position.Y - _winPointerStart.Position.Y;
        _winPointerStart = point;
        Pan(dx, dy);
        args.Handled = true;
    }

    private void OnWindowsPointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
    {
        if (sender is Microsoft.UI.Xaml.UIElement element)
        {
            element.ReleasePointerCapture(args.Pointer);
        }
        _winIsDragging = false;
        _winPointerStart = null;
        args.Handled = true;
    }

    private void OnWindowsPointerWheelChanged(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs args)
    {
        if (sender is not Microsoft.UI.Xaml.UIElement element)
        {
            return;
        }

        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control);
        if ((ctrl & Windows.UI.Core.CoreVirtualKeyStates.Down) != Windows.UI.Core.CoreVirtualKeyStates.Down)
        {
            return;
        }

        var point = args.GetCurrentPoint(element);
        var factor = point.Properties.MouseWheelDelta > 0 ? 1.1 : 1.0 / 1.1;
        var center = new Point(point.Position.X, point.Position.Y);
        ZoomAt(center, factor);
        args.Handled = true;
    }
#endif
}
