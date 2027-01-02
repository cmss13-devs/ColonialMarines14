using System.Diagnostics;
using System.Numerics;
using System.Threading;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using GameTick = Robust.Shared.Timing.GameTick;

namespace Content.Client.CMU14.Audio;

public sealed partial class CMUAudioOcclusionSystem
{
    [Dependency] private SharedTransformSystem _transforms = default!;
    [Dependency] private SharedMapSystem _maps = default!;

    private EntityQuery<PhysicsComponent> _bodyQuery;
    // The main thread owns the dictionaries. Each stock worker processes a
    // distinct stream, and all workers join before the next ECS change.
    private readonly Dictionary<EntityUid, StreamState> _streams = new();
    private readonly Dictionary<string, int> _files = new(StringComparer.Ordinal);
    private readonly Stack<StreamState> _freeStreams = new();
    private int _refreshFiles;
    private int _mainThread;
    private int _pending;

    private readonly record struct Placement(Vector2 Position, Vector2 Delta, float Distance);
    private readonly record struct Spatial(Placement Placement, float Occlusion, Vector2? Velocity);
    private readonly record struct PendingSource(AudioComponent Audio, TransformComponent Transform,
        MapCoordinates Listener, Spatial? Spatial);

    private sealed class StreamState
    {
        public string File = string.Empty;
        public MetaDataComponent Metadata = default!;
        public GameTick Applied;
        public bool Valid;
        public bool RangeKnown;
        public bool Quiet;
        public bool Muted;
        public float Volume;
        public float Range;
        public float AdjustedRange;
        public float ZOffset;
        public Vector2 Position;
        public Vector2? Velocity;
        public long Batch;
        public long Begin;
        public long End;
        public StreamWork Work;
        public PendingSource? Pending;
    }

    private void InitStreams()
    {
        _mainThread = Environment.CurrentManagedThreadId;
        _bodyQuery = GetEntityQuery<PhysicsComponent>();
        // Stock AudioSystem owns startup, shutdown and auto-state handling.
        SubscribeLocalEvent<AudioComponent, ComponentInit>(OnStreamInit);
        SubscribeLocalEvent<AudioComponent, ComponentRemove>(OnStreamRemove);
        _audio.ProcessStreamOverride += ProcessStream;
    }

    private void ShutdownStreams()
    {
        _audio.ProcessStreamOverride -= ProcessStream;
        _streams.Clear();
        _freeStreams.Clear();
        _files.Clear();
    }

    internal int FileCount(string file) => _files.GetValueOrDefault(file);

    private void OnStreamInit(Entity<AudioComponent> ent, ref ComponentInit args)
    {
        var stream = _freeStreams.TryPop(out var cached) ? cached : new StreamState();
        stream.Metadata = MetaData(ent);
        stream.Applied = stream.Metadata.LastStateApplied;
        _streams.Add(ent.Owner, stream);
        SetFile(stream, ent.Comp.FileName);
    }

    private void RefreshFiles()
    {
        // Changing file on an existing entity is unusual. Workers only flag it.
        _refreshFiles = 0;
        foreach (var (uid, stream) in _streams)
        {
            if (TryComp<AudioComponent>(uid, out var audio) && stream.File != audio.FileName)
                SetFile(stream, audio.FileName);
        }
    }

    private void OnStreamRemove(Entity<AudioComponent> ent, ref ComponentRemove args)
    {
        if (!_streams.Remove(ent.Owner, out var stream))
            return;
        SetFile(stream, string.Empty);
        stream.Metadata = default!;
        if (_freeStreams.Count < 256)
            _freeStreams.Push(stream);
    }

    private void SetFile(StreamState stream, string file)
    {
        stream.Valid = stream.RangeKnown = stream.Quiet = stream.Muted = false;
        stream.Batch = -1;
        stream.Pending = null;
        if (stream.File == file)
            return;
        if (stream.File.Length != 0 && --_files[stream.File] == 0)
            _files.Remove(stream.File);
        if (file.Length != 0)
            _files[file] = FileCount(file) + 1;
        stream.File = file;
    }

    internal bool Quiet(EntityUid uid) => _streams.TryGetValue(uid, out var state) && state.Quiet;

    // Robust 297.0.6 AudioSystem.ProcessStream provides this single content
    // hook. Keep the stock start, map, grid, range, near-field, occlusion and
    // Doppler rules here. Never cache a ray result across audio updates.
    internal void ProcessStream(EntityUid uid, AudioComponent audio, TransformComponent transform,
        MapCoordinates listener)
    {
        _streams.TryGetValue(uid, out var stream);
        if (stream != null)
        {
            // A fresh network state can rewrite native gain and range even
            // when the replicated parameters compare equal to the old values.
            var applied = stream.Metadata.LastStateApplied;
            if (stream.Applied != applied)
            {
                stream.Applied = applied;
                stream.Valid = stream.RangeKnown = stream.Quiet = stream.Muted = false;
            }
            if (stream.File != audio.FileName)
                Interlocked.Exchange(ref _refreshFiles, 1);
        }
        // Immediate predicted sounds and the stock serial path (<= 4 sources)
        // must finish here, including calls between the two frame systems.
        if (!_processing || stream == null)
        {
            UpdateSource(stream, audio, transform, listener);
            return;
        }

        if (CaptureStreams)
            stream.Begin = Stopwatch.GetTimestamp();

        if (Environment.CurrentManagedThreadId == _mainThread)
        {
            stream.Work = UpdateSource(stream, audio, transform, listener);
        }
        else
        {
            // Keep the spatial work parallel, but never have a crowd of workers
            // entering the same OpenAL context. Each job owns one stream. The
            // engine joins them before FinishStreams submits this tick's mix.
            Spatial? spatial = null;
            if (!stream.Quiet && !audio.Global && listener.MapId == transform.MapID)
            {
                var placement = Locate(audio, transform, listener);
                // Only a hint for precomputation. The device range and actual
                // playback state are authoritative in UpdateSource below.
                if (placement.Distance <= audio.Params.MaxDistance)
                    spatial = ResolveSpatial(audio, transform.ParentUid, listener, placement);
            }
            stream.Pending = new PendingSource(audio, transform, listener, spatial);
            if (_pending == 0)
                Interlocked.Exchange(ref _pending, 1);
        }

        if (CaptureStreams)
        {
            stream.End = Stopwatch.GetTimestamp();
            stream.Batch = _batch;
        }
    }

