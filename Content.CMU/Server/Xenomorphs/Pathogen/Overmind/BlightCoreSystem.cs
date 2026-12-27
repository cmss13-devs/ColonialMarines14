using Content.Server._RMC14.Announce;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Evolution;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Maturing;
using Content.Shared._RMC14.Xenonids.Name;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Archon;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Overmind;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Popper;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.StepTrigger.Systems;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Xenomorphs.Pathogen.Overmind;

public sealed partial class CMUBlightCoreSystem : EntitySystem
{
    [Dependency] private CMUXenoArchonSystem _archon = default!;
    [Dependency] private CMUXenoOvermindSystem _overmind = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;
    [Dependency] private SharedXenoNameSystem _xenoName = default!;
    [Dependency] private XenoEvolutionSystem _evolution = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private XenoAnnounceSystem _xenoAnnounce = default!;

    private const float JoinTimeBonusSeconds = 10f;
    private const float InitialVoteSeconds = 35f;
    private const float DamageAnnounceCooldownSeconds = 10f;

    private sealed class ActiveVote
    {
        public required Entity<HiveComponent> Hive;
        public TimeSpan EndsAt;
        public readonly Dictionary<EntityUid, int> CandidateVotes = new();
        public readonly Dictionary<EntityUid, EntityUid> Voters = new();
    }

