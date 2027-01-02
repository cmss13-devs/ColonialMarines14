using System.Linq;
using System.Numerics;
using Content.Shared._RMC14.CameraShake;
using Content.Shared.CMU14.Atmos;
using Content.Shared.CMU14.Ship.Serica;
using static Content.Shared.CMU14.Ship.Serica.CMUSericaLandingFieldComponent;
using Robust.Server.GameStates;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server.CMU14.Ship.Serica;

public sealed partial class CMUSericaSystem
{
    [Dependency] private PvsOverrideSystem _pvs = default!;
    [Dependency] private RMCCameraShakeSystem _shake = default!;

    private static readonly SoundPathSpecifier SiteLock = new("/Audio/CMU14/Serica/serica_site_lock.ogg");
    private static readonly SoundPathSpecifier CabinEngines = new("/Audio/CMU14/Serica/serica_descent_cabin.ogg");
    private static readonly SoundPathSpecifier CarrierHorn = new("/Audio/CMU14/Serica/serica_carrier_horn.ogg");
    private static readonly SoundPathSpecifier LandedHorn = new("/Audio/CMU14/Serica/serica_landed_horn.ogg");
    private static readonly SoundPathSpecifier Breaker = new("/Audio/CMU14/Serica/serica_breaker.ogg");
    private static readonly SoundPathSpecifier[] Machinery =
    [
        new("/Audio/CMU14/Serica/serica_interlock.ogg"),
        new("/Audio/CMU14/Serica/serica_panel.ogg"),
        new("/Audio/CMU14/Serica/serica_servo.ogg"),
        new("/Audio/CMU14/Serica/serica_telemetry.ogg"),
    ];
    private static readonly SoundPathSpecifier ClearanceImpact = new("/Audio/CMU14/Serica/serica_clearance_impact.ogg");
    private static readonly SoundPathSpecifier Incoming = new("/Audio/CMU14/Serica/serica_incoming.ogg");
    private static readonly SoundPathSpecifier TubeLaunch = new("/Audio/CMU14/Serica/serica_clearance_launch.ogg");
    private static readonly SoundPathSpecifier OrbitalCharge = new("/Audio/CMU14/Serica/serica_clearance_charge.ogg");
    private static readonly SoundPathSpecifier FinalCharge = new("/Audio/CMU14/Serica/serica_final_charge.ogg");
    private static readonly SoundPathSpecifier FinalLaunch = new("/Audio/CMU14/Serica/serica_final_launch.ogg");
    private static readonly SoundPathSpecifier FinalIncoming = new("/Audio/CMU14/Serica/serica_final_incoming.ogg");
    private static readonly SoundPathSpecifier FinalImpact = new("/Audio/CMU14/Serica/serica_final_impact.ogg");
    private static readonly SoundPathSpecifier FinalHullImpact = new("/Audio/CMU14/Serica/serica_final_impact_cabin.ogg");
    private static readonly SoundPathSpecifier PressureHiss = new("/Audio/Magic/Cults/ClockCult/steam_whoosh.ogg");

    private static AudioParams DeckAudio(float volume) =>
        AudioParams.Default.WithMaxDistance(65).WithReferenceDistance(3).WithRolloffFactor(0.055f).WithVolume(volume);

    private static AudioParams SurfaceAudio(float volume) =>
        AudioParams.Default.WithMaxDistance(110).WithReferenceDistance(12).WithRolloffFactor(0.24f).WithVolume(volume);

    private void StartEngines(CMUSericaFlightComponent data, EntityCoordinates ground)
    {
        TrackCue(data, ApproachSound, ground, 0, 1);
        foreach (var deck in data.Decks)
        {
            var center = new EntityCoordinates(deck, Vector2.Zero);
            TrackCue(data, CabinEngines, center, 0, 1);
            TrackCue(data, CarrierHorn, center, 0, 1);
        }

        // Keep the horn clear. Pick fresh times each flight, away from the salvos
        // and timed pressure fronts. All decks lose lighting at the same instant.
        var start = data.Deadline - Approach;
        var hornEnd = start + _audio.GetAudioLength(_audio.ResolveSound(CarrierHorn));
        data.HornEndsAt = hornEnd;
        data.NextMachinery = hornEnd + TimeSpan.FromSeconds(_random.NextFloat(1.5f, 3f));
        data.CabinBlackouts.Enqueue(start + TimeSpan.FromSeconds(_random.NextFloat(18, 20)));
        data.CabinBlackouts.Enqueue(start + TimeSpan.FromSeconds(_random.NextFloat(70, 77)));
        data.CabinBlackouts.Enqueue(start + TimeSpan.FromSeconds(_random.NextFloat(92, 99)));
        data.CabinBlackouts.Enqueue(start + TimeSpan.FromSeconds(_random.NextFloat(129, 135)));

        // The confirmation is a physical sound from the landing computer. Only the
        // hull vibration and machinery reach people elsewhere aboard the ship.
        var consoles = EntityQueryEnumerator<CMUSericaConsoleComponent, TransformComponent>();
        while (consoles.MoveNext(out var console, out _, out var pos))
        {
            if (pos.GridUid is { } deck && data.Decks.Contains(deck) &&
                _audio.PlayPvs(SiteLock, console, AudioParams.Default.WithVolume(-3).WithMaxDistance(7)) is { } cue)
                data.EngineSounds.Add(cue.Entity);
        }
    }

