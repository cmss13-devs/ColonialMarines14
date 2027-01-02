using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server.Access.Components;
using Content.Server.Popups;
using Content.Shared._RMC14.Chat;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared.Access.Systems;
using Content.Shared.Administration.Logs;
using Content.Shared.CMU14.CorporateRelations;
using Content.Shared.Database;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Popups;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.UserInterface;
using Robust.Server.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.CorporateRelations;

/// <summary>
///     Internal Affairs auditors can suspend any WY staff on the site while they investigate, and
///     reinstate them afterwards, from their tablet. Suspended staff have no access at all; the
///     auditors, who hold executive access and rank, run the site in the meantime.
/// </summary>
public sealed class CMUInternalAffairsSystem : EntitySystem
{
    [Dependency] private ISharedAdminLogManager _adminLog = default!;
    [Dependency] private SharedCMChatSystem _cmChat = default!;
    [Dependency] private SharedIdCardSystem _idCard = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private CMUCorporateSuspensionSystem _suspension = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;

    /// <summary>
    ///     The round force whose staff Internal Affairs audits.
    /// </summary>
    public const string AuditedForce = "WY";

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUInternalAffairsTabletComponent, ActivatableUIOpenAttemptEvent>(OnOpenAttempt);
        SubscribeLocalEvent<CMUInternalAffairsTabletComponent, BoundUIOpenedEvent>(OnOpened);
        SubscribeLocalEvent<CMUInternalAffairsTabletComponent, CMUInternalAffairsSetSuspendedBuiMsg>(OnSetSuspended);
    }

    private void OnOpenAttempt(Entity<CMUInternalAffairsTabletComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (HasComp<CMUInternalAffairsComponent>(args.User))
            return;

        args.Cancel();
        if (!args.Silent)
            _popup.PopupEntity(Loc.GetString("cmu-ia-tablet-refuse"), ent, args.User);
    }

    private void OnOpened(Entity<CMUInternalAffairsTabletComponent> ent, ref BoundUIOpenedEvent args)
    {
        UpdateUi(ent);
    }

    private void OnSetSuspended(Entity<CMUInternalAffairsTabletComponent> ent, ref CMUInternalAffairsSetSuspendedBuiMsg args)
    {
        if (!TryGetEntity(args.Target, out var target))
            return;

        if (args.Suspend)
            Suspend(args.Actor, target.Value);
        else
            Reinstate(args.Actor, target.Value);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> is WY staff on the site that Internal Affairs can suspend:
    ///     anyone with a WY job, apart from the auditors' own team.
    /// </summary>
    public bool IsAuditable(EntityUid uid)
    {
        return !HasComp<CMUInternalAffairsComponent>(uid) &&
               TryGetJob(uid, out var job) &&
               job.RoundForce == AuditedForce;
    }

    /// <summary>
    ///     Someone's job: the one their mind holds, or, with no mind (nobody playing them yet, or
    ///     spawned in by an admin), the one on their ID card.
    /// </summary>
    private bool TryGetJob(EntityUid uid, [NotNullWhen(true)] out JobPrototype? job)
    {
        if (_mind.TryGetMind(uid, out var mindId, out _) && _jobs.MindTryGetJob(mindId, out job))
            return true;

        job = null;
        if (!_idCard.TryFindIdCard(uid, out var card))
            return false;

        var id = card.Comp.JobPrototype ?? CompOrNull<PresetIdCardComponent>(card)?.JobName;
        return id != null && _prototypes.TryIndex(id.Value, out job);
    }

    /// <summary>
    ///     Whether <paramref name="auditor"/> may suspend or reinstate <paramref name="target"/>.
    /// </summary>
    public bool CanSuspend(EntityUid auditor, EntityUid target)
    {
        return auditor != target && HasComp<CMUInternalAffairsComponent>(auditor) && IsAuditable(target);
    }

    /// <summary>
    ///     Every WY staff member Internal Affairs could suspend, by name.
    /// </summary>
    public List<CMUInternalAffairsStaff> GetStaff()
    {
        var staff = new List<CMUInternalAffairsStaff>();
        var query = EntityQueryEnumerator<MindContainerComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (!IsAuditable(uid) || !TryGetJob(uid, out var job))
                continue;

            staff.Add(new CMUInternalAffairsStaff(
                GetNetEntity(uid),
                Name(uid),
                job.LocalizedName,
                GetDepartment(uid, job.ID),
                _suspension.IsSuspended(uid)));
        }

        return staff.OrderBy(s => s.Name).ToList();
    }

    /// <summary>
    ///     The WY department someone works in: their squad (Corporate, Science, Security), or their
    ///     job's department if they have none.
    /// </summary>
    private string GetDepartment(EntityUid uid, string job)
    {
        if (TryComp<SquadMemberComponent>(uid, out var member) && member.Squad is { } squad && !TerminatingOrDeleted(squad))
            return Name(squad);

        return _jobs.TryGetPrimaryDepartment(job, out var department) || _jobs.TryGetDepartment(job, out department)
            ? Loc.GetString(department.Name)
            : Loc.GetString("cmu-ia-tablet-department-other");
    }

    public void Suspend(EntityUid auditor, EntityUid target)
    {
        if (!CanSuspend(auditor, target) || !_suspension.Suspend(target, Name(auditor)))
            return;

        _popup.PopupEntity(Loc.GetString("cmu-ia-suspend-done", ("target", target)), auditor, auditor, PopupType.Medium);
        _popup.PopupEntity(Loc.GetString("cmu-corporate-suspended-notice"), target, target, PopupType.LargeCaution);
        _cmChat.ChatMessageToOne(Loc.GetString("cmu-corporate-suspended-message", ("auditor", auditor)), target);
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(auditor):auditor} suspended {ToPrettyString(target):target} for Internal Affairs");
        UpdateAllUi();
    }

    public void Reinstate(EntityUid auditor, EntityUid target)
    {
        if (!CanSuspend(auditor, target) || !_suspension.Reinstate(target))
            return;

        _popup.PopupEntity(Loc.GetString("cmu-ia-reinstate-done", ("target", target)), auditor, auditor, PopupType.Medium);
        _popup.PopupEntity(Loc.GetString("cmu-corporate-reinstated-notice"), target, target, PopupType.Large);
        _cmChat.ChatMessageToOne(Loc.GetString("cmu-corporate-reinstated-message", ("auditor", auditor)), target);
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(auditor):auditor} reinstated {ToPrettyString(target):target} for Internal Affairs");
        UpdateAllUi();
    }

    private void UpdateAllUi()
    {
        var query = EntityQueryEnumerator<CMUInternalAffairsTabletComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_ui.IsUiOpen(uid, CMUInternalAffairsTabletUi.Key))
                UpdateUi((uid, comp));
        }
    }

    private void UpdateUi(Entity<CMUInternalAffairsTabletComponent> ent)
    {
        _ui.SetUiState(ent.Owner, CMUInternalAffairsTabletUi.Key, new CMUInternalAffairsTabletBuiState(GetStaff()));
    }
}
