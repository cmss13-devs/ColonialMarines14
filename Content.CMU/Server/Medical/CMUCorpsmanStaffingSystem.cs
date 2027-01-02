using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared.CMU14.Medical.Injuries.Trauma;
using Content.Shared.CMU14.Round.Roles;
using Content.Shared.GameTicking;
using Content.Shared.Roles;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Medical;

/// <summary>Round-start allocation and successful unique corpsman spawns for the GOVFOR station.</summary>
[RegisterComponent]
public sealed partial class CMUCorpsmanStaffingComponent : Component
{
    public int Slots;
    public readonly HashSet<NetUserId> Spawned = new();
}

[RegisterComponent]
public sealed partial class CMUCorpsmanCoverageComponent : Component
{
    public EntityUid Station;
}

public sealed partial class CMUCorpsmanStaffingSystem : EntitySystem
{
    [Dependency] private AuRoundSystem _round = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private StationJobsSystem _jobs = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RulePlayerSpawningEvent>(_ => SnapshotRoundStartSlots());
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnSpawn);
        SubscribeLocalEvent<CMUCorpsmanCoverageComponent, CMUInternalBleedChanceEvent>(OnBleedChance);
    }

    public void SnapshotRoundStartSlots()
    {
        if ((_round.SelectedPreset ?? _ticker.CurrentPreset ?? _ticker.Preset)?.ID != AuRoundSystem.DistressSignalPresetId)
            return;

        // AddJobsRule has applied platoon overrides and scaling. The lobby has not consumed any slots yet.
        var stations = EntityQueryEnumerator<StationJobsComponent>();
        while (stations.MoveNext(out var station, out var jobs))
        {
            if (HasComp<CMUCorpsmanStaffingComponent>(station))
                continue;

            var slots = 0;
            foreach (var (id, count) in _jobs.GetRoundStartJobs(station, jobs))
            {
                if (count is > 0 && _prototypes.Index(id) is { RoundSide: RoundJobSide.Govfor, RoundRole: "PlatoonCorpsman" })
                    slots += count.Value;
            }

            if (slots > 0)
                EnsureComp<CMUCorpsmanStaffingComponent>(station).Slots = slots;
        }
    }

    private void OnSpawn(PlayerSpawnCompleteEvent args)
    {
        RecordSpawn(args.Station, args.Mob, args.JobId, args.Player.UserId);
    }

    public void RecordSpawn(EntityUid station, EntityUid mob, string? jobId, NetUserId player)
    {
        if (!TryComp(station, out CMUCorpsmanStaffingComponent? staffing) ||
            staffing.Spawned.Count >= staffing.Slots ||
            jobId == null || !_prototypes.TryIndex<JobPrototype>(jobId, out var job) ||
            job.RoundSide != RoundJobSide.Govfor)
            return;

        // Late joins can finish staffing the round. Death, logout and respawning cannot reopen or stack relief.
        if (job.RoundRole == "PlatoonCorpsman")
            staffing.Spawned.Add(player);

        EnsureComp<CMUCorpsmanCoverageComponent>(mob).Station = station;
    }

    private void OnBleedChance(Entity<CMUCorpsmanCoverageComponent> ent, ref CMUInternalBleedChanceEvent args)
    {
        if (TryComp(ent.Comp.Station, out CMUCorpsmanStaffingComponent? staffing) && staffing.Slots > 0)
            args.Multiplier *= 0.5f + 0.5f * Math.Min(1f, (float) staffing.Spawned.Count / staffing.Slots);
    }
}