    internal void UpdateLighting(CMUSericaFlightComponent data, TimeSpan now)
    {
        if (now < data.NextLighting ||
            !data.DescentLighting && data.CabinPower == data.TargetPower && data.Plumes.Count == 0)
            return;

        data.NextLighting = now + TimeSpan.FromMilliseconds(100);
        var remaining = (float) (data.Deadline - now).TotalSeconds;
        if (data.DescentLighting || data.CabinPower != data.TargetPower)
        {
            var delta = Math.Clamp(data.TargetPower - data.CabinPower, -0.025f, 0.025f);
            if (data.DescentLighting)
                UpdateCabinSounds(data, now);
            var blackout = now < data.BlackoutUntil;
            if (blackout && data.NextLighting > data.BlackoutUntil)
                data.NextLighting = data.BlackoutUntil;
            SetCabinLights(data, data.CabinPower + delta, CMUSericaState.ApproachSeconds - remaining, blackout);
        }

        var thrust = Math.Clamp(1 - remaining / 7f, 0f, 1f);
        foreach (var plume in data.Plumes)
        {
            if (!TerminatingOrDeleted(plume))
                _lights.SetEnergy(plume, 1f + 4 * thrust + _random.NextFloat(0, 0.35f));
        }
    }

    private void UpdateCabinSounds(CMUSericaFlightComponent data, TimeSpan now)
    {
        // Discard missed events after a stall instead of replaying a burst of sounds.
        var duration = TimeSpan.FromMilliseconds(500);
        while (data.CabinBlackouts.TryPeek(out var cut) && cut <= now)
        {
            data.CabinBlackouts.Dequeue();
            if (now - cut >= duration)
                continue;

            data.BlackoutUntil = now + duration;
            foreach (var deck in data.Decks)
                TrackCue(data, Breaker, new EntityCoordinates(deck, Vector2.Zero), -4, 1);
        }

        if (now < data.NextMachinery || data.Deadline - now <= TimeSpan.FromSeconds(14))
            return;

        data.NextMachinery = now + TimeSpan.FromSeconds(_random.NextFloat(6, 12));
        if (now < data.BlackoutUntil + TimeSpan.FromSeconds(1) || data.ImpactAt != null || data.ChargingForVolley != null ||
            data.CabinBlackouts.TryPeek(out var next) && next - now < TimeSpan.FromSeconds(2))
            return;

        // Vary the source along the service runs. Use the same cue across decks
        // with slightly different pitch, and never repeat the previous one.
        var index = data.LastMachinery < 0
            ? _random.Next(Machinery.Length)
            : (data.LastMachinery + _random.Next(1, Machinery.Length)) % Machinery.Length;
        data.LastMachinery = index;
        foreach (var deck in data.Decks)
        {
            var position = data.Vents.TryGetValue(deck, out var vents) && vents.Count > 0
                ? vents[_random.Next(vents.Count)] + new Vector2(0.5f)
                : Vector2.Zero;
            TrackCue(data, Machinery[index], new EntityCoordinates(deck, position), -5, _random.NextFloat(0.93f, 1.07f));
        }
    }

    private void CacheVents(CMUSericaFlightComponent data)
    {
        foreach (var deck in data.Decks)
            data.Vents[deck] = new List<Vector2i>();
        var vents = EntityQueryEnumerator<CMULifeSupportVentComponent, TransformComponent>();
        while (vents.MoveNext(out _, out _, out var pos))
        {
            if (pos.GridUid is { } grid && data.Vents.TryGetValue(grid, out var locations))
                locations.Add(pos.LocalPosition.Floored());
        }
    }

