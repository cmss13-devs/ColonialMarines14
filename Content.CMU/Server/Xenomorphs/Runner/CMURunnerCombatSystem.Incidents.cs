using System.Linq;
using System.Text;
using System.Text.Json;
using Content.Server.GameTicking;
using Content.Shared.Mobs;
using Robust.Shared.ContentPack;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.CMU14.Xenomorphs.Runner;

[Flags]
internal enum XenoIncident
{
    None = 0,
    DeathWithoutHit = 1,
    DeathRetreating = 2,
    UnansweredFire = 4,
    RollUnderFire = 8,
    Reversing = 16,
    Stalled = 32,
    FailedAbility = 64,
}

public sealed partial class CMURunnerCombatSystem
{
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private IResourceManager _resources = default!;
    private static readonly ResPath IncidentDirectory = new("/cmu-xeno-diagnostics");
    private static readonly XenoIncident[] IncidentKinds = Enum.GetValues<XenoIncident>();
    private readonly Queue<(NetEntity Id, string Summary)> _incidentSummaries = new();
    private readonly StringBuilder _incidentBuffer = new();
    private TimeSpan _nextIncidentFlush, _nextIncidentWarning;
    private int _incidentRound = -1;
    private int _retentionRound = -1;

    public IEnumerable<string> RecentIncidents(NetEntity? id) =>
        _incidentSummaries.Where(s => id == null || s.Id == id).TakeLast(50).Select(s => s.Summary);

    // Capture death at the native transition. The combat loop stops at
    // critical, sometimes well before death or immediate removal.
    private void OnTraceState(Entity<CMURunnerCombatComponent> ent, ref MobStateChangedEvent args)
    {
        if (HasComp<ActorComponent>(ent.Owner)) return;
        var brain = ent.Comp;
        if (args.NewMobState == MobState.Alive)
        {
            brain.DownDuringExit = false;
            return;
        }
        brain.DownDuringExit |= brain.Disengaging || brain.EscapePoint != null ||
            CompOrNull<CMUCasteCoordinationComponent>(ent.Owner)?.Withdrawing == true;
        if (args.NewMobState != MobState.Dead) return;
        if (brain.DamageEvents == 0) brain.PendingIncidents |= XenoIncident.DeathWithoutHit;
        if (brain.DownDuringExit) brain.PendingIncidents |= XenoIncident.DeathRetreating;
        if (brain.PendingIncidents != 0) TraceDecision(ent.Owner, brain, _time.CurTime, false);
        // Dead NPC bodies may stay on the map until the end of the round.
        brain.RecentSamples.Clear();
        brain.RecentSamples.TrimExcess();
    }

    private void RecordIncidents(CMURunnerCombatComponent brain, DecisionSample sample, TimeSpan now)
    {
        // Per-fighter history remains useful in a large pack even after
        // the global interactive trace has wrapped.
        var samples = brain.RecentSamples;
        while (samples.TryPeek(out var oldest) && (samples.Count >= 84 || sample.Time - oldest.Time > 20))
            samples.Dequeue();
        samples.Enqueue(sample);
        if (brain.PendingIncidents == 0) return;
        var events = brain.PendingIncidents;
        brain.PendingIncidents = XenoIncident.None;
        foreach (var kind in IncidentKinds)
        {
            if ((events & kind) == 0 || kind is XenoIncident.DeathRetreating or XenoIncident.DeathWithoutHit) continue;
            if (brain.NextIncident.GetValueOrDefault(kind) > now)
                events &= ~kind;
            else
                brain.NextIncident[kind] = now + TimeSpan.FromSeconds(15);
        }
        if (events == 0) return;
        var round = _ticker.RoundId;
        if (round != _incidentRound)
        {
            FlushIncidents();
            if (_incidentBuffer.Length != 0) return;
            _incidentRound = round;
        }
        var summary = FormattableString.Invariant(
            $"round={round} t={sample.Time:F2} id={sample.Id} {sample.Caste} at={sample.At} {events} hits={brain.DamageEvents} claws={sample.Claws} counters={sample.Counters} reason={sample.Reason}");
        if (_incidentSummaries.Count >= 256) _incidentSummaries.Dequeue();
        _incidentSummaries.Enqueue((sample.Id, summary));
        if (_incidentBuffer.Length >= 2_000_000) return;
        _incidentBuffer.AppendLine(JsonSerializer.Serialize(new
        {
            round, time = sample.Time, id = sample.Id.ToString(), caste = sample.Caste,
            incidents = events.ToString(), hits = brain.DamageEvents, summary,
            samples = samples.Select(s => s.ToString()),
        }));
    }

    public override void Shutdown()
    {
        FlushIncidents();
        base.Shutdown();
    }

    private void FlushIncidents()
    {
        if (_incidentBuffer.Length == 0) return;
        var now = _time.CurTime;
        _nextIncidentFlush = now + TimeSpan.FromSeconds(3);
        try
        {
            var data = _resources.UserData;
            data.CreateDir(IncidentDirectory);
            data.AppendAllText(IncidentDirectory / $"round-{_incidentRound}.jsonl", _incidentBuffer.ToString());
            _incidentBuffer.Clear();
            if (_retentionRound == _incidentRound) return;
            _retentionRound = _incidentRound;
            // Same retention as the expedition journal, in a separate directory.
            var previous = new List<int>();
            foreach (var name in data.DirectoryEntries(IncidentDirectory))
                if (name.Length > 12 && int.TryParse(name.AsSpan(6, name.Length - 12), out var id) &&
                    id >= 0 && id != _incidentRound && name == $"round-{id}.jsonl")
                    previous.Add(id);
            foreach (var old in previous.OrderDescending().Skip(29))
                data.Delete(IncidentDirectory / $"round-{old}.jsonl");
        }
        catch (Exception e)
        {
            if (now < _nextIncidentWarning) return;
            _nextIncidentWarning = now + TimeSpan.FromMinutes(1);
            Log.Warning($"Could not archive xeno incidents for round {_incidentRound}: {e.Message}");
        }
    }
}