    private readonly Dictionary<EntityUid, ActiveVote> _activeVotes = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUBlightCoreComponent, StepTriggeredOffEvent>(OnStep);
        SubscribeLocalEvent<CMUBlightCoreComponent, StepTriggerAttemptEvent>(OnStepTriggerAttempt);
        SubscribeLocalEvent<CMUBlightCoreComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<CMUBlightCoreComponent, BlightCoreAcceptMessage>(OnAccept);
        SubscribeLocalEvent<CMUBlightCoreComponent, BlightCoreDeclineMessage>(OnDecline);
        SubscribeLocalEvent<CMUBlightCoreComponent, CMUXenoBlightCoreDirectMergeDoAfterEvent>(OnDirectMergeDoAfter);
        SubscribeLocalEvent<XenoComponent, BlightCoreVoteMessage>(OnVoteCast);
        SubscribeLocalEvent<CMUXenoOvermindComponent, MobStateChangedEvent>(OnOvermindDeath);
        SubscribeLocalEvent<CMUBlightCoreComponent, EntityTerminatingEvent>(OnCoreDestroyed);
        SubscribeLocalEvent<CMUBlightCoreComponent, DamageChangedEvent>(OnCoreDamaged);
        SubscribeLocalEvent<CMUBlightCoreComponent, ComponentStartup>(OnCoreInit);
    }

    private void OnCoreInit(Entity<CMUBlightCoreComponent> core, ref ComponentStartup args)
    {
        if (_net.IsClient)
            return;

        if (core.Comp.CurrentOvermind != null)
            return;

        Timer.Spawn(0, () =>
        {
            if (TerminatingOrDeleted(core))
                return;

            if (core.Comp.CurrentOvermind != null)
                return;

            // Find pathogen hive directly instead of relying on HiveMemberComponent being set
            EntityUid? pathogenHive = null;
            var hiveQuery = EntityQueryEnumerator<HiveComponent, MetaDataComponent>();
            while (hiveQuery.MoveNext(out var hiveUid, out _, out var meta))
            {
                if (meta.EntityPrototype?.ID == "CMUPathogenHive")
                {
                    pathogenHive = hiveUid;
                    break;
                }
            }

            if (pathogenHive == null)
                return;

            var query = EntityQueryEnumerator<CMUXenoOvermindComponent, HiveMemberComponent>();
            while (query.MoveNext(out var overmindUid, out var overmindComp, out var member))
            {
                if (member.Hive != pathogenHive.Value)
                    continue;

                if (overmindComp.LinkedCore != null)
                    continue;

                overmindComp.LinkedCore = core.Owner;
                overmindComp.StrengthenAt ??= _timing.CurTime + overmindComp.StrengthensAfter;
                Dirty(overmindUid, overmindComp);
                core.Comp.CurrentOvermind = GetNetEntity(overmindUid);
                Dirty(core);
                break;
            }
        });
    }

    private void OnInteractHand(Entity<CMUBlightCoreComponent> core, ref InteractHandEvent args)
    {
        if (args.Handled)
            return;

        if (!CanBeginAscension(core, args.User))
            return;

        args.Handled = true;
        OpenAcceptPrompt(core, args.User);
    }

    private void OnStep(Entity<CMUBlightCoreComponent> core, ref StepTriggeredOffEvent args)
    {
        OpenAcceptPrompt(core, args.Tripper);
    }

    private void OpenAcceptPrompt(Entity<CMUBlightCoreComponent> core, EntityUid candidate)
    {
        if (!CanBeginAscension(core, candidate))
            return;

        if (_activeVotes.TryGetValue(core.Owner, out var vote) &&
            vote.CandidateVotes.ContainsKey(candidate))
            return;

        if (!_player.TryGetSessionByEntity(candidate, out var session))
            return;

        _ui.OpenUi(core.Owner, BlightCoreUiKey.Accept, session);
        _ui.SetUiState(core.Owner, BlightCoreUiKey.Accept, new BlightCoreBuiState
        {
            Core = GetNetEntity(core.Owner),
            EndsAt = _timing.CurTime + TimeSpan.FromSeconds(InitialVoteSeconds)
        });
    }

    private void OnStepTriggerAttempt(Entity<CMUBlightCoreComponent> core, ref StepTriggerAttemptEvent args)
    {
        if (!CanBeginAscension(core, args.Tripper))
            return;

        args.Continue = true;
    }

    private bool CanBeginAscension(Entity<CMUBlightCoreComponent> core, EntityUid candidate)
    {
        if (!CanStandForOvermind(candidate))
            return false;

        if (_hive.GetHive(candidate) is not { } xenoHive ||
            _hive.GetHive(core.Owner) is not { } coreHive ||
            xenoHive.Owner != coreHive.Owner)
        {
            return false;
        }

        if (_hive.HasHiveQueen(xenoHive))
            return false;

        if (core.Comp.CurrentOvermind is not null &&
            !TerminatingOrDeleted(GetEntity(core.Comp.CurrentOvermind.Value)))
        {
            return false;
        }

        return true;
    }

    public bool CanDirectMergeOvermind(EntityUid candidate, Entity<HiveComponent> hive)
    {
        if (HasComp<CMUXenoArchonComponent>(candidate))
            return true;

        if (TryComp(candidate, out ActorComponent? actor) &&
            TryComp(hive.Owner, out CMUPathogenHiveStateComponent? state) &&
            state.LastOvermindUserId == actor.PlayerSession.UserId)
        {
            return true;
        }

        return false;
    }

    private void OnAccept(EntityUid coreUid, CMUBlightCoreComponent comp, BlightCoreAcceptMessage msg)
    {
        var candidate = GetEntity(msg.Candidate);

        if (msg.Actor != candidate || !CanStandForOvermind(candidate) || _hive.GetHive(candidate) is not { } hive ||
            !_hive.FromSameHive(coreUid, candidate) ||
            (hive.Comp.Corrupted && !_evolution.CanCorruptedHiveEvolveToQueen(candidate, true)))
            return;

        if (_hive.HasHiveQueen(hive))
            return;

        if (comp.CurrentOvermind is { } existing && !TerminatingOrDeleted(GetEntity(existing)))
            return;

        // CMSS13 PR #13560: Archon or the previous Overmind directly merges with the Blight Core
        // via a 5-second do-after rather than waiting on a hive vote.
        if (CanDirectMergeOvermind(candidate, hive))
        {
            var doAfterArgs = new DoAfterArgs(
                EntityManager,
                candidate,
                comp.DirectMergeDuration,
                new CMUXenoBlightCoreDirectMergeDoAfterEvent(),
                coreUid,
                target: coreUid)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
                BlockDuplicate = true,
                NeedHand = false,
            };

            if (_doAfter.TryStartDoAfter(doAfterArgs))
            {
                _popup.PopupEntity(
                    Loc.GetString("cmu14-blight-core-direct-merge-start"),
                    candidate,
                    candidate,
                    PopupType.MediumCaution);
            }

            return;
        }

        // One ascension vote per hive, even when several blight cores stand in it.
        // Per-core votes share the per-xeno vote UI key and can crown two overminds.
        EntityUid voteCore = coreUid;
        if (!_activeVotes.TryGetValue(coreUid, out var vote))
        {
            foreach (var (otherCore, otherVote) in _activeVotes)
            {
                if (otherVote.Hive.Owner != hive.Owner)
                    continue;

                vote = otherVote;
                voteCore = otherCore;
                break;
            }
        }

        if (vote != null)
        {
            if (!vote.CandidateVotes.TryAdd(candidate, 0))
                return;

            vote.EndsAt += TimeSpan.FromSeconds(JoinTimeBonusSeconds);

            BroadcastVoteState(voteCore, vote);
            OpenVoteUiForHive(voteCore, hive);
            PopupToHive(hive, Loc.GetString("cmu14-blight-core-candidate-joined",
                ("name", Name(candidate))));
        }
        else
        {
            var newVote = new ActiveVote
            {
                Hive = hive,
                EndsAt = _timing.CurTime + TimeSpan.FromSeconds(InitialVoteSeconds)
            };

            newVote.CandidateVotes[candidate] = 0;
            _activeVotes[coreUid] = newVote;

            BroadcastVoteState(coreUid, newVote);
            OpenVoteUiForHive(coreUid, hive);

            PopupToHive(hive, Loc.GetString("cmu14-blight-core-vote-started",
                ("name", Name(candidate))));
        }
    }

    private void OnDirectMergeDoAfter(Entity<CMUBlightCoreComponent> core, ref CMUXenoBlightCoreDirectMergeDoAfterEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        var candidate = args.User;

        if (args.Cancelled)
        {
            if (!TerminatingOrDeleted(candidate))
            {
                _popup.PopupEntity(
                    Loc.GetString("cmu14-blight-core-direct-merge-cancelled"),
                    candidate,
                    candidate,
                    PopupType.SmallCaution);
            }

            return;
        }

        if (!CanBeginAscension(core, candidate) || _hive.GetHive(candidate) is not { } hive)
            return;

        if (hive.Comp.Corrupted && !_evolution.CanCorruptedHiveEvolveToQueen(candidate, true))
            return;

        if (!CanDirectMergeOvermind(candidate, hive))
            return;

        CancelActiveHiveVotes(hive);
        BecomeOvermind(core, candidate, hive);
    }

    private void CancelActiveHiveVotes(Entity<HiveComponent> hive)
    {
        List<EntityUid>? toRemove = null;
        foreach (var (coreUid, vote) in _activeVotes)
        {
            if (vote.Hive.Owner != hive.Owner)
                continue;

            toRemove ??= new List<EntityUid>();
            toRemove.Add(coreUid);
        }

        if (toRemove == null)
            return;

        foreach (var coreUid in toRemove)
        {
            _activeVotes.Remove(coreUid);
            CloseVoteUiForHive(coreUid, hive);
        }
    }

    private void OnDecline(EntityUid coreUid, CMUBlightCoreComponent comp, BlightCoreDeclineMessage msg)
    {
        // no-op
    }

    private void OnVoteCast(EntityUid voterEnt, XenoComponent _, BlightCoreVoteMessage msg)
    {
        EntityUid? coreUid = null;
        ActiveVote? vote = null;

        if (_hive.GetHive(voterEnt) is not { } voterHive)
            return;

        foreach (var (core, v) in _activeVotes)
        {
            if (v.Hive.Owner == voterHive.Owner)
            {
                coreUid = core;
                vote = v;
                break;
            }
        }

        if (coreUid == null || vote == null)
            return;

        var votedFor = GetEntity(msg.VotedFor);

        if (!vote.CandidateVotes.ContainsKey(votedFor))
            return;

        if (_hive.GetHive(voterEnt) is not { } hive ||
            hive.Owner != vote.Hive.Owner)
            return;

        if (vote.Voters.TryGetValue(voterEnt, out var previous))
        {
            if (previous == votedFor)
                return;
            vote.CandidateVotes[previous]--;
        }

        vote.Voters[voterEnt] = votedFor;
        vote.CandidateVotes[votedFor]++;

        BroadcastVoteState(coreUid.Value, vote);
    }

    private void BecomeOvermind(
        Entity<CMUBlightCoreComponent> core,
        EntityUid candidate,
        Entity<HiveComponent> hive)
    {
        var candidateName = Name(candidate);
        var previousCasteProto = Prototype(candidate);
        EntProtoId? previousCaste = previousCasteProto?.ID is { } protoId ? new EntProtoId(protoId) : (EntProtoId?) null;
        var previousCasteName = candidateName;
        var wasArchonMature = HasComp<CMUXenoArchonComponent>(candidate) && !HasComp<XenoMaturingComponent>(candidate);

        if (TryComp(candidate, out ActorComponent? actor))
        {
            var hiveState = EnsureComp<CMUPathogenHiveStateComponent>(hive.Owner);
            hiveState.LastOvermindUserId = actor.PlayerSession.UserId;
            Dirty(hive.Owner, hiveState);

            if (TryComp(candidate, out CMUXenoArchonComponent? archonComp))
                _archon.SaveKillsForUser((candidate, archonComp), hive.Owner, actor.PlayerSession.UserId);
        }

        // Anchor the Overmind's body at the Blight Core, matching PR #13560.
        _transform.SetCoordinates(candidate, Transform(core.Owner).Coordinates);

        var overmindEnt = _evolution.EvolveTo(candidate, core.Comp.OvermindPrototype);

        core.Comp.CurrentOvermind = GetNetEntity(overmindEnt);
        Dirty(core);

        var overmindComp = EnsureComp<CMUXenoOvermindComponent>(overmindEnt);
        overmindComp.LinkedCore = core.Owner;
        overmindComp.PreviousCaste = previousCaste;
        overmindComp.PreviousCasteName = previousCasteName;
        overmindComp.WasArchonMature = wasArchonMature;
        overmindComp.StrengthenAt = _timing.CurTime + overmindComp.StrengthensAfter;
        Dirty(overmindEnt, overmindComp);

        // Preserve the player's original xeno tag/rank on the Overmind without double-nesting the caste name
        _xenoName.TransferXenoName(candidate, overmindEnt);

        _hive.SetHiveQueen(overmindEnt, hive);

        PopupToHive(hive, Loc.GetString("cmu14-blight-core-overmind-ascended", ("name", candidateName)));

        _popup.PopupEntity(
            Loc.GetString("cmu14-blight-core-became-overmind"),
            overmindEnt,
            overmindEnt,
            PopupType.LargeCaution);
    }

    private void OnCoreDestroyed(Entity<CMUBlightCoreComponent> core, ref EntityTerminatingEvent args)
    {
        if (_net.IsClient)
            return;

        if (core.Comp.CurrentOvermind is not { } netOvermind)
            return;

        var overmind = GetEntity(netOvermind);
        if (TerminatingOrDeleted(overmind))
            return;

        if (_mobState.IsDead(overmind))
            return;

        if (_hive.GetHive(overmind) is not { } hive)
            return;

        // Check for another surviving blight core in the same hive
        EntityUid? replacementCore = null;
        var coreQuery = EntityQueryEnumerator<CMUBlightCoreComponent, HiveMemberComponent>();
        while (coreQuery.MoveNext(out var otherCoreUid, out _, out var member))
        {
            if (otherCoreUid == core.Owner || TerminatingOrDeleted(otherCoreUid))
                continue;

            if (member.Hive != hive.Owner)
                continue;

            replacementCore = otherCoreUid;
            break;
        }

        if (replacementCore is { } newCoreUid)
        {
            if (TryComp(overmind, out CMUXenoOvermindComponent? overmindComp))
            {
                overmindComp.LinkedCore = newCoreUid;
                Dirty(overmind, overmindComp);
            }

            if (TryComp(newCoreUid, out CMUBlightCoreComponent? newCoreComp))
            {
                newCoreComp.CurrentOvermind = GetNetEntity(overmind);
                Dirty(newCoreUid, newCoreComp);
            }

            PopupToHive(hive, Loc.GetString("cmu14-blight-core-destroyed-overmind-survives"));
            return;
        }

        // CMSS13 PR #13560 parity: destroying the last Blight Core ejects the Overmind back into its
        // previous caste instead of killing it outright.
        if (TryComp(overmind, out CMUXenoOvermindComponent? ejectComp))
        {
            PopupToHive(hive, Loc.GetString("cmu14-blight-core-destroyed-overmind-ejected"));
            _overmind.EjectOvermind((overmind, ejectComp), announceExit: false);
            return;
        }

        PopupToHive(hive, Loc.GetString("cmu14-blight-core-destroyed-overmind-died"));

        _mobState.ChangeMobState(overmind, MobState.Dead);
    }

    private void OnOvermindDeath(Entity<CMUXenoOvermindComponent> overmind, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        if (overmind.Comp.LinkedCore is { } coreUid && TryComp(coreUid, out CMUBlightCoreComponent? core))
        {
            core.CurrentOvermind = null;
            Dirty(coreUid, core);
        }

        if (_hive.GetHive(overmind.Owner) is { } hive)
            PopupToHive(hive, Loc.GetString("cmu14-blight-core-overmind-died"));
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient)
            return;

        var time = _timing.CurTime;

        if (_activeVotes.Count == 0)
            return;

        var expired = new List<EntityUid>();

        foreach (var (coreUid, vote) in _activeVotes)
        {
            if (time >= vote.EndsAt)
                expired.Add(coreUid);
        }

        foreach (var coreUid in expired)
        {
            ResolveVote(coreUid);
        }
    }

    private void ResolveVote(EntityUid coreUid)
    {
        if (!_activeVotes.Remove(coreUid, out var vote))
            return;

        CloseVoteUiForHive(coreUid, vote.Hive);

        if (!TryComp(coreUid, out CMUBlightCoreComponent? core))
            return;

        // Re-check the same preconditions a vote needs to start. An overmind crowned
        // while the vote ran makes it moot; crowning again would make a second overmind.
        if (core.CurrentOvermind is { } current &&
            !TerminatingOrDeleted(GetEntity(current)))
            return;

        if (_hive.HasHiveQueen(vote.Hive))
            return;

        EntityUid? winner = null;
        var bestVotes = -1;

        foreach (var (candidate, votes) in vote.CandidateVotes)
        {
            if (!CanStandForOvermind(candidate) || !_hive.FromSameHive(coreUid, candidate) ||
                (vote.Hive.Comp.Corrupted && !_evolution.CanCorruptedHiveEvolveToQueen(candidate, false)))
                continue;

            if (votes > bestVotes)
            {
                bestVotes = votes;
                winner = candidate;
            }
        }

        if (winner is not { } chosen)
            return;

        BecomeOvermind((coreUid, core), chosen, vote.Hive);
    }

    private bool CanStandForOvermind(EntityUid candidate)
    {
        return !TerminatingOrDeleted(candidate) && HasComp<XenoComponent>(candidate) &&
               !HasComp<CMUPathogenPopperComponent>(candidate) && !_mobState.IsDead(candidate);
    }

    private void PopupToHive(Entity<HiveComponent> hive, string message)
    {
        _xenoAnnounce.AnnounceToHive(EntityUid.Invalid, hive.Owner, message, hive.Comp.AnnounceSound, PopupType.Medium);
    }

    private void OpenVoteUiForHive(EntityUid coreUid, Entity<HiveComponent> hive)
    {
        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { } ent)
                continue;

            if (_hive.GetHive(ent) is not { } entHive || entHive.Owner != hive.Owner)
                continue;

            _ui.OpenUi(ent, BlightCoreUiKey.Vote, ent);
        }
    }

    private void BroadcastVoteState(EntityUid coreUid, ActiveVote vote)
    {
        var list = new List<BlightCoreVoteCandidate>();
        foreach (var (candidate, votes) in vote.CandidateVotes)
        {
            var name = Deleted(candidate) ? "???" : Name(candidate);
            list.Add(new BlightCoreVoteCandidate(GetNetEntity(candidate), name, votes));
        }

        var state = new BlightCoreVoteBuiState
        {
            Core = GetNetEntity(coreUid),
            EndsAt = vote.EndsAt,
            Candidates = list
        };

        var query = EntityQueryEnumerator<XenoComponent, HiveMemberComponent>();
        while (query.MoveNext(out var uid, out _, out var member))
        {
            if (member.Hive != vote.Hive.Owner)
                continue;

            _ui.SetUiState(uid, BlightCoreUiKey.Vote, state);
        }
    }

    private void CloseVoteUiForHive(EntityUid coreUid, Entity<HiveComponent> hive)
    {
        var query = EntityQueryEnumerator<XenoComponent, HiveMemberComponent>();
        while (query.MoveNext(out var uid, out _, out var member))
        {
            if (member.Hive != hive.Owner)
                continue;

            _ui.CloseUi(uid, BlightCoreUiKey.Vote);
        }
    }

    private void OnCoreDamaged(Entity<CMUBlightCoreComponent> core, ref DamageChangedEvent args)
    {
        if (_net.IsClient)
            return;

        if (args.DamageDelta == null || args.DamageDelta.GetTotal() <= 0)
            return;

        var now = _timing.CurTime;
        if (now - core.Comp.LastDamageAnnounceAt < TimeSpan.FromSeconds(DamageAnnounceCooldownSeconds))
            return;

        core.Comp.LastDamageAnnounceAt = now;

        if (_hive.GetHive(core.Owner) is not { } hive)
            return;

        PopupToHive(hive, Loc.GetString("cmu14-blight-core-under-attack"));
    }
}
