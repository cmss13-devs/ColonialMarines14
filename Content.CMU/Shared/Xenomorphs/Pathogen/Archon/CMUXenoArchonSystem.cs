using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Announce;
using Content.Shared._RMC14.Xenonids.Evolution;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Maturing;
using Content.Shared._RMC14.Xenonids.ScissorCut;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Archon;

public sealed partial class CMUXenoArchonSystem : EntitySystem
{
    [Dependency] private SharedXenoAnnounceSystem _announce = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly EntProtoId ArchonPrototype = "CMU14XenoArchon";
    private static readonly ProtoId<DamageTypePrototype> SlashType = "Slash";
    private static readonly ProtoId<DamageTypePrototype> PiercingType = "Piercing";

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUXenoArchonComponent, HiveChangedEvent>(OnHiveChanged);
        SubscribeLocalEvent<CMUXenoArchonComponent, NewXenoEvolvedEvent>(OnNewArchonEvolved);
        SubscribeLocalEvent<CMUXenoArchonComponent, PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<CMUXenoArchonComponent, MeleeHitEvent>(OnMeleeHit);
        SubscribeLocalEvent<CMUXenoArchonComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<XenoScissorCutComponent, ComponentStartup>(OnScissorCutStartup);
        SubscribeLocalEvent<MobStateChangedEvent>(OnGlobalMobStateChanged);
        SubscribeLocalEvent<CMUAttemptXenoEvolveEvent>(OnAttemptXenoEvolve);
    }

    private void OnScissorCutStartup(Entity<XenoScissorCutComponent> ent, ref ComponentStartup args)
    {
        if (!TryComp(ent.Owner, out CMUXenoArchonComponent? archon))
            return;

        var unlocked = archon.Kills >= archon.SavageSlowUnlockKills;
        if (ent.Comp.AlwaysSlows != unlocked)
        {
            ent.Comp.AlwaysSlows = unlocked;
            Dirty(ent);
        }
    }

    private void OnPlayerAttached(Entity<CMUXenoArchonComponent> archon, ref PlayerAttachedEvent args)
    {
        if (_net.IsClient)
            return;

        if (_hive.GetHive(archon.Owner) is not { } hive)
            return;

        TryRestoreSavedKills(archon, hive.Owner);
        TryRecordInitialOvermindClaimant(archon, hive.Owner);
    }

    private void OnHiveChanged(Entity<CMUXenoArchonComponent> archon, ref HiveChangedEvent args)
    {
        if (_net.IsClient || args.Hive is not { } hive)
            return;

        TryRestoreSavedKills(archon, hive.Owner);
        TryRecordInitialOvermindClaimant(archon, hive.Owner);
        TryAnnounceBirth(archon, hive);
    }

    private void OnNewArchonEvolved(Entity<CMUXenoArchonComponent> archon, ref NewXenoEvolvedEvent args)
    {
        if (_net.IsClient)
            return;

        if (_hive.GetHive(archon.Owner) is not { } hive)
            return;

        TryRestoreSavedKills(archon, hive.Owner);
        TryAnnounceBirth(archon, hive);
    }

    private void TryAnnounceBirth(Entity<CMUXenoArchonComponent> archon, Entity<HiveComponent> hive)
    {
        if (archon.Comp.AnnouncedBirth || _mobState.IsDead(archon))
            return;

        archon.Comp.AnnouncedBirth = true;
        Dirty(archon);

        _announce.AnnounceToHive(
            archon.Owner,
            hive.Owner,
            Loc.GetString(archon.Comp.BirthAnnouncement),
            hive.Comp.AnnounceSound,
            PopupType.LargeCaution);
    }

    private void TryRecordInitialOvermindClaimant(Entity<CMUXenoArchonComponent> archon, EntityUid hiveUid)
    {
        if (!TryComp(archon, out ActorComponent? actor))
            return;

        var state = EnsureComp<CMUPathogenHiveStateComponent>(hiveUid);
        if (state.LastOvermindUserId == null)
        {
            state.LastOvermindUserId = actor.PlayerSession.UserId;
        }
    }

    private void TryRestoreSavedKills(Entity<CMUXenoArchonComponent> archon, EntityUid hiveUid)
    {
        if (!TryComp(archon, out ActorComponent? actor))
            return;

        if (!TryComp(hiveUid, out CMUPathogenHiveStateComponent? state))
            return;

        if (!state.SavedArchonKills.Remove(actor.PlayerSession.UserId, out var savedKills) || savedKills <= 0)
            return;

        SetKills(archon, savedKills, notifyUnlock: false);
    }

    public void SaveKillsForUser(Entity<CMUXenoArchonComponent> archon, EntityUid hiveUid, NetUserId userId)
    {
        if (archon.Comp.Kills <= 0)
            return;

        var state = EnsureComp<CMUPathogenHiveStateComponent>(hiveUid);
        state.SavedArchonKills[userId] = Math.Clamp(archon.Comp.Kills, 0, archon.Comp.MaxKills);
    }

    private void OnMeleeHit(Entity<CMUXenoArchonComponent> archon, ref MeleeHitEvent args)
    {
        if (!args.IsHit || args.HitEntities.Count == 0)
            return;

        var hitYautja = false;
        foreach (var target in args.HitEntities)
        {
            if (HasComp<YautjaComponent>(target))
            {
                hitYautja = true;
                break;
            }
        }

        // CMSS13 archon.dm: Yautja 1.5x multiplier applies before flat +kills bonus.
        // Preserve Archon's Slash (claws) / Piercing (Spike Lash) wound focus instead of diluting into Blunt.
        var slash = args.BaseDamage.DamageDict.GetValueOrDefault(SlashType);
        var piercing = args.BaseDamage.DamageDict.GetValueOrDefault(PiercingType);
        var bonusType = piercing > slash ? PiercingType : SlashType;

        if (_prototypes.TryIndex(bonusType, out var damageType))
        {
            if (hitYautja && archon.Comp.YautjaMeleeMultiplier > 1f)
            {
                var extraTotal = args.BaseDamage.GetTotal() * (archon.Comp.YautjaMeleeMultiplier - 1f);
                if (extraTotal > FixedPoint2.Zero)
                    args.BonusDamage += new DamageSpecifier(damageType, extraTotal);
            }

            if (archon.Comp.Kills > 0)
            {
                args.BonusDamage += new DamageSpecifier(damageType, archon.Comp.Kills);
            }
        }
    }

    private void OnGlobalMobStateChanged(MobStateChangedEvent ev)
    {
        if (_net.IsClient)
            return;

        if (ev.OldMobState == MobState.Dead || ev.NewMobState != MobState.Dead)
            return;

        // Archon death starts the 10-minute Archon evolution lockout for its hive.
        if (TryComp(ev.Target, out CMUXenoArchonComponent? deadArchon) &&
            _hive.GetHive(ev.Target) is { } deadHive)
        {
            var state = EnsureComp<CMUPathogenHiveStateComponent>(deadHive.Owner);
            state.LastArchonDeath = _timing.CurTime;
            state.ArchonDeathCooldown = deadArchon.DeathCooldown;
            Dirty(deadHive.Owner, state);
        }

        // Credit kills made by a mature, living Archon against hostile mobs.
        if (ev.Origin is not { } killer ||
            killer == ev.Target ||
            !TryComp(killer, out CMUXenoArchonComponent? killerArchon) ||
            HasComp<XenoMaturingComponent>(killer))
        {
            return;
        }

        if (_hive.FromSameHive(killer, ev.Target))
            return;

        if (_hive.GetHive(killer) is { } killerHive && _hive.IsAllyOfHive(ev.Target, killerHive.Owner))
            return;

        RegisterKill((killer, killerArchon));
    }

    public void RegisterKill(Entity<CMUXenoArchonComponent> archon)
    {
        if (archon.Comp.Kills >= archon.Comp.MaxKills)
            return;

        SetKills(archon, archon.Comp.Kills + 1, notifyUnlock: true);
    }

    public void SetKills(Entity<CMUXenoArchonComponent> archon, int kills, bool notifyUnlock = false)
    {
        var clamped = Math.Clamp(kills, 0, archon.Comp.MaxKills);
        var wasUnlocked = archon.Comp.Kills >= archon.Comp.SavageSlowUnlockKills;

        archon.Comp.Kills = clamped;
        Dirty(archon);

        var isUnlocked = clamped >= archon.Comp.SavageSlowUnlockKills;
        if (TryComp(archon, out XenoScissorCutComponent? scissorCut) && scissorCut.AlwaysSlows != isUnlocked)
        {
            scissorCut.AlwaysSlows = isUnlocked;
            Dirty(archon, scissorCut);
        }

        if (notifyUnlock && !wasUnlocked && isUnlocked && _net.IsServer)
        {
            _popup.PopupEntity(
                Loc.GetString("cmu-archon-savage-empowered"),
                archon,
                archon,
                PopupType.LargeCaution);
        }
    }

    private void OnExamined(Entity<CMUXenoArchonComponent> archon, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(
            "cmu-archon-examine-kills",
            ("kills", archon.Comp.Kills),
            ("max", archon.Comp.MaxKills)));
    }

    private void OnAttemptXenoEvolve(ref CMUAttemptXenoEvolveEvent args)
    {
        if (args.Cancelled || args.Choice != ArchonPrototype)
            return;

        if (_hive.GetHive(args.Xeno) is not { } hive ||
            !TryComp(hive.Owner, out CMUPathogenHiveStateComponent? state) ||
            state.LastArchonDeath is not { } lastDeath)
        {
            return;
        }

        var availableAt = lastDeath + state.ArchonDeathCooldown;
        var now = _timing.CurTime;
        if (now >= availableAt)
            return;

        args.Cancelled = true;
        if (!args.DoPopup)
            return;

        var left = availableAt - now;
        var msg = left.Minutes > 0
            ? Loc.GetString("cmu-archon-evolution-cooldown-minutes", ("minutes", left.Minutes), ("seconds", left.Seconds))
            : Loc.GetString("cmu-archon-evolution-cooldown-seconds", ("seconds", left.Seconds));

        _popup.PopupEntity(msg, args.Xeno, args.Xeno, PopupType.MediumCaution);
    }
}
