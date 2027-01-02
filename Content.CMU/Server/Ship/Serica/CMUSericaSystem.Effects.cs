using System.Numerics;
using Content.Shared.Buckle;
using Content.Shared.CMU14.Ship.Serica;
using static Content.Shared.CMU14.Ship.Serica.CMUSericaLandingFieldComponent;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Doors;
using Content.Shared.Light;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Stunnable;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.CMU14.Ship.Serica;

public sealed partial class CMUSericaSystem
{
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private SharedBuckleSystem _buckle = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private PointLightSystem _lights = default!;

    private const float EmergencyPower = 0.26f;
    private const float BeaconRadius = 5f;
    private static readonly Color EmergencyRed = Color.FromHex("#D1342E");
    private static readonly Color BeaconYellow = Color.FromHex("#FFDE24");
    private static readonly Color LaunchWhite = Color.FromHex("#B2DBFF");
    private static readonly Color BrakeGlow = Color.FromHex("#FF9041");

    private void CacheCabinLights(CMUSericaFlightComponent data)
    {
        var fixtures = EntityQueryEnumerator<CMUSericaLightComponent, PointLightComponent, TransformComponent>();
        while (fixtures.MoveNext(out var uid, out var housing, out var light, out var xform))
        {
            if (!light.Enabled || xform.GridUid is not { } grid || !data.Decks.Contains(grid) ||
                data.CabinLights.ContainsKey(uid))
                continue;

            var pos = xform.LocalPosition.Floored();
            // Reserve circuit zero for the actual emergency fixtures marked on the map.
            var circuit = housing.LandingBeacon ? 0 : 1 + ((pos.X * 7 + pos.Y * 13 + data.Decks.IndexOf(grid)) & 3);
            data.CabinLights[uid] = (light.Color, light.Energy, light.Radius, circuit,
                Math.Clamp((pos.Y + 34) / 5, 0, 13), pos.X);
        }
    }

    private static Color CabinColor(Color original, float power)
        => Color.InterpolateBetween(original, EmergencyRed, Math.Clamp((1f - power) / (1f - EmergencyPower), 0f, 1f));

    // The safety circuit has its own cadence. Battery charging can starve even the beacons.
    internal static (Color Color, float Power) CabinCue(float t, int circuit, int row, float power, Color original,
        float sinceLaunch = float.PositiveInfinity, int column = 0, bool port = false)
    {
        if (circuit == 0)
        {
            var cycles = Math.Min(t, 150f) / 3.75f + Math.Max(0, t - 150f) / 2.5f;
            var phase = (cycles + row * 0.205f + Math.Abs(column) * 0.037f) % 1f;
            var pulse = Math.Clamp(1f - Math.Abs(phase - 0.18f) / 0.18f, 0f, 1f);
            return (BeaconYellow, 0.14f + 1.56f * pulse * pulse * (3f - 2f * pulse));
        }

        var color = CabinColor(original, power);
        var bank = (row + circuit) & 3;

        // A launch kicks the nearest lighting bus first. The blue-white surge
        // crosses the beam, leaving a short warm afterglow on the far side.
        var pulseAge = sinceLaunch - Math.Abs(column - (port ? -21 : 18)) * 0.017f;
        if (pulseAge is >= 0 and < 1.05f)
        {
            var rise = Math.Clamp(pulseAge / 0.14f, 0, 1);
            var decay = 1 - Math.Clamp((pulseAge - 0.14f) / 0.91f, 0, 1);
            var surge = rise * decay * decay;
            var tone = Color.InterpolateBetween(BrakeGlow, LaunchWhite, decay * decay);
            return (Color.InterpolateBetween(color, tone, surge), power + surge * (0.72f - power));
        }

        // Stagger the voltage dips by bank. At the three entry pressure fronts
        // the ordinary tubes stutter below their current red level, never up to white.
        var since = t switch
        {
            >= 173 => t - 173,
            >= 137 => t - 137,
            >= 103 => t - 103,
            >= CMUSericaState.AtmosphericEntry - 1 => t - (CMUSericaState.AtmosphericEntry - 1),
            _ => t - 8,
        };
        since -= bank * 0.28f;
        if (since is >= 0 and < 2.8f)
        {
            if (t is >= CMUSericaState.AtmosphericEntry - 1 and < 150)
            {
                var voltage = since switch
                {
                    < 0.16f => 0f,
                    < 0.36f => 0.75f,
                    < 0.50f => 0.12f,
                    < 0.94f => 1f,
                    < 1.10f => 0f,
                    < 1.30f => 0.68f,
                    < 1.46f => 0.1f,
                    _ => Math.Min(1f, 0.1f + (since - 1.46f) * 1.5f),
                };
                return (color, power * voltage);
            }

            if (since < 0.28f || since is >= 0.56f and < 1.45f)
                return (color, 0f);
            if (since < 0.56f)
                return (Color.InterpolateBetween(color, original, 0.35f), 0.29f);
            return (color, power * (since - 1.45f) / 1.35f);
        }

        // A brownout rolls from bow to stern during atmospheric braking.
        if (t is >= 78 and < 90 or >= 116 and < 128)
        {
            var sweep = t - (t < 90 ? 78 : 116) - (13 - row) * 0.59f;
            if (sweep is >= 0 and < 2.4f)
                return (color, power * Math.Min(1, Math.Abs(sweep - 1.2f)));
        }

        // Reverse thrust builds from the stern. The emergency bank keeps
        // running through the dim-out, then the rest of the ship comes back in rows.
        if (t is >= 168 and < 173)
        {
            var front = t - 168 - row * 0.2f;
            var brake = Math.Clamp(1 - Math.Abs(front - 1) / 1.25f, 0, 1);
            return (Color.InterpolateBetween(color, BrakeGlow, 0.45f * brake), power + 0.13f * brake);
        }
        if (t >= 175)
        {
            var restore = Math.Clamp((t - 179.16f + 0.135f * row) / 0.65f, 0, 1);
            return (color, 0.07f + (power - 0.07f) * restore);
        }
        return (color, power);
    }

