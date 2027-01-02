using Content.Shared.CMU14.CIA;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.CIA;

public sealed partial class CMUCIABugVisualSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprites = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUCIABugComponent, AfterAutoHandleStateEvent>(OnDisguise);
        SubscribeLocalEvent<CMUCIAPlateComponent, AfterAutoHandleStateEvent>(OnPlate);
    }

    private void OnPlate(Entity<CMUCIAPlateComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            _sprites.LayerSetRsiState((ent, sprite), 0, ent.Comp.Durability switch
            {
                <= 0 => "broken",
                <= 50 => "damaged",
                _ => "icon",
            });
    }

    private void OnDisguise(Entity<CMUCIABugComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        var id = ent.Comp.Disguise ?? new EntProtoId("CMUListeningBugWeYu");
        if (ProtoMan.TryIndex(id, out var proto) && TryComp<SpriteComponent>(ent, out var sprite))
            _sprites.LayerSetTexture((ent, sprite), 0, _sprites.Frame0(proto));
    }
}