    private void VentPressure(CMUSericaFlightComponent data, Vector2i site)
    {
        // Condensation is visual only. It must not change the breathable atmosphere.
        foreach (var (deck, vents) in data.Vents)
        {
            if (vents.Count != 0 && !TerminatingOrDeleted(deck))
                Puff(deck, vents[_random.Next(vents.Count)]);
        }
        var start = _random.Next(Nozzles.Length);
        for (var i = 0; i < 3; i++)
            Puff(data.Surface, site + Nozzles[(start + i * 3) % Nozzles.Length]);

        void Puff(EntityUid grid, Vector2i tile)
        {
            var pos = new EntityCoordinates(grid, tile + new Vector2(0.5f));
            SpawnAttachedTo("CMUSericaVapor", pos);
            _audio.PlayPvs(PressureHiss, pos, AudioParams.Default.WithVolume(-10)
                .WithPitchScale(_random.NextFloat(0.82f, 1.18f)));
        }
    }

    private void ShakeApproach(CMUSericaFlightComponent data, Vector2i site, int pulses, int strength)
    {
        var actors = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (actors.MoveNext(out var actor, out _, out var pos))
        {
            if (pos.GridUid is { } grid && data.Decks.Contains(grid))
            {
                _shake.ShakeCamera(actor, pulses, Math.Max(1, strength - (_buckle.IsBuckled(actor) ? 1 : 0)));
                continue;
            }
            if (pos.MapUid != Transform(data.Surface).MapUid)
                continue;
            var delta = _transform.GetWorldPosition(pos) - (Vector2) site;
            var distance = Vector2.Max(Vector2.Abs(delta) -
                new Vector2(CMUSericaState.HalfWidth, CMUSericaState.HalfHeight), Vector2.Zero).Length();
            if (distance <= 22)
                _shake.ShakeCamera(actor, distance < 8 ? pulses : Math.Max(1, pulses / 2),
                    distance < 8 ? strength : 1);
        }
    }

    private void TrackCue(CMUSericaFlightComponent data, SoundPathSpecifier sound, EntityCoordinates point,
        float volume, float pitch, float offset = 0)
    {
        var settings = point.EntityId == data.Surface ? SurfaceAudio(volume) : DeckAudio(volume);
        if (_audio.PlayPvs(sound, point, settings.WithPitchScale(pitch).WithPlayOffset(offset)) is not { } cue)
            return;

        // The normal visibility radius is smaller than a deck. Keep the source
        // positional, but deliver it to listeners beyond the center of the grid.
        _pvs.AddSessionOverrides(cue.Entity, Filter.BroadcastMap(Transform(point.EntityId).MapID));
        data.EngineSounds.Add(cue.Entity);
    }

    private const int OpeningVolleyCount = 3;
    private const int ChargeSeconds = 8;
    private const double FinalFlightSeconds = 1.25;
    private static readonly int[] FinalVolleyCountdown = [22, 20, 17];

    // Charge once per pass. The same survey drives the warning, power drop and
    // sound. The launch itself still checks every target again before firing.
    private bool PrepareVolley(Entity<CMUSericaFlightComponent> ship, Vector2i site, TimeSpan remaining, bool final)
    {
        var data = ship.Comp;
        if (Survey(ship, site, null, out data.Obstacles) != null)
        {
            WaveOff(data, data.Deadline - remaining);
            return false;
        }

        data.Armed = data.Obstacles > 0;
        var launch = final ? CMUSericaState.ApproachSeconds - FinalVolleyCountdown[0] : CMUSericaState.FirstVolley;
        var untilLaunch = (float) remaining.TotalSeconds - (CMUSericaState.ApproachSeconds - launch);
        if (!data.Armed || untilLaunch <= 0)
            return true;

        data.ChargingForVolley = launch;
        var sound = final ? FinalCharge : OrbitalCharge;
        // Seek past a missed part of the windup instead of covering the shot after a slow tick.
        var offset = Math.Max(0, ChargeSeconds - untilLaunch);
        foreach (var deck in data.Decks)
            TrackCue(data, sound, new EntityCoordinates(deck, Vector2.Zero), 0, 1, offset);
        return true;
    }

    private static float VolleyPitch(CMUSericaFlightComponent data) => data.FinalSalvos switch
    {
        0 => data.Salvos switch { 1 => 1.015f, 2 => 0.955f, _ => 1.075f },
        1 => 1.04f,
        2 => 0.985f,
        _ => 0.87f,
    };

