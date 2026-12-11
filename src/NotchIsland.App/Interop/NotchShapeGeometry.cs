using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace NotchIsland.App.Interop;

/// <summary>
/// Builds continuous concave-ear ("S-curve") hardware notch silhouettes matching iOS/macOS
/// display notches, shared cleanly across Win2D lens rendering, Composition backdrop masks,
/// Composition content clips, and XAML hit-test/background paths.
/// </summary>
public static class NotchShapeGeometry
{
    /// <summary>
    /// Normalized cubic Bezier tension (~0.62) yielding a softer Apple continuous-curvature
    /// transition between the horizontal top screen bezel, vertical wall, and bottom floor.
    /// </summary>
    public const float BezierTension = 0.62f;

    public const double DefaultEarDip = 15.0;

    public readonly record struct NotchMetrics(
        float Width,
        float Height,
        float EarWidth,
        float TopArcHeight,
        float BottomRadius);

    public static NotchMetrics ResolveMetrics(
        float width,
        float height,
        float earDip,
        float bottomRadius)
    {
        var safeW = MathF.Max(4f, width);
        var safeH = MathF.Max(4f, height);
        var ear = Math.Clamp(earDip, 2f, safeW * 0.22f);
        var innerW = MathF.Max(2f, safeW - ear * 2f);
        var topArc = Math.Clamp(ear * 0.85f, 2f, safeH * 0.36f);
        var botR = Math.Clamp(bottomRadius, 2f, MathF.Min(innerW * 0.5f, safeH - topArc));
        return new NotchMetrics(safeW, safeH, ear, topArc, botR);
    }

    public static CanvasGeometry CreateFillGeometry(
        ICanvasResourceCreator device,
        float width,
        float height,
        float earDip,
        float bottomRadius)
    {
        var m = ResolveMetrics(width, height, earDip, bottomRadius);
        const float k = BezierTension;

        using var builder = new CanvasPathBuilder(device);
        builder.BeginFigure(0f, 0f);
        builder.AddLine(m.Width, 0f);

        // Top-right concave ear: tangent (-1, 0) at top bezel -> (0, +1) into right wall
        builder.AddCubicBezier(
            new Vector2(m.Width - k * m.EarWidth, 0f),
            new Vector2(m.Width - m.EarWidth, (1f - k) * m.TopArcHeight),
            new Vector2(m.Width - m.EarWidth, m.TopArcHeight));

        if (m.Height - m.BottomRadius > m.TopArcHeight + 0.05f)
        {
            builder.AddLine(m.Width - m.EarWidth, m.Height - m.BottomRadius);
        }

        // Bottom-right convex corner
        builder.AddCubicBezier(
            new Vector2(m.Width - m.EarWidth, m.Height - (1f - k) * m.BottomRadius),
            new Vector2(m.Width - m.EarWidth - (1f - k) * m.BottomRadius, m.Height),
            new Vector2(m.Width - m.EarWidth - m.BottomRadius, m.Height));

        if (m.Width - m.EarWidth - m.BottomRadius > m.EarWidth + m.BottomRadius + 0.05f)
        {
            builder.AddLine(m.EarWidth + m.BottomRadius, m.Height);
        }

        // Bottom-left convex corner
        builder.AddCubicBezier(
            new Vector2(m.EarWidth + (1f - k) * m.BottomRadius, m.Height),
            new Vector2(m.EarWidth, m.Height - (1f - k) * m.BottomRadius),
            new Vector2(m.EarWidth, m.Height - m.BottomRadius));

        if (m.Height - m.BottomRadius > m.TopArcHeight + 0.05f)
        {
            builder.AddLine(m.EarWidth, m.TopArcHeight);
        }

        // Top-left concave ear: tangent (0, -1) -> (-1, 0) into top bezel
        builder.AddCubicBezier(
            new Vector2(m.EarWidth, (1f - k) * m.TopArcHeight),
            new Vector2(k * m.EarWidth, 0f),
            new Vector2(0f, 0f));

        builder.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(builder);
    }

