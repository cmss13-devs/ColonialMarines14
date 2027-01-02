using Content.Client.Graphics;
using Content.Client.CMU14.Round.GunGame; // CMU14
using Robust.Shared.Configuration; // CMU14
using Robust.Client.Graphics;
using Robust.Shared; // CMU14
using Robust.Shared.Enums;

namespace Content.Client.Light;

/// <summary>
/// Handles an enlarged lighting target so content can use large blur radii.
/// </summary>
public sealed partial class BeforeLightTargetOverlay : Overlay
{
    public override OverlaySpace Space => OverlaySpace.BeforeLighting;

    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _cfg = default!; // CMU14

    private readonly OverlayResourceCache<CachedResources> _resources = new();

    public Box2Rotated EnlargedBounds;

    /// <summary>
    /// In metres
    /// </summary>
    private float _skirting = 2f;

    public const int ContentZIndex = -10;

    public BeforeLightTargetOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = ContentZIndex;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        // Code is weird but I don't think engine should be enlarging the lighting render target arbitrarily either, maybe via cvar?
        // The problem is the blur has no knowledge of pixels outside the viewport so with a large enough blur radius you get sampling issues.
        var size = args.Viewport.LightRenderTarget.Size + (int) (_skirting * EyeManager.PixelsPerMeter);
        EnlargedBounds = args.WorldBounds.Enlarged(_skirting / 2f);

        var res = _resources.GetForViewport(args.Viewport, static _ => new CachedResources());
        // CMU14: Gun Game replaces this intermediate before any point lights or FOV.
        res.SkipAmbient = args.Viewport.Eye is null ||
            OverlayManager.TryGetOverlay<CMUGunGameDaylight>(out var daylight) && daylight.ReplacesAmbient(args.Viewport);
        if (res.SkipAmbient)
            return;

        // This just exists to copy the lightrendertarget and write back to it.
        // CMU14: if (res.EnlargedLightTarget?.Size != size)
        var resized = res.EnlargedLightTarget?.Size != size;
        if (resized)
        {
            res.EnlargedLightTarget?.Dispose(); // CMU14
            res.EnlargedLightTarget = _clyde
                .CreateRenderTarget(size, new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb), name: "enlarged-light-copy");
        }

        // CMU14: defer the clear until the roof and emission inputs have been compared.
        // args.WorldHandle.RenderInRenderTarget(res.EnlargedLightTarget,
        //     () =>
        //     {
        //     }, _clyde.GetClearColor(args.MapUid));
        res.Frame.Begin(new(args.MapId, args.Viewport.Size, args.Viewport.RenderScale, args.Viewport.Eye!.Zoom,
            _cfg.GetCVar(CVars.LightBlurFactor), _clyde.GetClearColor(args.MapUid)), resized);
    }

    internal CachedResources GetCachedForViewport(IClydeViewport viewport)
    {
        return _resources.GetForViewport(viewport,
            static _ => throw new InvalidOperationException(
                "Expected BeforeLightTargetOverlay to have created its resources"));
    }

    protected override void DisposeBehavior()
    {
        _resources.Dispose();

        base.DisposeBehavior();
    }

    internal sealed class CachedResources : IDisposable
    {
        public IRenderTexture EnlargedLightTarget = default!;
        public readonly CMUAmbientLightFrame Frame = new(); // CMU14
        public readonly CMUTileGlowWindow Glow = new(); // CMU14
        public bool SkipAmbient; // CMU14

        public void Dispose()
        {
            EnlargedLightTarget?.Dispose();
        }
    }
}