    // The tubes sag in banks towards the firing side. The contactors try to
    // reclose twice. The last yellow lamps die just before the launch flash.
    internal static float BatteryVoltage(float left, int circuit, int row, int column, bool final)
    {
        if (left > ChargeSeconds || left <= 0)
            return 1f;
        if (left <= 0.55f)
            return 0f;

        var bank = (row + circuit) & 3;
        var across = Math.Clamp((22f + (final ? -column : column)) / 44f, 0f, 1f);
        if (circuit == 0)
        {
            var reserve = left - 0.55f - across * 0.45f;
            return reserve switch
            {
                <= 0 => 0f,
                < 0.2f => 0.42f,
                < 0.6f => 0f,
                _ => Math.Min(1f, reserve / 3f),
            };
        }

        var load = ChargeSeconds - left - across * 1.5f - bank * 0.36f;
        return load switch
        {
            < 0f => 1f,
            < 2.2f => 1f - 0.3f * load,
            < 2.55f => 0f,
            < 3.15f => 0.62f,
            < 3.8f => 0f,
            < 4.15f => 0.25f,
            _ => 0f,
        };
    }

    private void SetCabinLights(CMUSericaFlightComponent data, float power, float elapsed, bool blackout)
    {
        if (data.CabinPower == 1f)
            CacheCabinLights(data);
        data.CabinPower = power;
        var deck = data.DescentLighting ? Comp<CMUSericaDeckComponent>(data.Decks[0]) : null;
        var sinceLaunch = deck?.LastLaunch is { } launch ? elapsed - launch : float.PositiveInfinity;
        foreach (var (uid, saved) in data.CabinLights)
        {
            if (!TryComp<PointLightComponent>(uid, out var light))
                continue;
            var (color, strength) = data.DescentLighting
                ? CabinCue(elapsed, saved.Circuit, saved.Row, power, saved.Color, sinceLaunch, saved.Column, deck!.PortLaunch)
                : (CabinColor(saved.Color, power), power);
            if (data.ChargingForVolley is { } shot)
                strength *= BatteryVoltage(shot - elapsed, saved.Circuit, saved.Row, saved.Column,
                    shot != CMUSericaState.FirstVolley);
            if (saved.Circuit == 0)
                _lights.SetRadius(uid, data.DescentLighting ? Math.Min(saved.Radius, BeaconRadius) : saved.Radius, light);

            // Follow the actual voltage dip with the CM13 dark housing frame.
            // Disabled or shot-out tubes keep the state supplied by the light system.
            var energy = blackout ? 0f : saved.Energy * strength;
            if (light.Enabled && (light.Energy == 0f) != (energy == 0f))
                _appearance.SetData(uid, PoweredLightVisuals.BulbState,
                    energy == 0f ? PoweredLightState.Off : PoweredLightState.On);
            _lights.SetColor(uid, color, light);
            _lights.SetEnergy(uid, energy, light);
        }
        if (power == 1f && !data.DescentLighting)
            data.CabinLights.Clear();
    }