    /// <summary>
    /// Creates an open U-with-flared-ears path (without closing across the top bezel y=0)
    /// so specular rims and borders follow the curved silhouette without drawing a horizontal top line.
    /// </summary>
    public static CanvasGeometry CreateOpenOutlineGeometry(
        ICanvasResourceCreator device,
        float width,
        float height,
        float earDip,
        float bottomRadius,
        float inset = 0f,
        float topTipDrop = 0f)
    {
        var m = ResolveMetrics(width, height, earDip, bottomRadius);
        const float k = BezierTension;

        var safeInset = Math.Clamp(inset, 0f, MathF.Min(m.Width * 0.1f, m.Height * 0.25f));
        var xLeftTip = safeInset;
        var xRightTip = MathF.Max(xLeftTip + 2f, m.Width - safeInset);
        var xLeftWall = Math.Clamp(m.EarWidth + safeInset, xLeftTip + 1f, m.Width * 0.48f);
        var xRightWall = Math.Clamp(m.Width - m.EarWidth - safeInset, m.Width * 0.52f, xRightTip - 1f);
        var earSpan = MathF.Max(1f, xLeftWall - xLeftTip);
        var topY = Math.Clamp(topTipDrop, 0f, m.TopArcHeight * 0.25f);
        var bottomY = MathF.Max(topY + 2f, m.Height - safeInset);
        var topArc = Math.Clamp(m.TopArcHeight, 1f, (bottomY - topY) * 0.45f);
        var botR = Math.Clamp(m.BottomRadius - safeInset, 1f, MathF.Min((xRightWall - xLeftWall) * 0.5f, bottomY - topY - topArc));

        using var builder = new CanvasPathBuilder(device);
        builder.BeginFigure(xRightTip, topY);

        // Top-right ear
        builder.AddCubicBezier(
            new Vector2(xRightTip - k * earSpan, topY),
            new Vector2(xRightWall, topY + (1f - k) * topArc),
            new Vector2(xRightWall, topY + topArc));

        if (bottomY - botR > topY + topArc + 0.05f)
        {
            builder.AddLine(xRightWall, bottomY - botR);
        }

        // Bottom-right corner
        builder.AddCubicBezier(
            new Vector2(xRightWall, bottomY - (1f - k) * botR),
            new Vector2(xRightWall - (1f - k) * botR, bottomY),
            new Vector2(xRightWall - botR, bottomY));

        if (xRightWall - botR > xLeftWall + botR + 0.05f)
        {
            builder.AddLine(xLeftWall + botR, bottomY);
        }

        // Bottom-left corner
        builder.AddCubicBezier(
            new Vector2(xLeftWall + (1f - k) * botR, bottomY),
            new Vector2(xLeftWall, bottomY - (1f - k) * botR),
            new Vector2(xLeftWall, bottomY - botR));

        if (bottomY - botR > topY + topArc + 0.05f)
        {
            builder.AddLine(xLeftWall, topY + topArc);
        }

        // Top-left ear
        builder.AddCubicBezier(
            new Vector2(xLeftWall, topY + (1f - k) * topArc),
            new Vector2(xLeftTip + k * earSpan, topY),
            new Vector2(xLeftTip, topY));

        builder.EndFigure(CanvasFigureLoop.Open);
        return CanvasGeometry.CreatePath(builder);
    }

    public sealed class XamlNotchPathHolder
    {
        public PathGeometry Geometry { get; } = new();
        private readonly PathFigure _figure;
        private readonly LineSegment? _topSeg;
        private readonly BezierSegment _topRightEar;
        private readonly LineSegment _rightWall;
        private readonly BezierSegment _botRightCorner;
        private readonly LineSegment _bottomFloor;
        private readonly BezierSegment _botLeftCorner;
        private readonly LineSegment _leftWall;
        private readonly BezierSegment _topLeftEar;
        private readonly bool _isClosed;

