using Robust.Client.Graphics;

namespace Content.Client.CMU14.Xenonids.Queen;

public sealed partial class CMUQueenReclamationPulseVisualSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(new CMUQueenReclamationPulseOverlay());
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<CMUQueenReclamationPulseOverlay>();
    }
}
