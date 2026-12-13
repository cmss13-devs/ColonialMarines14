using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Medical.Injuries.Wounds;

/// <summary>
///     While present, the wound layer skips the part's internal-bleed tick
///     and the part builds up <see cref="CMUIschemiaComponent"/>. Removing it
///     lets the ischemia, and any necrosis with it, wear off slowly.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class CMUTourniquetComponent : Component
{
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan AppliedAt;

    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan NecrosisAt;

    [DataField, AutoPausedField]
    public TimeSpan NextUpdate;

    [DataField, AutoNetworkedField]
    public EntProtoId? RefundOnRemove;
}
