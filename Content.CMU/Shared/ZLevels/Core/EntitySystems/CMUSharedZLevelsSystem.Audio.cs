using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;

namespace Content.Shared.CMU14.ZLevels.Core.EntitySystems;

public abstract partial class CMUSharedZLevelsSystem
{
    public virtual bool PlayPredictedThroughOpenings(SoundSpecifier? sound, EntityUid source,
        EntityUid? user, AudioParams? audioParams = null, int maxDepth = int.MaxValue)
    {
        return false;
    }

    /// <summary>
    /// Projects an ordnance or acid-runner warning onto every other level of
    /// its z-network at the same spot, through roofs and floors, for listeners within its range there. The
    /// original is no longer projected through openings, so nobody hears it twice. Server only.
    /// </summary>
    public virtual void ProjectOrdnanceAudioAcrossZ((EntityUid Entity, AudioComponent Component)? played)
    {
    }
}
