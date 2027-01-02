using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.Client.Overlays;

public sealed partial class NightVisionOverlay
{
    private bool _cmuNeedsTexture;

    // Clyde calls BeforeDraw immediately before deciding whether to flush and
    // copy the entire framebuffer. Only the world-space shader samples it.
    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        _cmuNeedsTexture = args.Space == OverlaySpace.WorldSpace;
        return true;
    }
}
