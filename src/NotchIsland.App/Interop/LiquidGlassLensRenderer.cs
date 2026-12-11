using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.UI;

namespace NotchIsland.App.Interop;

/// <summary>
/// Renders an iOS 26 / Glisse-inspired optical Liquid Glass lens overlay using Win2D GPU drawing:
/// curved top glass meniscus catchlight, soft blurred Fresnel bezel glow, chromatic prism dispersion,
/// and a crisp directional specular hairline rim clipped cleanly to the pill or notch silhouette.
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
        using var notchBevelGeom = isNotch ? NotchShapeGeometry.CreateOpenOutlineGeometry(device, w, h, earDip, r, inset: 0f, topTipDrop: 0f) : null;
        using var notchContrastGeom = isNotch ? NotchShapeGeometry.CreateOpenOutlineGeometry(device, w, h, earDip, r, inset: 0.75f, topTipDrop: 0f) : null;
        using var notchRimGeom = isNotch ? NotchShapeGeometry.CreateOpenOutlineGeometry(device, w, h, earDip, r, inset: 0.68f, topTipDrop: 0f) : null;
        using var smoothStrokeStyle = new CanvasStrokeStyle
        {
            StartCap = CanvasCapStyle.Round,
            EndCap = CanvasCapStyle.Round,
            LineJoin = CanvasLineJoin.Round
        };
        using var ds = source.CreateDrawingSession(Colors.Transparent);

        using (ds.CreateLayer(1.0f, clipGeom))
        {
            // 1. Convex top meniscus dome reflection (kept lighter in Notch mode so top flush join melts cleanly)
            var domeBottom = MathF.Min(h, isCompact ? h * 0.52f : MathF.Min(82f, h * 0.32f));
            using (var domeBrush = new CanvasLinearGradientBrush(device, new[]
            {
                new CanvasGradientStop { Position = 0.0f, Color = Color.FromArgb((byte)(isNotch ? 24 : 46), 255, 255, 255) },
                new CanvasGradientStop { Position = 0.28f, Color = Color.FromArgb((byte)(isNotch ? 8 : 14), 226, 240, 255) },
                new CanvasGradientStop { Position = 1.0f, Color = Color.FromArgb(0, 255, 255, 255) }
            })
            {
                StartPoint = new Vector2(0f, 0f),
                EndPoint = new Vector2(0f, domeBottom)
            })
            {
                ds.FillRectangle(new Rect(0, 0, w, domeBottom), domeBrush);
            }

            // 2. Soft inner Fresnel bezel glow (blurred inward along glass curvature, directional Apple -135/45 light)
            var echoColor = mediaAccent.HasValue
                ? Color.FromArgb(52, mediaAccent.Value.R, mediaAccent.Value.G, mediaAccent.Value.B)
                : Color.FromArgb(46, 236, 198, 255);

            using (var bevelCmd = new CanvasCommandList(device))
            {
                using (var bds = bevelCmd.CreateDrawingSession())
                using (var bevelBrush = new CanvasLinearGradientBrush(device, new[]
                {
                    new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb(132, 255, 255, 255) },
                    new CanvasGradientStop { Position = 0.22f, Color = Color.FromArgb(62, 146, 218, 255) },
                    new CanvasGradientStop { Position = 0.50f, Color = Color.FromArgb(18, 255, 255, 255) },
                    new CanvasGradientStop { Position = 0.80f, Color = echoColor },
                    new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(92, 255, 255, 255) }
                })
                {
                    StartPoint = new Vector2(0f, 0f),
                    EndPoint = new Vector2(w, h)
                })
                {
                    var strokeW = isCompact ? 6.0f : 9.5f;
                    if (notchBevelGeom is not null)
                    {
                        bds.DrawGeometry(notchBevelGeom, bevelBrush, strokeW, smoothStrokeStyle);
                    }
                    else
                    {
                        bds.DrawRoundedRectangle(0f, 0f, w, h, r, r, bevelBrush, strokeW);
                    }
                }

                using var bevelBlur = new GaussianBlurEffect
                {
                    Source = bevelCmd,
                    BlurAmount = isCompact ? 2.2f : 3.6f,
                    BorderMode = EffectBorderMode.Soft
                };
                ds.DrawImage(bevelBlur);
            }

            // 3. Subtle chromatic prism dispersion along curved leading/trailing edges
            using (var prismCmd = new CanvasCommandList(device))
            {
                using (var pds = prismCmd.CreateDrawingSession())
                {
                    using (var cyanBrush = new CanvasLinearGradientBrush(device, new[]
                    {
                        new CanvasGradientStop { Position = 0.0f, Color = Color.FromArgb(88, 125, 211, 252) },
                        new CanvasGradientStop { Position = 0.45f, Color = Color.FromArgb(0, 125, 211, 252) },
                        new CanvasGradientStop { Position = 1.0f, Color = Color.FromArgb(0, 125, 211, 252) }
                    })
                    {
                        StartPoint = new Vector2(0f, 0f),
                        EndPoint = new Vector2(w, h)
                    })
                    {
                        if (notchBevelGeom is not null)
                        {
                            pds.DrawGeometry(notchBevelGeom, cyanBrush, 2.2f, smoothStrokeStyle);
                        }
                        else
                        {
                            pds.DrawRoundedRectangle(0.8f, 0.8f, MathF.Max(2f, w - 1.6f), MathF.Max(2f, h - 1.6f), r, r, cyanBrush, 2.0f);
                        }
                    }

                    var trailColor = mediaAccent ?? Color.FromArgb(255, 232, 180, 255);
                    using (var roseBrush = new CanvasLinearGradientBrush(device, new[]
                    {
                        new CanvasGradientStop { Position = 0.0f, Color = Color.FromArgb(0, trailColor.R, trailColor.G, trailColor.B) },
                        new CanvasGradientStop { Position = 0.58f, Color = Color.FromArgb(0, trailColor.R, trailColor.G, trailColor.B) },
                        new CanvasGradientStop { Position = 1.0f, Color = Color.FromArgb(72, trailColor.R, trailColor.G, trailColor.B) }
                    })
                    {
                        StartPoint = new Vector2(0f, 0f),
                        EndPoint = new Vector2(w, h)
                    })
                    {
                        if (notchBevelGeom is not null)
                        {
                            pds.DrawGeometry(notchBevelGeom, roseBrush, 2.2f, smoothStrokeStyle);
                        }
                        else
                        {
                            pds.DrawRoundedRectangle(0.8f, 0.8f, MathF.Max(2f, w - 1.6f), MathF.Max(2f, h - 1.6f), r, r, roseBrush, 2.0f);
                        }
                    }
                }

                using var prismBlur = new GaussianBlurEffect
                {
                    Source = prismCmd,
                    BlurAmount = 1.15f,
                    BorderMode = EffectBorderMode.Soft
                };
                ds.DrawImage(prismBlur);
            }

            // 4. Outer subtle dark contrast hairline so specular rim stays crisp on bright white windows
            if (notchContrastGeom is not null)
            {
                ds.DrawGeometry(notchContrastGeom, Color.FromArgb(20, 0, 0, 0), 0.85f, smoothStrokeStyle);
            }
            else
            {
                ds.DrawRoundedRectangle(
                    0.25f,
                    0.25f,
                    MathF.Max(1f, w - 0.5f),
                    MathF.Max(1f, h - 0.5f),
                    r,
                    r,
                    Color.FromArgb(72, 0, 0, 0),
                    0.85f);
            }

            // 5. Razor-sharp physical specular catchlight rim
            using var rimBrush = new CanvasLinearGradientBrush(device, new[]
            {
                new CanvasGradientStop { Position = 0.00f, Color = Color.FromArgb(236, 255, 255, 255) },
                new CanvasGradientStop { Position = 0.18f, Color = Color.FromArgb((byte)(isNotch ? 152 : 128), 212, 240, 255) },
                new CanvasGradientStop { Position = 0.48f, Color = Color.FromArgb((byte)(isNotch ? 82 : 34), 255, 255, 255) },
                new CanvasGradientStop { Position = 0.78f, Color = Color.FromArgb((byte)(isNotch ? 118 : 92), 238, 218, 255) },
                new CanvasGradientStop { Position = 1.00f, Color = Color.FromArgb(196, 255, 255, 255) }
            })
            {
                StartPoint = new Vector2(0f, 0f),
                EndPoint = new Vector2(w, h)
            };

            if (notchRimGeom is not null)
            {
                ds.DrawGeometry(notchRimGeom, rimBrush, 1.05f, smoothStrokeStyle);
            }
            else
            {
                ds.DrawRoundedRectangle(
                    0.6f,
                    0.6f,
                    MathF.Max(1f, w - 1.2f),
                    MathF.Max(1f, h - 1.2f),
                    MathF.Max(1f, r - 0.5f),
                    MathF.Max(1f, r - 0.5f),
                    rimBrush,
                    1.05f);
            }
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