        public XamlNotchPathHolder(bool isClosed)
        {
            _isClosed = isClosed;
            _figure = new PathFigure
            {
                IsClosed = isClosed,
                IsFilled = isClosed
            };

            if (isClosed)
            {
                _topSeg = new LineSegment();
                _figure.Segments.Add(_topSeg);
            }

            _topRightEar = new BezierSegment();
            _rightWall = new LineSegment();
            _botRightCorner = new BezierSegment();
            _bottomFloor = new LineSegment();
            _botLeftCorner = new BezierSegment();
            _leftWall = new LineSegment();
            _topLeftEar = new BezierSegment();

            _figure.Segments.Add(_topRightEar);
            _figure.Segments.Add(_rightWall);
            _figure.Segments.Add(_botRightCorner);
            _figure.Segments.Add(_bottomFloor);
            _figure.Segments.Add(_botLeftCorner);
            _figure.Segments.Add(_leftWall);
            _figure.Segments.Add(_topLeftEar);

            Geometry.Figures.Add(_figure);
        }

        public void Update(float width, float height, float earDip, float bottomRadius, float inset = 0f)
        {
            var m = ResolveMetrics(width, height, earDip, bottomRadius);
            const double k = BezierTension;

            var safeInset = _isClosed ? 0f : Math.Clamp(inset, 0f, MathF.Min(m.Width * 0.1f, m.Height * 0.25f));
            var xLeftTip = (double)safeInset;
            var xRightTip = Math.Max(xLeftTip + 2.0, m.Width - safeInset);
            var xLeftWall = Math.Clamp((double)m.EarWidth + safeInset, xLeftTip + 1.0, m.Width * 0.48);
            var xRightWall = Math.Clamp((double)m.Width - m.EarWidth - safeInset, m.Width * 0.52, xRightTip - 1.0);
            var earSpan = Math.Max(1.0, xLeftWall - xLeftTip);
            var topY = safeInset > 0f ? 0.5 * safeInset : 0.0;
            var bottomY = Math.Max(topY + 2.0, m.Height - safeInset);
            var topArc = Math.Clamp((double)m.TopArcHeight, 1.0, (bottomY - topY) * 0.45);
            var botR = Math.Clamp((double)m.BottomRadius - safeInset, 1.0, Math.Min((xRightWall - xLeftWall) * 0.5, bottomY - topY - topArc));

            if (_isClosed && _topSeg is not null)
            {
                _figure.StartPoint = new Point(xLeftTip, topY);
                _topSeg.Point = new Point(xRightTip, topY);
            }
            else
            {
                _figure.StartPoint = new Point(xRightTip, topY);
            }

            _topRightEar.Point1 = new Point(xRightTip - k * earSpan, topY);
            _topRightEar.Point2 = new Point(xRightWall, topY + (1.0 - k) * topArc);
            _topRightEar.Point3 = new Point(xRightWall, topY + topArc);

            _rightWall.Point = new Point(xRightWall, Math.Max(topY + topArc, bottomY - botR));

            _botRightCorner.Point1 = new Point(xRightWall, bottomY - (1.0 - k) * botR);
            _botRightCorner.Point2 = new Point(xRightWall - (1.0 - k) * botR, bottomY);
            _botRightCorner.Point3 = new Point(xRightWall - botR, bottomY);

            _bottomFloor.Point = new Point(xLeftWall + botR, bottomY);

            _botLeftCorner.Point1 = new Point(xLeftWall + (1.0 - k) * botR, bottomY);
            _botLeftCorner.Point2 = new Point(xLeftWall, bottomY - (1.0 - k) * botR);
            _botLeftCorner.Point3 = new Point(xLeftWall, bottomY - botR);

            _leftWall.Point = new Point(xLeftWall, topY + topArc);

            _topLeftEar.Point1 = new Point(xLeftWall, topY + (1.0 - k) * topArc);
            _topLeftEar.Point2 = new Point(xLeftTip + k * earSpan, topY);
            _topLeftEar.Point3 = new Point(xLeftTip, topY);
        }
    }
}
