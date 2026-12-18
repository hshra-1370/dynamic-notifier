using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Windows.UI;
using WinComp = Windows.UI.Composition;
using WinUIEx;

namespace NotchIsland.App.Interop;

/// <summary>
/// Custom WinUIEx TransparentTintBackdrop subclass rendering an iOS 26 Liquid Glass desktop backdrop
/// via Windows.UI.Composition HostBackdropBrush + Win2D CompositionEffectFactory (dynamic Gaussian
/// blur, vibrancy saturation boost, optical luminance lift, and translucent glass tint) masked to an
/// anti-aliased rounded pill/notch geometry, with automatic fallback to DesktopAcrylicController.
/// </summary>
public sealed class AlwaysActiveAcrylicBackdrop : TransparentTintBackdrop
{
    public AlwaysActiveAcrylicBackdrop()
        : base(Color.FromArgb(0, 0, 0, 0))
    {
    }

    private DesktopAcrylicController? _controller;
    private SystemBackdropConfiguration? _configuration;
    private ICompositionSupportsSystemBackdrop? _connectedTarget;
    private BackdropCaptureProxy? _captureProxy;
    private bool _isGlassEnabled = true;

    private WinComp.Compositor? _sysCompositor;
    private WinComp.CompositionColorBrush? _transparentBrush;
    private WinComp.CompositionBrush? _lastSourceBrush;
    private WinComp.CompositionBackdropBrush? _hostBackdropBrush;
    private WinComp.CompositionEffectFactory? _glassEffectFactory;
    private WinComp.CompositionEffectBrush? _glassEffectBrush;
    private WinComp.CompositionEffectFactory? _retiredEffectFactory;
    private WinComp.CompositionEffectBrush? _retiredEffectBrush;

    private WinComp.CompositionRoundedRectangleGeometry? _maskGeometry;
    private WinComp.CompositionSpriteShape? _pillMaskShape;
    private WinComp.CompositionPathGeometry? _maskPathGeometry;
    private WinComp.CompositionSpriteShape? _pathMaskShape;
    private CanvasDevice? _maskCanvasDevice;
    private CanvasGeometry? _activeMaskCanvasGeom;
    private CanvasGeometry? _retiredMaskCanvasGeom;
    private WinComp.CompositionColorBrush? _maskFillBrush;
    private WinComp.ShapeVisual? _maskVisual;
    private WinComp.CompositionVisualSurface? _maskSurface;
    private WinComp.CompositionSurfaceBrush? _maskSurfaceBrush;
    private WinComp.CompositionMaskBrush? _maskBrush;

    private float _surfaceWidthPx = 252f;
    private float _surfaceHeightPx = 36f;
    private float _surfaceCapacityWidthPx;
    private float _surfaceCapacityHeightPx;
    private float _pillWidthPx = 252f;
    private float _pillHeightPx = 36f;
    private float _pillTopPx;
    private float _radiusPx = 18f;
    private float _earDipPx;
    private bool _isNotch;
    private float _blurStrength = 0.40f;
    private float _saturationBoost = 1.68f;
    private float _backdropLuminanceScale = 0.52f;
    private Color _glassOverlayColor = Color.FromArgb(96, 14, 18, 28);
    private float _appliedBlurPx = float.NaN;
    private float _appliedSaturation = float.NaN;
    private float _appliedGain = float.NaN;
    private Color _appliedOverlayColor;

    public Color AcrylicTintColor { get; set; } = Color.FromArgb(255, 224, 238, 255);
    public float TintOpacity { get; set; } = 0.14f;
    public float LuminosityOpacity { get; set; } = 0.12f;
    public Color FallbackColor { get; set; } = Color.FromArgb(185, 20, 24, 34);
    public bool IsMaskActive { get; private set; }
    public bool IsLiquidGlassShaderActive { get; private set; }
    public string? LastMaskError { get; private set; }
    public string? LastTintUpdateError { get; private set; }
    internal uint EffectRebuildCount { get; private set; }
    internal Vector2 MaskVisualSize => _maskVisual?.Size ?? Vector2.Zero;
    internal Vector2 MaskSurfaceSourceSize => _maskSurface?.SourceSize ?? Vector2.Zero;

