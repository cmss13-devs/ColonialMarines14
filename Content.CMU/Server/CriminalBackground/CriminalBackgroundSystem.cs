using Content.Shared.CMU14.CriminalBackground;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.CriminalBackground;

/// <summary>
/// Applies criminal background starting items to a spawned character entity.
/// Should be called after the entity is spawned and before the player takes control.
/// </summary>
public sealed partial class CriminalBackgroundSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototypeManager = default!;

    /// <summary>
    /// Apply criminal background starting items based on the character profile's selection.
    /// Only one criminal background may be selected; null means none.
    /// </summary>
    public void ApplyCriminalBackground(EntityUid mob, HumanoidCharacterProfile profile, JobPrototype? job = null)
    {
        if (profile.CriminalBackground == null)
            return;

        if (!_prototypeManager.TryIndex<CriminalBackgroundPrototype>(profile.CriminalBackground.Value, out var background))
            return;

        foreach (var itemProto in background.StartingItems)
        {
            Spawn(itemProto, Transform(mob).Coordinates);
        }
    }
}
