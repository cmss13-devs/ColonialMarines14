using Content.Shared._RMC14.Marines.Roles.Ranks;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Roles.Ranks;

/// <summary>
///     Restricts this entity's user interfaces to users carrying an ID card issued with one of
///     <see cref="AllowedRanks"/>. The rank goes with the card, so whoever carries it gets its access.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMURankLockSystem))]
public sealed partial class CMURankLockComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public HashSet<ProtoId<RankPrototype>> AllowedRanks = new();

    [DataField]
    public LocId DeniedPopup = "cmu-rank-lock-denied";
}