    private Placement Locate(AudioComponent audio, TransformComponent transform, MapCoordinates listener)
    {
        var position = (audio.Flags & AudioFlags.GridAudio) != 0
            ? _maps.GetGridPosition(transform.ParentUid)
            : _transforms.GetWorldPosition(transform);
        var delta = position - listener.Position;
        return new Placement(position, delta, delta.Length());
    }

    private Spatial ResolveSpatial(AudioComponent audio, EntityUid parent, MapCoordinates listener, Placement placement)
    {
        var occlusion = (audio.Flags & AudioFlags.NoOcclusion) != 0
            ? 0f
            : _audio.GetOcclusion(listener, placement.Delta, placement.Distance, parent);
        Vector2? velocity = _bodyQuery.TryComp(parent, out var body)
            ? _physics.GetMapLinearVelocity(parent, body)
            : null;
        return new Spatial(placement, occlusion, velocity);
    }

    private StreamWork UpdateSource(StreamState? stream, AudioComponent audio, TransformComponent transform,
        MapCoordinates listener, Spatial? prepared = null)
    {
        if (!audio.Started)
        {
            audio.Started = true;
            audio.StartPlaying();
            if (stream != null)
                stream.Valid = stream.RangeKnown = stream.Quiet = stream.Muted = false;
        }

        // Global, looping and grid sounds include weather and manually mixed
        // ambience. Keep the stock writes for sources with external controls.
        if (audio.Global || !audio.Loaded || audio.Params.Loop || audio.State != AudioState.Playing ||
            (audio.Flags & AudioFlags.GridAudio) != 0)
        {
            if (stream != null)
                stream.Valid = stream.RangeKnown = stream.Quiet = stream.Muted = false;
            stream = null;
        }

        if (listener.MapId != transform.MapID && (!audio.Global || transform.MapID != MapId.Nullspace))
            return Mute(audio, stream);

        if (audio.Global)
        {
            audio.Volume = audio.Params.Volume;
            return StreamWork.Volume;
        }

        var placement = prepared?.Placement ?? Locate(audio, transform, listener);
        var distance = placement.Distance;
        var work = StreamWork.None;
        var warm = stream is { Valid: true, Muted: false };
        var range = audio.Params.MaxDistance;
        float max;
        if (stream is { RangeKnown: true } && stream.Range == range && stream.ZOffset == _audio.ZOffset)
            max = stream.AdjustedRange;
        else
        {
            max = audio.MaxDistance;
            work |= StreamWork.RangeRead;
            if (stream != null)
            {
                stream.RangeKnown = true;
                stream.Range = range;
                stream.ZOffset = _audio.ZOffset;
                stream.AdjustedRange = max;
            }
        }

        if (_audio.GetAudioDistance(distance) > max)
            return work | Mute(audio, stream);

        // Non-looping sources can outlive their sample by the server despawn
        // buffer. Check actual playback, never infer completion from elapsed
        // time. Recheck every sound tick so restarts need no event or timeout.
        if (stream != null && (warm || stream.Quiet))
        {
            work |= StreamWork.PlaybackRead;
            if (!audio.Playing)
            {
                stream.Quiet = true;
                return work | StreamWork.Quiet;
            }
            if (stream.Quiet)
                warm = false;
        }

        var spatial = prepared ?? ResolveSpatial(audio, transform.ParentUid, listener, placement);
        var position = distance > 0 && distance < 0.01f ? listener.Position : placement.Position;

        var volume = audio.Params.Volume;
        if (!warm || stream!.Volume != volume)
        {
            audio.Volume = volume;
            work |= StreamWork.Volume;
        }

        // The stock OpenAL source stores Occlusion in managed memory. Reapply
        // it after any gain change, including a return from mute, for backends
        // which implement obstruction via gain instead of a low-pass filter.
        var occlusion = spatial.Occlusion;
        if ((work & StreamWork.Volume) != 0 || audio.Occlusion != occlusion)
        {
            audio.Occlusion = occlusion;
            work |= StreamWork.Occlusion;
        }

        if (!warm || stream!.Position != position)
        {
            audio.Position = position;
            work |= StreamWork.Position;
        }

        if (spatial.Velocity is { } velocity && (!warm || stream!.Velocity != velocity))
        {
            audio.Velocity = velocity;
            work |= StreamWork.Velocity;
        }

        if (stream != null)
        {
            stream.Valid = true;
            stream.Quiet = stream.Muted = false;
            stream.Volume = volume;
            stream.Position = position;
            stream.Velocity = spatial.Velocity;
        }
        return work;
    }

    private static StreamWork Mute(AudioComponent audio, StreamState? stream)
    {
        // SetVolume changes the device gain immediately, even while off-map.
        if (stream is { Muted: true } && stream.Volume == audio.Params.Volume)
            return StreamWork.Muted;

        audio.Gain = 0f;
        if (stream != null)
        {
            stream.Valid = stream.Quiet = false;
            stream.Muted = true;
            stream.Volume = audio.Params.Volume;
        }
        return StreamWork.Muted | StreamWork.Volume;
    }
}
