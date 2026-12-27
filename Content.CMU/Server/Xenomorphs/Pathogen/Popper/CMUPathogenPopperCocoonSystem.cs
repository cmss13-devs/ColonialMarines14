using Content.Server.Chat.Managers;
using Content.Server.Ghost.Roles;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Ghost.Roles.Events;
using Content.Server.Ghost.Roles.Raffles;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.Damage;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Construction;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.Chat;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Popper;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Ghost;
using Content.Shared.Ghost.Components;
using Content.Shared.Ghost.Roles.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Xenomorphs.Pathogen.Popper;

public sealed partial class CMUPathogenPopperCocoonSystem : EntitySystem
{
    [Dependency] private readonly AreaSystem _area = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IChatManager _chat = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly GhostRoleSystem _ghostRole = default!;
    [Dependency] private readonly SharedXenoHiveSystem _hive = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedRMCDamageableSystem _rmcDamageable = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUPathogenPopperCocoonComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<CMUPathogenPopperCocoonComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<CMUPathogenPopperCocoonComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<CMUPathogenPopperCocoonComponent, GhostRoleRequestAttemptEvent>(OnCocoonGhostRoleAttempt);
        SubscribeLocalEvent<CMUPathogenPopperComponent, GhostRoleRequestAttemptEvent>(OnPopperGhostRoleAttempt);
        SubscribeLocalEvent<CMUPathogenPopperComponent, GhostRoleSpawnerUsedEvent>(OnPopperSpawnerUsed);
    }

    private void OnMapInit(Entity<CMUPathogenPopperCocoonComponent> ent, ref MapInitEvent args)
    {
        var now = _timing.CurTime;
        ent.Comp.State = CMUPathogenPopperCocoonState.Growing;
        ent.Comp.MatureAt = now + ent.Comp.GrowDuration;
        ent.Comp.NextHealAt = now + ent.Comp.HealInterval;
        ent.Comp.NextSlotSyncAt = now + ent.Comp.SlotSyncInterval;
        ent.Comp.DecayAt = null;
        _appearance.SetData(ent.Owner, CMUPathogenPopperCocoonVisuals.State, ent.Comp.State);
        Dirty(ent);
    }

    private void OnDamageChanged(Entity<CMUPathogenPopperCocoonComponent> ent, ref DamageChangedEvent args)
    {
        if (ent.Comp.State is not (CMUPathogenPopperCocoonState.Growing or CMUPathogenPopperCocoonState.Grown))
            return;

        var threshold = ent.Comp.State == CMUPathogenPopperCocoonState.Growing
            ? ent.Comp.GrowingHealth
            : ent.Comp.GrownHealth;

        if (_damageable.GetTotalDamage((ent.Owner, args.Damageable)) < threshold)
            return;

        KillCocoon(ent);
    }

    private void OnPopperGhostRoleAttempt(Entity<CMUPathogenPopperComponent> ent, ref GhostRoleRequestAttemptEvent args)
    {
        CheckPopperCooldown(ref args, TimeSpan.FromMinutes(3));
    }

    private void OnCocoonGhostRoleAttempt(Entity<CMUPathogenPopperCocoonComponent> ent, ref GhostRoleRequestAttemptEvent args)
    {
        if (ent.Comp.State != CMUPathogenPopperCocoonState.Grown)
        {
            args.Cancelled = true;
            return;
        }

        if (!CheckPopperCooldown(ref args, ent.Comp.GhostRoleCooldown))
            return;

        if (HasPopperSlot(ent))
            return;

        args.Cancelled = true;
        if (args.ExplicitRequest && args.Player.AttachedEntity is { } user)
        {
            _popup.PopupEntity(
                Loc.GetString("cmu-popper-cocoon-hive-cap"),
                user,
                user,
                PopupType.MediumCaution);
        }
    }

    private bool CheckPopperCooldown(ref GhostRoleRequestAttemptEvent ev, TimeSpan cooldown)
    {
        if (ev.Player.AttachedEntity is not { } user || !TryComp<GhostComponent>(user, out var ghost))
            return true;

        var remaining = cooldown - (_timing.RealTime - ghost.TimeOfDeath);
        if (remaining <= TimeSpan.Zero)
            return true;

        ev.Cancelled = true;
        if (ev.ExplicitRequest)
        {
            _popup.PopupEntity(
                Loc.GetString("cmu-popper-ghost-cooldown",
                    ("seconds", (int) Math.Ceiling(remaining.TotalSeconds))),
                user,
                user,
                PopupType.MediumCaution);
        }

        return false;
    }

    private void OnPopperSpawnerUsed(Entity<CMUPathogenPopperComponent> popper, ref GhostRoleSpawnerUsedEvent args)
    {
        if (!TryComp<CMUPathogenPopperCocoonComponent>(args.Spawner, out var cocoon))
            return;

        _hive.SetSameHive(args.Spawner, popper.Owner);
        MarkHatched((args.Spawner, cocoon), popper.Owner);
    }

    public void Mature(Entity<CMUPathogenPopperCocoonComponent> ent)
    {
        if (ent.Comp.State != CMUPathogenPopperCocoonState.Growing)
            return;

        ent.Comp.State = CMUPathogenPopperCocoonState.Grown;
        ent.Comp.NextSlotSyncAt = _timing.CurTime + ent.Comp.SlotSyncInterval;
        _appearance.SetData(ent.Owner, CMUPathogenPopperCocoonVisuals.State, ent.Comp.State);
        Dirty(ent);

        var spawner = EnsureComp<GhostRoleMobSpawnerComponent>(ent.Owner);
        spawner.Prototype = ent.Comp.PopperPrototype;
        spawner.DeleteOnSpawn = false;
        spawner.CurrentTakeovers = 0;
        spawner.AvailableTakeovers = 1;

        var ghostRole = EnsureComp<GhostRoleComponent>(ent.Owner);
        ghostRole.RoleName = "cmu-job-name-pathogen-popper";
        ghostRole.RoleDescription = "cmu-job-description-pathogen-popper";
        ghostRole.RaffleConfig = new GhostRoleRaffleConfig { Settings = "short" };

        var hasSlot = HasPopperSlot(ent);
        if (!hasSlot)
            _ghostRole.SetAvailable((ent.Owner, spawner), 0);

        if (hasSlot)
        {
            var areaName = GetAreaName(ent.Owner);
            var ghostMsg = Loc.GetString("cmu-popper-cocoon-grown-ghost", ("area", areaName));
            var ghostFilter = Filter.Empty().AddWhereAttachedEntity(HasComp<GhostComponent>);
            _chat.ChatMessageToManyFiltered(
                ghostFilter,
                ChatChannel.Notifications,
                ghostMsg,
                ghostMsg,
                EntityUid.Invalid,
                false,
                true,
                null);
        }
    }

    private void MarkHatched(Entity<CMUPathogenPopperCocoonComponent> ent, EntityUid popper)
    {
        if (ent.Comp.State == CMUPathogenPopperCocoonState.Hatched)
            return;

        ent.Comp.State = CMUPathogenPopperCocoonState.Hatched;
        ent.Comp.DecayAt = _timing.CurTime + ent.Comp.DecayDuration;
        _appearance.SetData(ent.Owner, CMUPathogenPopperCocoonVisuals.State, ent.Comp.State);
        Dirty(ent);

        RemCompDeferred<GhostRoleComponent>(ent.Owner);
        RemCompDeferred<GhostRoleMobSpawnerComponent>(ent.Owner);
        RemCompDeferred<XenoSecretionLimitedComponent>(ent.Owner);
        _physics.SetCanCollide(ent.Owner, false);

        _audio.PlayPvs(ent.Comp.HatchSound, ent.Owner);
        _popup.PopupEntity(
            Loc.GetString("cmu-popper-cocoon-hatched"),
            popper,
            PopupType.MediumCaution);

        SyncHiveCocoons(_hive.GetHive(ent.Owner)?.Owner);
    }

    private void KillCocoon(Entity<CMUPathogenPopperCocoonComponent> ent)
    {
        if (ent.Comp.State == CMUPathogenPopperCocoonState.Dead)
            return;

        ent.Comp.State = CMUPathogenPopperCocoonState.Dead;
        ent.Comp.DecayAt = _timing.CurTime + ent.Comp.DecayDuration;
        _appearance.SetData(ent.Owner, CMUPathogenPopperCocoonVisuals.State, ent.Comp.State);
        Dirty(ent);

        RemCompDeferred<GhostRoleComponent>(ent.Owner);
        RemCompDeferred<GhostRoleMobSpawnerComponent>(ent.Owner);
        RemCompDeferred<XenoSecretionLimitedComponent>(ent.Owner);
        _physics.SetCanCollide(ent.Owner, false);
    }

    public int CountLivePoppers(EntityUid? hive)
    {
        var count = 0;
        var query = EntityQueryEnumerator<CMUPathogenPopperComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (TerminatingOrDeleted(uid) || _mobState.IsDead(uid))
                continue;

            if (hive != null && _hive.GetHive(uid)?.Owner != hive)
                continue;

            count++;
        }

        return count;
    }

    public bool HasPopperSlot(Entity<CMUPathogenPopperCocoonComponent> ent)
    {
        var hive = _hive.GetHive(ent.Owner)?.Owner;
        return CountLivePoppers(hive) < ent.Comp.MaxPoppersPerHive;
    }

    private void SyncHiveCocoons(EntityUid? hive)
    {
        var query = EntityQueryEnumerator<CMUPathogenPopperCocoonComponent, GhostRoleMobSpawnerComponent>();
        while (query.MoveNext(out var uid, out var cocoon, out var spawner))
        {
            if (cocoon.State != CMUPathogenPopperCocoonState.Grown)
                continue;

            if (hive != null && _hive.GetHive(uid)?.Owner != hive)
                continue;

            var hasSlot = HasPopperSlot((uid, cocoon));
            _ghostRole.SetAvailable((uid, spawner), hasSlot ? 1 : 0);
        }
    }

    private string GetAreaName(EntityUid uid)
    {
        if (_area.TryGetArea(uid, out _, out var areaProto) && !string.IsNullOrWhiteSpace(areaProto.Name))
            return areaProto.Name;

        return Loc.GetString("cmu-popper-cocoon-unknown-area");
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUPathogenPopperCocoonComponent>();
        while (query.MoveNext(out var uid, out var cocoon))
        {
            switch (cocoon.State)
            {
                case CMUPathogenPopperCocoonState.Growing:
                    if (now >= cocoon.MatureAt)
                    {
                        Mature((uid, cocoon));
                        continue;
                    }

                    TryRegenerate((uid, cocoon), now);
                    break;

                case CMUPathogenPopperCocoonState.Grown:
                    TryRegenerate((uid, cocoon), now);

                    if (now >= cocoon.NextSlotSyncAt)
                    {
                        cocoon.NextSlotSyncAt = now + cocoon.SlotSyncInterval;
                        if (TryComp<GhostRoleMobSpawnerComponent>(uid, out var spawner))
                        {
                            var hasSlot = HasPopperSlot((uid, cocoon));
                            _ghostRole.SetAvailable((uid, spawner), hasSlot ? 1 : 0);
                        }
                    }

                    break;

                case CMUPathogenPopperCocoonState.Hatched:
                case CMUPathogenPopperCocoonState.Dead:
                    if (cocoon.DecayAt != null && now >= cocoon.DecayAt.Value)
                        QueueDel(uid);
                    break;
            }
        }
    }

    private void TryRegenerate(Entity<CMUPathogenPopperCocoonComponent> ent, TimeSpan now)
    {
        if (now < ent.Comp.NextHealAt)
            return;

        ent.Comp.NextHealAt = now + ent.Comp.HealInterval;

        if (!TryComp<DamageableComponent>(ent.Owner, out var damageable))
            return;

        if (_damageable.GetTotalDamage((ent.Owner, damageable)) <= FixedPoint2.Zero)
            return;

        var heal = -_rmcDamageable.DistributeTypesTotal((ent.Owner, damageable), ent.Comp.HealAmount);
        _damageable.TryChangeDamage(ent.Owner, heal);
    }

    private void OnExamine(Entity<CMUPathogenPopperCocoonComponent> ent, ref ExaminedEvent args)
    {
        if (!HasComp<GhostComponent>(args.Examiner) &&
            !(HasComp<XenoComponent>(args.Examiner) && _hive.FromSameHive(ent.Owner, args.Examiner)))
        {
            return;
        }

        switch (ent.Comp.State)
        {
            case CMUPathogenPopperCocoonState.Growing:
                var remaining = Math.Max(0, (int) Math.Ceiling((ent.Comp.MatureAt - _timing.CurTime).TotalSeconds));
                args.PushMarkup(Loc.GetString("cmu-popper-cocoon-examine-growing", ("seconds", remaining)));
                break;

            case CMUPathogenPopperCocoonState.Grown:
                var live = CountLivePoppers(_hive.GetHive(ent.Owner)?.Owner);
                args.PushMarkup(Loc.GetString("cmu-popper-cocoon-examine-grown",
                    ("current", live),
                    ("max", ent.Comp.MaxPoppersPerHive)));
                break;

            case CMUPathogenPopperCocoonState.Hatched:
                args.PushMarkup(Loc.GetString("cmu-popper-cocoon-examine-hatched"));
                break;

            case CMUPathogenPopperCocoonState.Dead:
                args.PushMarkup(Loc.GetString("cmu-popper-cocoon-examine-dead"));
                break;
        }
    }
}
