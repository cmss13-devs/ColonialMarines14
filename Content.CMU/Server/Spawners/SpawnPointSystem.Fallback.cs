using System;
using System.Collections.Generic;
using Content.Server.CMU14.Round;
using Content.Server.Hands.Systems;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Content.Shared.Roles;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

// ReSharper disable once CheckNamespace
namespace Content.Server.Spawners.EntitySystems;

public sealed partial class SpawnPointSystem
{
    [Dependency] private HandsSystem _hands = default!;

    private static bool IsCMUMobJob(ProtoId<JobPrototype> job)
        => job.Id is "AU14JobMobGoon" or "AU14JobMobBoss";

    // Only Shepherds Pride (map id "Sheperds"), Stable Garrison Redux, and Hope's Retreat
    // receive CMU mob job/spawn behavior. Every other map is left untouched.
    private static bool IsCMUMobSpawnMap(string? mapId)
        => mapId is not null
        && (mapId.Equals("Sheperds", StringComparison.OrdinalIgnoreCase)
            || mapId.Equals("StableGarrisonRedux", StringComparison.OrdinalIgnoreCase)
            || mapId.Equals("hopesretreat", StringComparison.OrdinalIgnoreCase));

    // the job's own marker isn't on this station's map (prey presets, odd planets, ship jobs on a
    // planet round). try that job's marker anywhere, then any job or late-join marker on the
    // player's station, then any spawn point at all, picked at random so nobody stacks on one tile
    private void CMUCollectFallbackSpawns(ProtoId<JobPrototype>? job, EntityUid? station, List<EntityCoordinates> into)
    {
        if (job != null)
        {
            var jobPoints = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
            while (jobPoints.MoveNext(out var uid, out var spawnPoint, out var xform))
            {
                if (xform.MapID != MapId.Nullspace &&
                    spawnPoint.SpawnType == SpawnPointType.Job &&
                    (spawnPoint.Job == job || CMUTakesJob(uid, job)))
                {
                    into.Add(xform.Coordinates);
                }
            }

            if (into.Count > 0)
                return;
        }

        if (station != null)
        {
            var stationPoints = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
            while (stationPoints.MoveNext(out var uid, out var spawnPoint, out var xform))
            {
                if (xform.MapID != MapId.Nullspace &&
                    spawnPoint.SpawnType != SpawnPointType.Observer &&
                    _stationSystem.GetOwningStation(uid, xform) == station)
                {
                    into.Add(xform.Coordinates);
                }
            }

            if (into.Count > 0)
                return;
        }

        var anyPoints = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        while (anyPoints.MoveNext(out _, out var spawnPoint, out var xform))
        {
            if (xform.MapID != MapId.Nullspace && spawnPoint.SpawnType != SpawnPointType.Observer)
                into.Add(xform.Coordinates);
        }
    }

    // cmu edit start: a spawn point can take jobs besides its own, like detectives at the deputy spawns.
    // CMU mob extra jobs only take effect on Shepherds Pride, Stable Garrison Redux, and Hope's Retreat;
    // other maps are intentionally left unaltered.
    private bool CMUTakesJob(EntityUid spawnPoint, Robust.Shared.Prototypes.ProtoId<Content.Shared.Roles.JobPrototype>? job)
    {
        if (job == null ||
            !TryComp(spawnPoint, out Content.Shared.CMU14.Spawners.CMUSpawnPointExtraJobsComponent? extra) ||
            !extra.Jobs.Contains(job.Value))
        {
            return false;
        }

        if (!IsCMUMobJob(job.Value))
            return true;

        return IsCMUMobSpawnMap(_auRoundSystem.GetSelectedPlanet()?.MapId);
    }
    // cmu edit end

    private bool HasCMUMobBossSpawn(EntityUid station)
    {
        var points = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        while (points.MoveNext(out var uid, out var spawnPoint, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            if (_stationSystem.GetOwningStation(uid, xform) != station)
                continue;

            if (spawnPoint.SpawnType == SpawnPointType.Job
                && spawnPoint.Job?.Id == "AU14JobMobBoss")
                return true;
        }

        return false;
    }

    private bool TrySpawnCMUMobBossFallback(PlayerSpawningEvent args)
    {
        if (args.Job?.Id != "AU14JobMobBoss")
            return false;

        if (args.Station is not { } station)
            return false;

        if (!IsCMUMobSpawnMap(_auRoundSystem.GetSelectedPlanet()?.MapId))
            return false;

        // A mapped mob boss spawn point exists; let normal spawn logic use it.
        if (HasCMUMobBossSpawn(station))
            return false;

        // No mapped mob boss spawn point: default to a civilian colonist spawn point.
        var colonistSpots = new List<(EntityUid SpawnPoint, EntityCoordinates Coordinates)>();
        var points = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        while (points.MoveNext(out var uid, out var spawnPoint, out var xform))
        {
            if (xform.MapID == MapId.Nullspace)
                continue;

            if (_stationSystem.GetOwningStation(uid, xform) != station)
                continue;

            if (spawnPoint.SpawnType == SpawnPointType.Job
                && spawnPoint.Job?.Id == "AU14JobCivilianColonist")
                colonistSpots.Add((uid, xform.Coordinates));
        }

        if (colonistSpots.Count == 0)
            return false;

        var chosen = _random.Pick(colonistSpots);
        var mob = _stationSpawning.SpawnPlayerMob(chosen.Coordinates, args.Job, args.HumanoidCharacterProfile, station);
        if (mob == EntityUid.Invalid)
            return false;

        // Mob boss starts with the drug dealer's drug backpack when defaulting to a colonist spawn point.
        var item = Spawn("CMUDrugDealerDrugBackpack", Transform(mob).Coordinates);
        if (!_hands.TryPickupAnyHand(mob, item))
            Del(item);

        Log.Warning($"[SpawnPointSystem] No CMU mob boss spawn point on station {ToPrettyString(station)}; " +
                    $"spawning Mob Boss on civilian colonist spawn point {chosen.Coordinates}.");
        args.SpawnResult = mob;
        return true;
    }
}
