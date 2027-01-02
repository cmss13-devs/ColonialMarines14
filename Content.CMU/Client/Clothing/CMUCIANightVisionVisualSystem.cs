using Content.Shared._RMC14.Clothing;
using Content.Shared.Clothing;
using Content.Shared.CMU14.CIA;
using Content.Shared.Item;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;

namespace Content.Client.CMU14.Clothing;

/// <summary>Show a dim reflection at the eye in profile only. The front and rear RSI frames are clear.</summary>
public sealed partial class CMUCIANightVisionVisualSystem : EntitySystem
{
    private const string Optics = "CMU14/Clothing/CIA/binocular_nvg.rsi";
    [Dependency] private SharedItemSystem _items = default!;
    [Dependency] private ItemToggleSystem _toggle = default!;

    public override void Initialize()
    {
        base.Initialize();
        // HelmetAccessoriesSystem already owns this event on HelmetAccessoryHolderComponent.
        SubscribeLocalEvent<StorageComponent, GetEquipmentVisualsEvent>(OnVisuals,
            after: [typeof(HelmetAccessoriesSystem)]);
    }

    // Remote toggles and a depleted battery arrive via component state without a local ItemToggledEvent.
    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<CMUCIABinocularComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var optics, out var xform))
        {
            var down = _toggle.IsActivated(uid);
            if (optics.RenderedDown == down && optics.RenderedParent == xform.ParentUid)
                continue;
            optics.RenderedDown = down;
            optics.RenderedParent = xform.ParentUid;
            if (HasComp<HelmetAccessoryHolderComponent>(xform.ParentUid))
                _items.VisualsChanged(xform.ParentUid);
        }
    }

    private void OnVisuals(Entity<StorageComponent> ent, ref GetEquipmentVisualsEvent args)
    {
        if (args.Slot != "head" || !HasComp<HelmetAccessoryHolderComponent>(ent.Owner))
            return;

        // Toggling, removing the optic and losing power all rebuild these layers.
        for (var i = 0; i < args.Layers.Count; i++)
        {
            var (key, layer) = args.Layers[i];
            if (layer.RsiPath != Optics || layer.State != "helmet-down" || layer.Visible == false)
                continue;

            args.Layers.Add((key + "-cia-eye-glow", new PrototypeLayerData
            {
                RsiPath = Optics,
                State = "eye-glow",
                Shader = "unshaded",
                Offset = layer.Offset,
                Visible = true,
            }));
            return;
        }
    }
}
