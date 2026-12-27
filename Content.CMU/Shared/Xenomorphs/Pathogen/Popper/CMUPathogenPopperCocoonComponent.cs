using Content.Shared.FixedPoint;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Popper;

[Serializable, NetSerializable]
public enum CMUPathogenPopperCocoonState : byte
{
    Growing,
    Grown,
    Hatched,
    Dead,
}

[Serializable, NetSerializable]
public enum CMUPathogenPopperCocoonVisuals : byte
{
    State,
}

[Serializable, NetSerializable]
public enum CMUPathogenPopperCocoonVisualLayers : byte
{
    Base,
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUPathogenPopperCocoonComponent : Component
{
    [DataField, AutoNetworkedField]
    public CMUPathogenPopperCocoonState State = CMUPathogenPopperCocoonState.Growing;

    [DataField]
    public TimeSpan GrowDuration = TimeSpan.FromSeconds(60);

    [DataField, AutoNetworkedField]
    public TimeSpan MatureAt;

    [DataField]
    public TimeSpan DecayDuration = TimeSpan.FromSeconds(30);

    [DataField]
    public TimeSpan? DecayAt;

    [DataField]
    public FixedPoint2 GrowingHealth = FixedPoint2.New(300);

    [DataField]
    public FixedPoint2 GrownHealth = FixedPoint2.New(500);

    [DataField]
    public FixedPoint2 HealAmount = FixedPoint2.New(5);

    [DataField]
    public TimeSpan HealInterval = TimeSpan.FromSeconds(2);

    [DataField]
    public TimeSpan NextHealAt;

    [DataField]
    public TimeSpan SlotSyncInterval = TimeSpan.FromSeconds(1);

    [DataField]
    public TimeSpan NextSlotSyncAt;

    [DataField]
    public int MaxPoppersPerHive = 8;

    [DataField]
    public TimeSpan GhostRoleCooldown = TimeSpan.FromMinutes(3);

    [DataField]
    public EntProtoId PopperPrototype = "CMU14XenoPopper";

    [DataField]
    public SoundSpecifier HatchSound = new SoundPathSpecifier("/Audio/_RMC14/Xeno/alien_resin_build2.ogg")
    {
        Params = AudioParams.Default.WithVolume(-4f),
    };
}