    private static readonly SoundPathSpecifier ApproachSound = new("/Audio/CMU14/Serica/serica_descent_surface.ogg");
    private static readonly SoundPathSpecifier BrakeSound = new("/Audio/CMU14/Serica/serica_brake.ogg");
    private static readonly SoundPathSpecifier CabinBrake = new("/Audio/CMU14/Serica/serica_brake_cabin.ogg");
    private static readonly SoundPathSpecifier LaunchSound = new("/Audio/CMU14/Serica/serica_liftoff.ogg");
    private static readonly SoundPathSpecifier SurfaceContact = new("/Audio/CMU14/Serica/serica_contact_surface.ogg");
    private static readonly SoundPathSpecifier TouchdownSound = new("/Audio/CMU14/Serica/serica_gear_contact.ogg");

    private void StartEffects(CMUSericaFlightComponent data, Vector2i site)
    {
        data.DescentLighting = true;
        data.TargetPower = EmergencyPower;
        var center = new EntityCoordinates(data.Surface, site + new Vector2(0.5f));
        // Only the actual well deck casts a shadow. The ramp access tiles
        // added to the clearance survey are outside the hull.
        var field = SpawnAttachedTo(null, new EntityCoordinates(data.Surface, site));
        var projection = AddComp<CMUSericaLandingFieldComponent>(field);
        projection.Hull = BuildClearanceRows(data.Footprint);
        projection.Started = Comp<CMUSericaDeckComponent>(data.Decks[0]).ApproachStarted;
        Dirty(field, projection);
        data.LandingField = field;
        _pvs.AddGlobalOverride(field);

        StartEngines(data, center);
        UpdateLighting(data, data.Deadline - Approach);

        foreach (var offset in Nozzles)
            data.Warnings.Add(SpawnAttachedTo("CMUSericaApproachBeacon", center.Offset(offset)));
    }

    private void ApproachEffects(Entity<CMUSericaFlightComponent> ship, TimeSpan remaining)
    {
        var data = ship.Comp;
        if (data.Site is not { } site)
            return;
        var seconds = (int) Math.Ceiling(remaining.TotalSeconds);
        if (seconds >= data.LastWarning)
            return;

        var elapsed = CMUSericaState.ApproachSeconds - seconds;
        const int chargeAt = CMUSericaState.FirstVolley - ChargeSeconds;
        if (data.Armed && elapsed >= chargeAt && elapsed < CMUSericaState.FirstVolley &&
            data.LastWarning > CMUSericaState.ApproachSeconds - chargeAt)
        {
            if (!PrepareVolley(ship, site, remaining, false))
                return;
            if (data.Armed)
                Announce("cmu-serica-salvo", "cmu-serica-hud-salvo");
        }
        if (data.Armed && data.ImpactAt == null && elapsed < CMUSericaState.AtmosphericEntry &&
            data.Salvos < OpeningVolleyCount && elapsed >= CMUSericaState.FirstVolley + CMUSericaState.VolleyInterval * data.Salvos)
        {
            if (!FireClearanceVolley(ship, site, data.Deadline - remaining, false))
            {
                WaveOff(data, data.Deadline - remaining);
                return;
            }
        }
        const int entry = CMUSericaState.ApproachSeconds - CMUSericaState.AtmosphericEntry;
        if (seconds <= entry && data.LastWarning > entry)
        {
            if (ValidateSite(ship, site) != null)
            {
                WaveOff(data, data.Deadline - remaining);
                return;
            }
            Announce("cmu-serica-entry", "cmu-serica-hud-entry");
            data.TargetPower = 0.21f;
            ShakeApproach(data, site, 7, 2);
        }
        var finalCharge = FinalVolleyCountdown[0] + ChargeSeconds;
        if (seconds <= finalCharge && data.LastWarning > finalCharge)
        {
            // Reacquire the site after entry. Late construction and removed
            // obstacles must both be reflected in the warning and the actual fire.
            if (!PrepareVolley(ship, site, remaining, true))
                return;
            data.TargetPower = 0.18f;
            if (data.Armed)
                Announce("cmu-serica-final-salvo", "cmu-serica-hud-final-salvo");
            else
                Announce("cmu-serica-final", "cmu-serica-hud-final");
        }
        if (data.Armed && data.ImpactAt == null && data.FinalSalvos < FinalVolleyCountdown.Length &&
            seconds <= FinalVolleyCountdown[data.FinalSalvos] && seconds > 12 &&
            !FireClearanceVolley(ship, site, data.Deadline - remaining, true))
        {
            WaveOff(data, data.Deadline - remaining);
            return;
        }
        if (seconds is 76 or 42 or 20 or 8)
            ShakeApproach(data, site, 6, 2);
        if (seconds <= 6 && data.LastWarning > 6)
        {
            if (ValidateSite(ship, site) != null)
            {
                WaveOff(data, data.Deadline - remaining);
                return;
            }
            StartExhaust(data, site);
        }
        if (seconds <= 3 && data.LastWarning > 3)
        {
            Announce("cmu-serica-brace", "cmu-serica-hud-brace");
            data.TargetPower = 0.29f;
        }
        if (seconds is 160 or 124 or 111 or 92 or 76 or 53 or 42 or 30 or 16 or 12 or 8 or 5 or 3 or 1)
            VentPressure(data, site);
        if (seconds is 6 or 3 or 1)
            ShakeApproach(data, site, seconds == 1 ? 8 : 4, seconds == 1 ? 2 : 1);
        data.LastWarning = seconds;
    }

