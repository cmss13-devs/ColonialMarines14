using Content.Shared.CCVar;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Audio;

/// <summary>
/// Admissions for content-owned transient audio. Rejected requests never create
/// audio entities and cannot release another sound's concurrency slot on deletion.
/// </summary>
public abstract partial class CMUSharedAudioBudgetSystem : EntitySystem
{
    [Dependency] protected SharedAudioSystem Audio = default!;
    [Dependency] protected IConfigurationManager Configuration = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly Dictionary<(ICommonSession Listener, string File), List<Component>> _active = new();
    private readonly List<(ICommonSession Listener, string File)> _empty = new();
    private readonly List<ICommonSession> _overLimit = new();
    private TimeSpan _nextCleanup;

    // Random variants of a casing clink compete for the same listener slots.
    private const string Casings = "/Audio/Weapons/Guns/Casings/";
    private static string BudgetKey(string file) =>
        file.StartsWith(Casings, StringComparison.Ordinal) ? Casings : file;

    public virtual (EntityUid Entity, AudioComponent Component)? PlayPredicted(
        SoundSpecifier? sound, EntityUid source, EntityUid? user, AudioParams? parameters = null)
    {
        return Audio.PlayPredicted(sound, source, user, parameters);
    }

    /// <summary>Restrict a caller-owned playback filter in place. Never retain it after playback.</summary>
    public Filter LimitAudience(ResolvedSoundSpecifier sound, Filter audience, AudioParams parameters)
    {
        if (parameters.Loop || Audio.GetAudioPath(sound) is not { } file)
            return audience;

        var limit = Math.Max(0, Configuration.GetCVar(CCVars.CMUTransientAudioPerFile));
        var key = BudgetKey(file);
        _overLimit.Clear();
        foreach (var listener in audience.Recipients)
        {
            var count = 0;
            if (_active.TryGetValue((listener, key), out var playing))
            {
                playing.RemoveAll(static audio => audio.Deleted);
                count = playing.Count;
            }
            if (count >= limit)
                _overLimit.Add(listener);
        }

        // Do not mutate the set during enumeration. A typical sound has
        // no rejections and requires no second hash set of the entire audience.
        foreach (var listener in _overLimit)
            audience.RemovePlayer(listener);
        _overLimit.Clear();
        return audience;
    }

    public void Track(AudioComponent audio, Filter audience)
    {
        if (audio.Params.Loop)
            return;

        Track(audio, audio.FileName, audience);
    }

    // A shared cross-deck one-shot expires with its server component just
    // like a regular AudioComponent. Each listener still uses one slot.
    public void Track(Component lifetime, string fileName, Filter audience)
    {
        var file = BudgetKey(fileName);
        foreach (var listener in audience.Recipients)
        {
            var key = (listener, file);
            if (!_active.TryGetValue(key, out var playing))
                _active.Add(key, playing = new());
            playing.Add(lifetime);
        }
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCleanup)
            return;
        _nextCleanup = _timing.CurTime + TimeSpan.FromSeconds(1);
        _empty.Clear();
        foreach (var (key, playing) in _active)
        {
            playing.RemoveAll(static audio => audio.Deleted);
            if (playing.Count == 0)
                _empty.Add(key);
        }
        foreach (var key in _empty)
            _active.Remove(key);
        _empty.Clear();
    }

    public override void Shutdown()
    {
        _active.Clear();
        _empty.Clear();
        base.Shutdown();
    }
}
