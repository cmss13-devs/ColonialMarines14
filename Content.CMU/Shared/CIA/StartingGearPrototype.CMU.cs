using Robust.Shared.Prototypes;

namespace Content.Shared.Roles;

public sealed partial class StartingGearPrototype
{
    // Each weight applies to a group. Variants within the chosen group are equally likely.
    [DataField]
    public Dictionary<int, List<ProtoId<StartingGearPrototype>>>? CmuGearGroups;

    [DataField]
    public Dictionary<string, List<EntProtoId>>? CmuEquipmentChoices;

    [DataField]
    public List<EntProtoId>? CmuHandChoices;

    [DataField]
    public EntProtoId? CmuSpareAmmo;
}

// A ghost spawner can select another uniform without creating a second job or tracker.
[RegisterComponent]
public sealed partial class CMUGearVariantComponent : Component
{
    [DataField(required: true)] public ProtoId<StartingGearPrototype> BaseGear;
    [DataField(required: true)] public ProtoId<StartingGearPrototype> Variant;
}