    private bool FireClearanceVolley(Entity<CMUSericaFlightComponent> ship, Vector2i site, TimeSpan now, bool final)
    {
        var data = ship.Comp;
        data.ChargingForVolley = null;
        var targets = new List<(EntityUid Entity, Vector2i Tile)>();
        if (Survey(ship, site, targets, out data.Obstacles) != null)
            return false;
        if (targets.Count == 0)
        {
            data.Armed = false;
            return true;
        }

        // Split the existing bow-to-stern sweep between orbital and close fire.
        // Small sites can be fully cleared before entry. Never fire at empty ground.
        var waves = final
            ? FinalVolleyCountdown.Length - data.FinalSalvos
            : OpeningVolleyCount + FinalVolleyCountdown.Length - data.Salvos;
        var batch = (targets.Count + waves - 1) / waves;
        foreach (var (uid, tile) in targets.OrderByDescending(hit => hit.Tile.Y).ThenBy(hit => hit.Tile.X).Take(batch))
            data.PendingHits[uid] = tile;

        SelectImpactPoints(data);
        data.Salvos++;
        if (final)
            data.FinalSalvos++;
        data.ImpactAt = now + TimeSpan.FromSeconds(final ? FinalFlightSeconds : CMUSericaState.FlightSeconds);
        var side = data.Salvos % 2 == 1 ? -21 : 18;
        var tube = new EntityCoordinates(data.Decks[1], new Vector2(side + 0.5f, side < 0 ? -1.5f : -0.5f));
        SpawnAttachedTo("CMUSericaLaunchFlash", tube);
        SpawnAttachedTo("CMUSericaVapor", tube);
        // One report per listener map. Ground observers hear the incoming round
        // and its impact, while the crew hears the launch tube and a distant hit.
        var pitch = VolleyPitch(data);
        foreach (var deck in data.Decks)
        {
            var state = Comp<CMUSericaDeckComponent>(deck);
            state.LastLaunch = CMUSericaState.ApproachSeconds - (float)(data.Deadline - now).TotalSeconds;
            state.PortLaunch = side < 0;
            Dirty(deck, state);
            TrackCue(data, final ? FinalLaunch : TubeLaunch, new EntityCoordinates(deck, Vector2.Zero), -2, pitch);
        }
        // The ground gets the incoming projectile, never a copy of the tube mechanism.
        TrackCue(data, final ? FinalIncoming : Incoming, new EntityCoordinates(data.Surface, site), -2, pitch);
        ShakeApproach(data, site, 3, 1);
        return true;
    }

    internal void ResolveVolley(Entity<CMUSericaFlightComponent> ship, TimeSpan now)
    {
        var data = ship.Comp;
        if (data.ImpactAt is not { } impact)
            return;

        if (now < impact)
        {
            if (impact - now <= TimeSpan.FromSeconds(1) && data.FallingRounds.Count == 0)
            {
                foreach (var tile in data.ImpactPoints)
                {
                    var center = new EntityCoordinates(data.Surface, tile + new Vector2(0.5f));
                    data.FallingRounds.Add(SpawnAttachedTo("CMUOrbitalCannonWarheadFallingExplosive", center));
                }
            }
            return;
        }

        RemoveFallingRounds(data);
        data.ImpactAt = null;
        if (data.Site is not { } site || Comp<CMUSericaDeckComponent>(ship).Phase != CMUSericaPhase.Descending)
        {
            data.PendingHits.Clear();
            return;
        }

        var targets = new List<(EntityUid Entity, Vector2i Tile)>();
        if (Survey(ship, site, targets, out data.Obstacles) != null)
        {
            WaveOff(data, now);
            return;
        }

        var bursts = new HashSet<Vector2i>();
        foreach (var (uid, tile) in targets)
        {
            if (!data.PendingHits.TryGetValue(uid, out var aimed) || aimed != tile)
                continue;
            QueueDel(uid);
            data.Obstacles--;
            bursts.Add(tile);
        }
        data.PendingHits.Clear();
        if (bursts.Count == 0)
            return;
        foreach (var point in data.ImpactPoints)
        {
            if (bursts.Contains(point))
                ShowClearanceImpact(data, site, point);
        }
        if (!data.ImpactPoints.Any(bursts.Contains))
            ShowClearanceImpact(data, site, bursts.First());
        data.ImpactPoints.Clear();
        var pitch = VolleyPitch(data);
        var impactPoint = new EntityCoordinates(data.Surface, bursts.First() + new Vector2(0.5f));
        var final = data.FinalSalvos > 0;
        TrackCue(data, final ? FinalImpact : ClearanceImpact, impactPoint, -1, pitch);
        foreach (var deck in data.Decks)
            TrackCue(data, final ? FinalHullImpact : ClearanceImpact, new EntityCoordinates(deck, Vector2.Zero),
                final ? -7 : -11, pitch);
        ShakeApproach(data, site, 4, 2);
    }
}
