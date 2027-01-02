using System.Numerics;
using Robust.Client.Audio;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;

namespace Content.Client.CMU14.Audio;

/// <summary>
/// A burst of impacts attached to one target can have several different sounds
/// but exactly one obstruction path. Reuse just the penetration measurement while
/// the stock audio system updates its streams. Never retain it for the next update.
/// </summary>
public sealed partial class CMUAudioOcclusionSystem : EntitySystem
{
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private IConfigurationManager _config = default!;

    private readonly record struct Path(MapId Map, Vector2 From, Vector2 Delta, float Distance,
        float Length, int Mask, EntityUid Ignored);

    private sealed class Slot
    {
        public long Batch;
        public Path Path;
        public float Penetration;
        public long Traced;
        public long Reused;
    }

    // Workers can visit streams in any order. Unrelated paths do not need a
    // global lock, and a hash collision only replaces a previous measurement.
    private readonly Slot[] _slots = new Slot[256];
    private long _batch;
    private bool _processing;
    private float _maxLength;
    // Each slot is already locked during measurement. Sum after the worker
    // pass on report frames instead of contending on two counters per ray.
    internal (long Traced, long Reused) Counts
    {
        get
        {
            long traced = 0, reused = 0;
            foreach (var slot in _slots)
            {
                traced += slot.Traced;
                reused += slot.Reused;
            }
            return (traced, reused);
        }
    }

    public override void Initialize()
    {
        base.Initialize();
        UpdatesBefore.Add(typeof(AudioSystem));
        for (var i = 0; i < _slots.Length; i++)
            _slots[i] = new Slot();
        Subs.CVar(_config, CVars.AudioRaycastLength, length => _maxLength = length, true);
        _audio.GetOcclusionOverride += Measure;
        InitStreams();
    }

    public override void Shutdown()
    {
        ShutdownStreams();
        _audio.GetOcclusionOverride -= Measure;
        base.Shutdown();
    }

    public override void FrameUpdate(float frameTime)
    {
        _batch++;
        _processing = true;
    }

    private float Measure(MapCoordinates listener, Vector2 delta, float distance, EntityUid? ignored)
    {
        // Match the stock near cutoff, ray direction, length and collision mask.
        // Weather and other direct queries can run outside the stream batch.
        if (!(distance > 0.1))
            return 0f;

        var length = MathF.Min(distance, _maxLength);
        var mask = _audio.OcclusionCollisionMask;
        if (!_processing || ignored is not { } parent)
        {
            var direct = new CollisionRay(listener.Position, delta / distance, mask);
            return _physics.IntersectRayPenetration(listener.MapId, direct, length, ignored);
        }

        var key = new Path(listener.MapId, listener.Position, delta, distance, length, mask, parent);
        var slot = _slots[key.GetHashCode() & (_slots.Length - 1)];
        lock (slot)
        {
            if (slot.Batch == _batch && slot.Path == key)
            {
                slot.Reused++;
                return slot.Penetration;
            }

            var ray = new CollisionRay(listener.Position, delta / distance, mask);
            var value = _physics.IntersectRayPenetration(listener.MapId, ray, length, parent);
            slot.Path = key;
            slot.Penetration = value;
            slot.Batch = _batch;
            slot.Traced++;
            return value;
        }
    }
}
