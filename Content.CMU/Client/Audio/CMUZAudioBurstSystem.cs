using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Map;

namespace Content.Client.CMU14.Audio;

/// <summary>
/// Materialize only the listener's selected exit. The server record owns the
/// lifetime, including early deletion. Stock AudioSystem handles playback,
/// offset, concurrency, occlusion and the initial frame's gain as usual.
/// </summary>
public sealed class CMUZAudioBurstSystem : EntitySystem
{
    public override void Initialize()
    {
        SubscribeLocalEvent<CMUZAudioBurstComponent, ComponentHandleState>(OnState);
        SubscribeLocalEvent<CMUZAudioBurstComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<CMUZAudioBurstComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnState(Entity<CMUZAudioBurstComponent> ent, ref ComponentHandleState args)
    {
        if (args.Current is not CMUZAudioBurstState state)
            return;

        ent.Comp.Playback = state;
        if (ent.Comp.Running)
            StartStreams(ent);
    }

    private void OnStartup(Entity<CMUZAudioBurstComponent> ent, ref ComponentStartup args)
    {
        StartStreams(ent);
    }

    private void StartStreams(Entity<CMUZAudioBurstComponent> ent)
    {
        // A complete state can be resent. Never restart a one-shot on resync.
        if (ent.Comp.Streams != null || ent.Comp.Playback is not { } state ||
            Transform(ent).MapUid is not { } map)
            return;

        ent.Comp.Streams = new(state.Exits.Length);
        foreach (var exit in state.Exits)
        {
            // Set the same fields a networked AudioComponent receives before
            // its startup event. PlayStatic would start immediately and roll
            // the server's pitch variation a second time.
            var uid = EntityManager.CreateEntityUninitialized("Audio", new EntityCoordinates(map, exit.Position));
            var audio = AddComp<AudioComponent>(uid);
            // The stock audio API has no constructor taking a server start
            // time. Only initialize this local, unstarted component here.
#pragma warning disable RA0002
            audio.FileName = state.File;
            audio.Params = exit.Parameters;
            audio.AudioStart = state.Start;
#pragma warning restore RA0002
            AddComp<CMUZAudioProjectionComponent>(uid).SourceRange = state.SourceRange;
            ent.Comp.Streams.Add(uid);
            EntityManager.InitializeAndStartEntity(uid);
        }
    }

    private void OnShutdown(Entity<CMUZAudioBurstComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Streams == null)
            return;

        foreach (var uid in ent.Comp.Streams)
        {
            if (!TerminatingOrDeleted(uid))
                QueueDel(uid);
        }
        ent.Comp.Streams = null;
    }
}