    public void SetGlassEnabled(bool enabled)
    {
        if (_isGlassEnabled == enabled)
        {
            return;
        }

        _isGlassEnabled = enabled;
        if (_isGlassEnabled)
        {
            EnsureAcrylicController();
            if (_sysCompositor is not null)
            {
                try
                {
                    EnsureMaskResources(_sysCompositor);
                }
                catch (Exception ex)
                {
                    LastMaskError = ex.ToString();
                }
            }
            ApplyMaskOrTransparentToTarget();
        }
        else
        {
            DisposeAcrylicController();
            ApplyMaskOrTransparentToTarget();
            DisposeMaskResources(keepTransparentBrush: true);
        }
    }

    public void UpdateTint(
        Color tintColor,
        float tintOpacity,
        float luminosityOpacity,
        float blurStrength,
        Color? glassOverlayColor = null,
        float saturationBoost = 1.68f,
        float backdropLuminanceScale = 0.52f)
    {
        var nextTintOpacity = Math.Clamp(tintOpacity, 0f, 1f);
        var nextLuminosity = Math.Clamp(luminosityOpacity, 0f, 1f);
        var controllerChanged =
            AcrylicTintColor != tintColor ||
            MathF.Abs(TintOpacity - nextTintOpacity) >= 0.002f ||
            MathF.Abs(LuminosityOpacity - nextLuminosity) >= 0.002f;

        AcrylicTintColor = tintColor;
        TintOpacity = nextTintOpacity;
        LuminosityOpacity = nextLuminosity;
        _blurStrength = Math.Clamp(blurStrength, 0f, 1f);
        _saturationBoost = Math.Clamp(saturationBoost, 1.0f, 2.2f);
        _backdropLuminanceScale = Math.Clamp(backdropLuminanceScale, 0.24f, 0.72f);
        _glassOverlayColor = glassOverlayColor ?? ComputeDefaultGlassOverlayColor(tintColor, TintOpacity);

        if (_controller is not null && controllerChanged && !IsLiquidGlassShaderActive)
        {
            _controller.TintColor = AcrylicTintColor;
            _controller.TintOpacity = TintOpacity;
            _controller.LuminosityOpacity = LuminosityOpacity;
            _controller.FallbackColor = FallbackColor;
        }

        if (_sysCompositor is not null && _isGlassEnabled)
        {
            RefreshLiquidGlassEffectBrush(_sysCompositor, forceRebuild: false);
        }
    }

    private static float ComputeBlurRadiusPx(float blurStrength) =>
        // Even at 0% blur (iOS Clear Liquid Glass), keep gentle optical diffusion so background highlights stay silky,
        // and scale up to 30px at 100% blur so underlying bright page text melts smoothly behind the glass.
        2.8f + Math.Clamp(blurStrength, 0f, 1f) * 27.2f;

    private static Color ComputeDefaultGlassOverlayColor(Color tintColor, float tintOpacity)
    {
        var alpha = (byte)Math.Clamp(Math.Round(12f + tintOpacity * 150f), 8, 175);
        return Color.FromArgb(alpha, tintColor.R, tintColor.G, tintColor.B);
    }

    public void UpdateMaskGeometry(float widthPx, float heightPx, float radiusPx, bool isNotch) =>
        UpdateMaskGeometry(widthPx, heightPx, widthPx, heightPx, radiusPx, isNotch, 0f, 0f);

    public void UpdateMaskGeometry(
        float surfaceWidthPx,
        float surfaceHeightPx,
        float pillWidthPx,
        float pillHeightPx,
        float radiusPx,
        bool isNotch,
        float pillTopPx = 0f,
        float earDipPx = 0f)
    {
        var previousTopPx = _pillTopPx;
        _pillTopPx = pillTopPx;
        var sw = Math.Max(1f, surfaceWidthPx);
        var sh = Math.Max(1f, surfaceHeightPx);
        var pw = Math.Clamp(pillWidthPx, 1f, sw);
        var ph = Math.Clamp(pillHeightPx, 1f, sh);
        var r = Math.Clamp(radiusPx, 1f, Math.Min(pw, ph) * 0.5f);
        var ear = isNotch ? Math.Max(2f, earDipPx) : 0f;

        if (Math.Abs(_surfaceWidthPx - sw) < 0.25f &&
            Math.Abs(_surfaceHeightPx - sh) < 0.25f &&
            Math.Abs(_pillWidthPx - pw) < 0.25f &&
            Math.Abs(_pillHeightPx - ph) < 0.25f &&
            Math.Abs(_radiusPx - r) < 0.15f &&
            Math.Abs(_earDipPx - ear) < 0.2f &&
            Math.Abs(previousTopPx - pillTopPx) < 0.25f &&
            _isNotch == isNotch)
        {
            return;
        }

        _surfaceWidthPx = sw;
        _surfaceHeightPx = sh;
        _pillWidthPx = pw;
        _pillHeightPx = ph;
        _radiusPx = r;
        _earDipPx = ear;
        _isNotch = isNotch;

        if (_isGlassEnabled)
        {
            ApplyGeometryToMask();
        }
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);