    private void StartExhaust(CMUSericaFlightComponent data, Vector2i site)
    {
        if (Comp<CMUSericaDeckComponent>(data.Decks[0]).Phase == CMUSericaPhase.Liftoff)
        {
            _audio.PlayPvs(BrakeSound, new EntityCoordinates(data.Surface, site), DeckAudio(0));
            foreach (var deck in data.Decks)
                _audio.PlayPvs(CabinBrake, deck, DeckAudio(-2));
        }
        foreach (var offset in Nozzles)
        {
            var pos = new EntityCoordinates(data.Surface, site + offset + new Vector2(0.5f));
            var plume = SpawnAttachedTo("CMUSericaExhaust", pos);
            data.Warnings.Add(plume);
            data.Plumes.Add(plume);
            foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(pos, 3))
            {
                if (Transform(mob).GridUid != data.Surface)
                    continue;
                var delta = _transform.GetWorldPosition(mob).Floored() - site - offset;
                var heat = Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) switch { 0 => 90, 1 => 70, 2 => 40, _ => 0 };
                if (heat > 0)
                    _damage.TryChangeDamage(mob, new DamageSpecifier { DamageDict = { ["Heat"] = heat } },
                        origin: data.Decks[0]);
            }
        }
    }

    private void ClearEffects(CMUSericaFlightComponent data, bool touchdown = false)
    {
        if (data.LandingField is { } field && !TerminatingOrDeleted(field))
        {
            if (touchdown)
            {
                // A wave-off must never play the pressure wave. Only a confirmed
                // landing starts this short tail, even if a server tick was late.
                var projection = Comp<CMUSericaLandingFieldComponent>(field);
                projection.Touchdown = true;
                projection.Started = _timing.CurTime;
                Dirty(field, projection);
                EnsureComp<Robust.Shared.Spawners.TimedDespawnComponent>(field).Lifetime = DissipationSeconds;
            }
            else
                QueueDel(field);
        }
        data.LandingField = null;
        data.DescentLighting = false;
        data.ChargingForVolley = null;
        data.CabinBlackouts.Clear();
        data.BlackoutUntil = TimeSpan.Zero;
        data.NextMachinery = TimeSpan.Zero;
        data.LastMachinery = -1;
        data.TargetPower = 1f;
        foreach (var sound in data.EngineSounds)
        {
            if (!TerminatingOrDeleted(sound))
                _audio.Stop(sound);
        }
        data.ImpactAt = null;
        RemoveFallingRounds(data);
        data.ImpactPoints.Clear();
        data.PendingHits.Clear();
        data.EngineSounds.Clear();
        data.Plumes.Clear();
        foreach (var uid in data.Warnings)
            QueueDel(uid);
        data.Warnings.Clear();
    }

    private void OnSensor(Entity<CMUSericaSensorComponent> sensor, ref Robust.Shared.Physics.Events.StartCollideEvent args)
    {
        if (!HasComp<MobStateComponent>(args.OtherEntity) ||
            _access.IsAllowed(args.OtherEntity, sensor) ||
            !TryGetShip(sensor, out var ship))
            return;

        var key = sensor.Comp.Alert;
        var timers = ship.Comp.SensorCooldowns;
        if (timers.TryGetValue(key, out var until) && until > _timing.CurTime)
            return;

        timers[key] = _timing.CurTime + TimeSpan.FromMinutes(1);
        Announce(key);
    }

    private void OnRampOpening(Entity<CMUSericaRampComponent> ramp, ref BeforeDoorOpenedEvent args)
    {
        if (!TryComp<CMUSericaFlightComponent>(Transform(ramp).GridUid, out var ship) ||
            ship.Sealed || !HasComp<CMUSericaGroundAssaultComponent>(ship.Surface))
            args.Cancel();
    }

    private void ImpactEffects(Entity<CMUSericaFlightComponent> ship, Vector2i site, TimeSpan now)
    {
        var data = ship.Comp;
        var center = new EntityCoordinates(data.Surface, site);
        // The arrival cue includes the gear settling interval before the horn.
        // Start it only after the survey, grid transfer and ramp release succeeded.
        data.HornEndsAt = now + _audio.GetAudioLength(_audio.ResolveSound(LandedHorn));
        PlayContact(SurfaceContact, center, SurfaceAudio(0));
        PlayContact(LandedHorn, center, SurfaceAudio(0));
        VentPressure(data, site);
        ShakeApproach(data, site, 10, 3);
        foreach (var nozzle in Nozzles)
            SpawnAttachedTo("CMUSericaVapor", center.Offset(nozzle + new Vector2(0.5f)));
        foreach (var deck in data.Decks)
        {
            // The well deck can already hear the surface impact after transfer.
            if (deck != ship.Owner)
            {
                var source = new EntityCoordinates(deck, Vector2.Zero);
                PlayContact(TouchdownSound, source, DeckAudio(0));
                PlayContact(LandedHorn, source, DeckAudio(0));
            }
            foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(new EntityCoordinates(deck, Vector2.Zero), 42))
            {
                if (Transform(mob).GridUid == deck && !_buckle.IsBuckled(mob))
                    _stun.TryKnockdown(mob.Owner, TimeSpan.FromSeconds(1));
            }
        }
    }

    private void PlayContact(SoundPathSpecifier cue, EntityCoordinates point, AudioParams settings)
    {
        if (_audio.PlayPvs(cue, point, settings) is { } sound)
            _pvs.AddSessionOverrides(sound.Entity, Robust.Shared.Player.Filter.BroadcastMap(Transform(point.EntityId).MapID));
    }

    private void LaunchEffects(Entity<CMUSericaFlightComponent> ship, Vector2i site)
    {
        var data = ship.Comp;
        var center = new EntityCoordinates(data.Surface, site);
        _audio.PlayPvs(LaunchSound, center, DeckAudio(0));
        ShakeApproach(data, site, 6, 2);
        VentPressure(data, site);
        foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(center, 34))
        {
            if (Transform(mob).GridUid == data.Surface)
                _stun.TryKnockdown(mob.Owner, TimeSpan.FromSeconds(2));
        }
    }

    private void SetRamps(EntityUid ship, bool open)
    {
        var ramps = EntityQueryEnumerator<CMUSericaRampComponent, TransformComponent>();
        while (ramps.MoveNext(out var ramp, out _, out var xform))
        {
            if (xform.GridUid != ship)
                continue;
            if (open)
                _doors.StartOpening(ramp);
            else
                _doors.StartClosing(ramp);
        }
    }

    private void DeploySentries(CMUSericaFlightComponent data, Vector2i site)
    {
        foreach (var side in new[] { -1, 1 })
        {
            Deploy(new Vector2i(15 * side, -5), new Vector2i(15 * side, 1), new Vector2i(side, 0));
            Deploy(new Vector2i(11 * side, 11), new Vector2i(6 * side, 11), Vector2i.Up);
        }

        void Deploy(Vector2i primary, Vector2i alternate, Vector2i outward)
        {
            foreach (var shoulder in new[] { primary, alternate })
            foreach (var offset in new[] { shoulder, shoulder + outward, shoulder - outward })
            {
                var position = new EntityCoordinates(data.Surface, site + offset + new Vector2(0.5f));
                if (!_turf.TryGetTileRef(position, out var tile) || _turf.IsTileBlocked(tile.Value, CollisionGroup.Impassable))
                    continue;
                var sentry = SpawnAttachedTo("RMCSentryDropship", position);
                _transform.SetWorldRotation(sentry, ((Vector2) outward).ToWorldAngle());
                data.Sentries.Add(sentry);
                return;
            }
        }
    }

    private void RemoveSentries(CMUSericaFlightComponent data)
    {
        foreach (var sentry in data.Sentries)
            QueueDel(sentry);
        data.Sentries.Clear();
    }
}
