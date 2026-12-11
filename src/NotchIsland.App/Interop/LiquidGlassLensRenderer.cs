using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.UI;

namespace NotchIsland.App.Interop;

/// <summary>
/// Renders a borderless iOS 26 / Glisse-inspired optical Liquid Glass surface sheen using Win2D GPU drawing:
/// soft curved top glass meniscus depth without outer perimeter strokes or hairline borders.
/// </summary>
public sealed class LiquidGlassLensRenderer : IDisposable
{
    private CanvasDevice? _device;
    private CanvasImageSource? _imageSource;

    private float _lastW = -1f;
    private float _lastH = -1f;
    private float _lastR = -1f;
    private float _lastEarDip = -1f;
    private float _lastDpi = -1f;
    private bool _lastIsNotch;
    private Color? _lastMediaAccent;
    private bool _disposed;

    public void UpdateSurface(
        Image targetImage,
        float widthDip,
        float heightDip,
        float radiusDip,
        bool isNotch,
        float dpi,
        Color? mediaAccent = null,
        float earDip = 0f)
    {
        if (_disposed)
        {
            return;
        }

        var safeW = MathF.Max(4f, widthDip);
        var safeH = MathF.Max(4f, heightDip);
        var safeR = Math.Clamp(radiusDip, 1f, MathF.Min(safeW, safeH) * 0.5f);
        var safeEar = isNotch ? MathF.Max(2f, earDip > 0f ? earDip : (float)NotchShapeGeometry.DefaultEarDip) : 0f;
        var safeDpi = dpi > 24f ? dpi : 96f;

        var sizeChanged =
            _imageSource is null ||
            MathF.Abs(_lastW - safeW) >= 0.75f ||
            MathF.Abs(_lastH - safeH) >= 0.75f ||
            MathF.Abs(_lastDpi - safeDpi) >= 0.5f;

        var styleChanged =
            sizeChanged ||
            MathF.Abs(_lastR - safeR) >= 0.35f ||
            MathF.Abs(_lastEarDip - safeEar) >= 0.35f ||
            _lastIsNotch != isNotch ||
            _lastMediaAccent != mediaAccent;

        if (!styleChanged)
        {
            return;
        }

        try
        {
            _device ??= CanvasDevice.GetSharedDevice();
            if (_device.IsDeviceLost())
            {
                _device = CanvasDevice.GetSharedDevice();
                sizeChanged = true;
            }

            if (sizeChanged)
            {
                var nextSource = new CanvasImageSource(_device, safeW, safeH, safeDpi);
                RenderLayers(nextSource, _device, safeW, safeH, safeR, safeEar, isNotch, mediaAccent);
                targetImage.Source = nextSource;
                _imageSource = nextSource;
            }
            else if (_imageSource is not null)
            {
                RenderLayers(_imageSource, _device, safeW, safeH, safeR, safeEar, isNotch, mediaAccent);
            }

            _lastW = safeW;
            _lastH = safeH;
            _lastR = safeR;
            _lastEarDip = safeEar;
            _lastDpi = safeDpi;
            _lastIsNotch = isNotch;
            _lastMediaAccent = mediaAccent;
        }
        catch
        {
            _device = null;
        }
    }

    private static void RenderLayers(
        CanvasImageSource source,
        CanvasDevice device,
        float w,
        float h,
        float r,
        float earDip,
        bool isNotch,
        Color? mediaAccent)
    {
        var isCompact = h <= 64f;

        using var clipGeom = CreateClipGeometry(device, w, h, r, earDip, isNotch);
        using var ds = source.CreateDrawingSession(Colors.Transparent);

        using (ds.CreateLayer(1.0f, clipGeom))
        {
            // Soft interior convex glass depth without any outer stroke, bevel, prism, or 1px white rim.
            var domeBottom = MathF.Min(h, isCompact ? h * 0.60f : MathF.Min(92f, h * 0.38f));
            var washColor = mediaAccent.HasValue
                ? Color.FromArgb((byte)(isNotch ? 14 : 20), mediaAccent.Value.R, mediaAccent.Value.G, mediaAccent.Value.B)
                : Color.FromArgb((byte)(isNotch ? 12 : 18), 210, 232, 255);
            using var domeBrush = new CanvasLinearGradientBrush(device, new[]
            {
                new CanvasGradientStop { Position = 0.0f, Color = Color.FromArgb(0, washColor.R, washColor.G, washColor.B) },
                new CanvasGradientStop { Position = 0.22f, Color = washColor },
                new CanvasGradientStop { Position = 1.0f, Color = Color.FromArgb(0, washColor.R, washColor.G, washColor.B) }
            })
            {
                StartPoint = new Vector2(0f, 0f),
                EndPoint = new Vector2(0f, domeBottom)
            };
            ds.FillRectangle(new Rect(0, 0, w, domeBottom), domeBrush);
        }
    }

    private static CanvasGeometry CreateClipGeometry(
        CanvasDevice device,
        float w,
        float h,
        float r,
        float earDip,
        bool isNotch)
    {
        if (!isNotch)
        {
            return CanvasGeometry.CreateRoundedRectangle(device, 0f, 0f, w, h, r, r);
        }

        return NotchShapeGeometry.CreateFillGeometry(device, w, h, earDip, r);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _imageSource = null;
        _device = null;
    }
}