        if (!DesktopAcrylicController.IsSupported())
        {
            return;
        }

        _connectedTarget = connectedTarget;
        if (_isGlassEnabled)
        {
            EnsureAcrylicController();
        }
    }

    private void EnsureAcrylicController()
    {
        if (_connectedTarget is null || _controller is not null || !DesktopAcrylicController.IsSupported())
        {
            return;
        }

        _configuration = new SystemBackdropConfiguration
        {
            IsInputActive = true,
            Theme = SystemBackdropTheme.Dark
        };

        _controller = new DesktopAcrylicController
        {
            Kind = DesktopAcrylicKind.Thin,
            TintColor = AcrylicTintColor,
            TintOpacity = TintOpacity,
            LuminosityOpacity = LuminosityOpacity,
            FallbackColor = FallbackColor
        };

        _captureProxy = new BackdropCaptureProxy(OnCapturedBrushChanged);
        _controller.AddSystemBackdropTarget(_captureProxy);
        _controller.SetSystemBackdropConfiguration(_configuration);
    }

    private void DisposeAcrylicController()
    {
        if (_controller is not null && _captureProxy is not null)
        {
            _controller.RemoveSystemBackdropTarget(_captureProxy);
        }

        _controller?.Dispose();
        _controller = null;
        _configuration = null;
        _captureProxy = null;
        _lastSourceBrush = null;
    }

    private void EnsureMaskResources(WinComp.Compositor compositor)
    {
        if (ReferenceEquals(_sysCompositor, compositor) && _maskGeometry is not null)
        {
            return;
        }

        DisposeMaskResources();
        _sysCompositor = compositor;

        _transparentBrush = compositor.CreateColorBrush(Color.FromArgb(0, 0, 0, 0));

        _maskGeometry = compositor.CreateRoundedRectangleGeometry();
        _pillMaskShape = compositor.CreateSpriteShape(_maskGeometry);
        // Always keep the shape mask fully opaque; blur radius is controlled by the Win2D GaussianBlurEffect.
        _maskFillBrush = compositor.CreateColorBrush(Color.FromArgb(255, 255, 255, 255));
        _pillMaskShape.FillBrush = _maskFillBrush;

        _maskPathGeometry = compositor.CreatePathGeometry();
        _pathMaskShape = compositor.CreateSpriteShape(_maskPathGeometry);
        _pathMaskShape.FillBrush = _maskFillBrush;

        _maskVisual = compositor.CreateShapeVisual();
        _maskVisual.Shapes.Add(_pillMaskShape);

        _maskSurface = compositor.CreateVisualSurface();
        _maskSurface.SourceVisual = _maskVisual;

        _maskSurfaceBrush = compositor.CreateSurfaceBrush(_maskSurface);
        _maskSurfaceBrush.Stretch = WinComp.CompositionStretch.None;
        _maskSurfaceBrush.HorizontalAlignmentRatio = 0f;
        _maskSurfaceBrush.VerticalAlignmentRatio = 0f;

        _maskBrush = compositor.CreateMaskBrush();
        _maskBrush.Mask = _maskSurfaceBrush;

        TryCreateLiquidGlassEffectBrush(compositor);
        ApplyGeometryToMask();
    }

    private void TryCreateLiquidGlassEffectBrush(WinComp.Compositor compositor)
    {
        RefreshLiquidGlassEffectBrush(compositor, forceRebuild: true);
    }

    private void RefreshLiquidGlassEffectBrush(WinComp.Compositor compositor, bool forceRebuild)
    {
        var blurPx = ComputeBlurRadiusPx(_blurStrength);
        if (!forceRebuild &&
            _glassEffectBrush is not null &&
            IsLiquidGlassShaderActive &&
            !float.IsNaN(_appliedBlurPx) &&
            !float.IsNaN(_appliedSaturation) &&
            !float.IsNaN(_appliedGain))
        {
            var gainDelta = MathF.Abs(_appliedGain - _backdropLuminanceScale);
            if (gainDelta < 0.04f)
            {
                try
                {
                    if (MathF.Abs(_appliedBlurPx - blurPx) >= 0.05f)
                    {
                        _glassEffectBrush.Properties.InsertScalar("Blur.BlurAmount", blurPx);
                        _appliedBlurPx = blurPx;
                    }
                    if (MathF.Abs(_appliedSaturation - _saturationBoost) >= 0.005f)
                    {
                        _glassEffectBrush.Properties.InsertScalar("Sat.Saturation", _saturationBoost);
                        _appliedSaturation = _saturationBoost;
                    }
                    if (_appliedOverlayColor != _glassOverlayColor)
                    {
                        _glassEffectBrush.Properties.InsertColor("Tint.Color", _glassOverlayColor);
                        _appliedOverlayColor = _glassOverlayColor;
                    }
                    LastTintUpdateError = null;
                    return;
                }
                catch
                {
                    // Fall through to full rebuild if property update fails.
                }
            }
        }

        try
        {
            _hostBackdropBrush ??= compositor.CreateHostBackdropBrush();

            // iOS 26 Dark Liquid Glass optical pipeline:
            // HostBackdrop -> GaussianBlur -> Saturation boost -> Highlight compression (prevents white web pages from washing out white text)
            // -> SourceOver smoked obsidian glass tint.
            var blur = new GaussianBlurEffect
            {
                Name = "Blur",
                BlurAmount = blurPx,
                BorderMode = EffectBorderMode.Hard,
                Optimization = EffectOptimization.Balanced,
                Source = new WinComp.CompositionEffectSourceParameter("Backdrop")
            };

            var saturation = new SaturationEffect
            {
                Name = "Sat",
                Saturation = _saturationBoost,
                Source = blur
            };

            var scale = _backdropLuminanceScale;
            var gain = new ColorMatrixEffect
            {
                Name = "Gain",
                ColorMatrix = new Matrix5x4
                {
                    M11 = scale, M12 = 0f,    M13 = 0f,    M14 = 0f,
                    M21 = 0f,    M22 = scale, M23 = 0f,    M24 = 0f,
                    M31 = 0f,    M32 = 0f,    M33 = scale, M34 = 0f,
                    M41 = 0f,    M42 = 0f,    M43 = 0f,    M44 = 1.0f,
                    M51 = 0.008f, M52 = 0.010f, M53 = 0.014f, M54 = 0f
                },
                Source = saturation
            };

            var tintSource = new ColorSourceEffect
            {
                Name = "Tint",
                Color = _glassOverlayColor
            };

            var composite = new CompositeEffect
            {
                Mode = CanvasComposite.SourceOver
            };
            composite.Sources.Add(gain);
            composite.Sources.Add(tintSource);

            var nextFactory = compositor.CreateEffectFactory(
                composite,
                new[] { "Blur.BlurAmount", "Sat.Saturation", "Tint.Color" });
            var nextBrush = nextFactory.CreateBrush();
            nextBrush.SetSourceParameter("Backdrop", _hostBackdropBrush);

            var prevBrush = _glassEffectBrush;
            var prevFactory = _glassEffectFactory;
            _glassEffectFactory = nextFactory;
            _glassEffectBrush = nextBrush;

            if (_maskBrush is not null)
            {
                _maskBrush.Source = nextBrush;
            }

            // Defer disposal of the replaced brush/factory by one generation so DComp never touches a disposed resource mid-commit.
            _retiredEffectBrush?.Dispose();
            _retiredEffectFactory?.Dispose();
            _retiredEffectBrush = prevBrush;
            _retiredEffectFactory = prevFactory;

            _appliedBlurPx = blurPx;
            _appliedSaturation = _saturationBoost;
            _appliedGain = _backdropLuminanceScale;
            _appliedOverlayColor = _glassOverlayColor;
            EffectRebuildCount++;
            IsLiquidGlassShaderActive = true;
            LastMaskError = null;
            LastTintUpdateError = null;
        }
        catch (Exception ex)
        {
            if (forceRebuild || _glassEffectBrush is null)
            {
                DisposeGlassEffectResources();
                IsLiquidGlassShaderActive = false;
                LastMaskError = ex.ToString();
            }
            else
            {
                LastTintUpdateError = ex.ToString();
            }
        }
    }

    private void ApplyGeometryToMask()
    {
        if (_maskGeometry is null || _maskVisual is null || _maskSurface is null)
        {
            return;
        }

        // Keep CompositionVisualSurface SourceSize monotonic (and pre-sized) so expand/collapse
        // never reallocates the backing mask surface or triggers a 1-2 frame blank flash.
        var desiredCapW = MathF.Max(1600f, MathF.Ceiling(_surfaceWidthPx));
        var desiredCapH = MathF.Max(1600f, MathF.Ceiling(_surfaceHeightPx));
        if (_surfaceCapacityWidthPx < desiredCapW ||
            _surfaceCapacityHeightPx < desiredCapH ||
            _maskVisual.Size.X < desiredCapW ||
            _maskVisual.Size.Y < desiredCapH ||
            _maskSurface.SourceSize.X < desiredCapW ||
            _maskSurface.SourceSize.Y < desiredCapH)
        {
            _surfaceCapacityWidthPx = MathF.Max(_surfaceCapacityWidthPx, desiredCapW);
            _surfaceCapacityHeightPx = MathF.Max(_surfaceCapacityHeightPx, desiredCapH);
            var capSize = new Vector2(_surfaceCapacityWidthPx, _surfaceCapacityHeightPx);
            _maskVisual.Size = capSize;
            _maskSurface.SourceSize = capSize;
        }

        var safeW = MathF.Max(1f, _pillWidthPx);
        var safeH = MathF.Max(1f, _pillHeightPx);
        var safeR = Math.Clamp(_radiusPx, 1f, Math.Min(safeW, safeH) * 0.5f);
        var insetX = MathF.Max(0f, (_surfaceWidthPx - safeW) * 0.5f);

        if (_isNotch && _pathMaskShape is not null && _maskPathGeometry is not null)
        {
            try
            {
                if (_maskCanvasDevice is null || _maskCanvasDevice.IsDeviceLost())
                {
                    _maskCanvasDevice = CanvasDevice.GetSharedDevice();
                }

                var earPx = _earDipPx > 0f ? _earDipPx : (float)NotchShapeGeometry.DefaultEarDip;
                var nextGeom = NotchShapeGeometry.CreateFillGeometry(_maskCanvasDevice, safeW, safeH, earPx, safeR);
                _maskPathGeometry.Path = new WinComp.CompositionPath(nextGeom);
                _pathMaskShape.Offset = new Vector2(insetX, _pillTopPx);
                SetActiveMaskShape(_pathMaskShape);

                // Retain previous CanvasGeometry until next swap so DComp never reads a closed wrapper mid-commit.
                _retiredMaskCanvasGeom?.Dispose();
                _retiredMaskCanvasGeom = _activeMaskCanvasGeom;
                _activeMaskCanvasGeom = nextGeom;
                return;
            }
            catch (Exception ex)
            {
                _maskCanvasDevice = null;
                LastMaskError = ex.ToString();
            }
        }

        if (_pillMaskShape is not null)
        {
            SetActiveMaskShape(_pillMaskShape);
        }

        if (_isNotch)
        {
            _maskGeometry.Offset = new Vector2(insetX, _pillTopPx - safeR);
            _maskGeometry.Size = new Vector2(safeW, safeH + safeR);
        }
        else
        {
            _maskGeometry.Offset = new Vector2(insetX, _pillTopPx);
            _maskGeometry.Size = new Vector2(safeW, safeH);
        }

        _maskGeometry.CornerRadius = new Vector2(safeR, safeR);
    }

    private void SetActiveMaskShape(WinComp.CompositionSpriteShape targetShape)
    {
        if (_maskVisual is null)
        {
            return;
        }

        if (_maskVisual.Shapes.Count == 1 && ReferenceEquals(_maskVisual.Shapes[0], targetShape))
        {
            return;
        }

        _maskVisual.Shapes.Clear();
        _maskVisual.Shapes.Add(targetShape);
    }

    private void OnCapturedBrushChanged(WinComp.CompositionBrush? sourceBrush)
    {
        _lastSourceBrush = sourceBrush;
        if (_connectedTarget is null)
        {
            return;
        }

        if (sourceBrush is null)
        {
            if (!_isGlassEnabled)
            {
                if (_transparentBrush is not null)
                {
                    _connectedTarget.SystemBackdrop = _transparentBrush;
                }
                IsMaskActive = false;
            }
            else if (_maskBrush is not null && _glassEffectBrush is not null)
            {
                ApplyGeometryToMask();
                _maskBrush.Source = _glassEffectBrush;
                _connectedTarget.SystemBackdrop = _maskBrush;
                IsMaskActive = true;
            }
            else
            {
                if (_transparentBrush is not null)
                {
                    _connectedTarget.SystemBackdrop = _transparentBrush;
                }
                IsMaskActive = false;
            }
            return;
        }

        try
        {
            _sysCompositor = sourceBrush.Compositor;
            _transparentBrush ??= _sysCompositor.CreateColorBrush(Color.FromArgb(0, 0, 0, 0));
            if (_isGlassEnabled)
            {
                EnsureMaskResources(_sysCompositor);
            }
            ApplyMaskOrTransparentToTarget();
            return;
        }
        catch (Exception ex)
        {
            IsMaskActive = false;
            LastMaskError = ex.ToString();
        }

        if (_isGlassEnabled)
        {
            _connectedTarget.SystemBackdrop = sourceBrush;
        }
    }

    private void ApplyMaskOrTransparentToTarget()
    {
        if (_connectedTarget is null)
        {
            return;
        }

        if (!_isGlassEnabled)
        {
            if (_transparentBrush is not null)
            {
                _connectedTarget.SystemBackdrop = _transparentBrush;
            }
            IsMaskActive = false;
            return;
        }

        try
        {
            if (_maskBrush is not null && (_glassEffectBrush is not null || _lastSourceBrush is not null))
            {
                ApplyGeometryToMask();
                _maskBrush.Source = _glassEffectBrush ?? _lastSourceBrush!;
                _connectedTarget.SystemBackdrop = _maskBrush;
                IsMaskActive = true;
                return;
            }
        }
        catch (Exception ex)
        {
            IsMaskActive = false;
            LastMaskError = ex.ToString();
        }

        if (_lastSourceBrush is not null)
        {
            _connectedTarget.SystemBackdrop = _lastSourceBrush;
        }
    }

    private void DisposeGlassEffectResources()
    {
        _retiredEffectBrush?.Dispose();
        _retiredEffectBrush = null;
        _retiredEffectFactory?.Dispose();
        _retiredEffectFactory = null;
        _glassEffectBrush?.Dispose();
        _glassEffectBrush = null;
        _glassEffectFactory?.Dispose();
        _glassEffectFactory = null;
        _hostBackdropBrush?.Dispose();
        _hostBackdropBrush = null;
        _appliedBlurPx = float.NaN;
        _appliedSaturation = float.NaN;
        _appliedGain = float.NaN;
        IsLiquidGlassShaderActive = false;
    }

    private void DisposeMaskResources(bool keepTransparentBrush = false)
    {
        DisposeGlassEffectResources();
        if (!keepTransparentBrush)
        {
            _transparentBrush?.Dispose();
            _transparentBrush = null;
            _sysCompositor = null;
        }
        _maskBrush?.Dispose();
        _maskBrush = null;
        _maskSurfaceBrush?.Dispose();
        _maskSurfaceBrush = null;
        _maskSurface?.Dispose();
        _maskSurface = null;
        _maskVisual?.Dispose();
        _maskVisual = null;
        _pillMaskShape?.Dispose();
        _pillMaskShape = null;
        _pathMaskShape?.Dispose();
        _pathMaskShape = null;
        _maskPathGeometry?.Dispose();
        _maskPathGeometry = null;
        _maskGeometry?.Dispose();
        _maskGeometry = null;
        _retiredMaskCanvasGeom?.Dispose();
        _retiredMaskCanvasGeom = null;
        _activeMaskCanvasGeom?.Dispose();
        _activeMaskCanvasGeom = null;
        _maskCanvasDevice = null;
        _maskFillBrush?.Dispose();
        _maskFillBrush = null;
        _surfaceCapacityWidthPx = 0f;
        _surfaceCapacityHeightPx = 0f;
        _appliedOverlayColor = default;
        IsMaskActive = false;
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        DisposeAcrylicController();

        if (_connectedTarget is not null)
        {
            _connectedTarget.SystemBackdrop = null;
            _connectedTarget = null;
        }

        DisposeMaskResources();
        base.OnTargetDisconnected(disconnectedTarget);
    }

    private sealed class BackdropCaptureProxy(Action<WinComp.CompositionBrush?> onChanged) : ICompositionSupportsSystemBackdrop
    {
        private WinComp.CompositionBrush? _brush;

        public WinComp.CompositionBrush? SystemBackdrop
        {
            get => _brush;
            set
            {
                _brush = value;
                onChanged(value);
            }
        }
    }
}
