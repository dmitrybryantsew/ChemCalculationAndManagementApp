using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace ChemCalculationAndManagementApp.Controls;

public class ConnectorInfo
{
    public Point From { get; set; }
    public Point To { get; set; }
}

public class PlanConnectorLayer : SKCanvasView
{
    private List<ConnectorInfo> _connectors = [];

    public void UpdateConnectors(List<ConnectorInfo> connectors)
    {
        _connectors = connectors;
        InvalidateSurface();
    }

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);

        var canvas = e.Surface.Canvas;
        canvas.Clear();

        using var paint = new SKPaint
        {
            Color = SKColor.Parse("#8957e5"),
            StrokeWidth = 2,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke
        };

        foreach (var connector in _connectors)
        {
            var startX = (float)connector.From.X;
            var startY = (float)connector.From.Y;
            var endX = (float)connector.To.X;
            var endY = (float)connector.To.Y;

            var midY = (startY + endY) / 2f;

            var path = new SKPath();
            path.MoveTo(startX, startY);
            path.CubicTo(startX, midY, endX, midY, endX, endY);
            canvas.DrawPath(path, paint);
        }
    }
}
