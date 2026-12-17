using Content.Server.Popups;
using Content.Shared._RMC14.Chat;
using Content.Shared.Administration.Logs;
using Content.Shared.CMU14.CorporateRelations;
using Content.Shared.Database;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Popups;
using Content.Shared.Roles.Jobs;
using Content.Shared.Verbs;

namespace Content.Server.CMU14.CorporateRelations;

/// <summary>
///     Internal Affairs auditors can suspend a site's Corporate Liaison while they investigate, and
///     reinstate them afterwards. A suspended Liaison has no access at all; the auditors, who hold
///     executive access and rank, run the site in the meantime.
/// </summary>
public sealed class CMUInternalAffairsSystem : EntitySystem
{
    [Dependency] private ISharedAdminLogManager _adminLog = default!;
    [Dependency] private SharedCMChatSystem _cmChat = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedMindSystem _mind = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private CMULiaisonSuspensionSystem _suspension = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<MindContainerComponent, GetVerbsEvent<Verb>>(OnGetVerbs);
    }

    /// <summary>
    ///     Whether <paramref name="auditor"/> may suspend or reinstate <paramref name="target"/>.
    /// </summary>
    public bool CanSuspend(EntityUid auditor, EntityUid target)
    {
        if (auditor == target || !TryComp<CMUInternalAffairsComponent>(auditor, out var ia))
            return false;

        return _mind.TryGetMind(target, out var mindId, out _) &&
               _jobs.MindTryGetJobId(mindId, out var job) &&
               job is { } jobId &&
               ia.SuspendableJobs.Contains(jobId.Id);
    }

    private void OnGetVerbs(Entity<MindContainerComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !CanSuspend(args.User, ent))
            return;

        var user = args.User;
        var target = ent.Owner;
        var suspended = _suspension.IsSuspended(target);
        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(suspended ? "cmu-liaison-reinstate-verb" : "cmu-liaison-suspend-verb"),
            Act = () =>
            {
                if (suspended)
                    Reinstate(user, target);
                else
                    Suspend(user, target);
            },
        });
    }

    public void Suspend(EntityUid auditor, EntityUid liaison)
    {
        if (!CanSuspend(auditor, liaison) || !_suspension.Suspend(liaison, Name(auditor)))
            return;

        _popup.PopupEntity(Loc.GetString("cmu-liaison-suspend-done", ("liaison", liaison)), liaison, auditor, PopupType.Medium);
        _popup.PopupEntity(Loc.GetString("cmu-liaison-suspended-notice"), liaison, liaison, PopupType.LargeCaution);
        _cmChat.ChatMessageToOne(Loc.GetString("cmu-liaison-suspended-message", ("auditor", auditor)), liaison);
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(auditor):auditor} suspended Corporate Liaison {ToPrettyString(liaison):liaison}");
    }

    public void Reinstate(EntityUid auditor, EntityUid liaison)
    {
        if (!CanSuspend(auditor, liaison) || !_suspension.Reinstate(liaison))
            return;

        _popup.PopupEntity(Loc.GetString("cmu-liaison-reinstate-done", ("liaison", liaison)), liaison, auditor, PopupType.Medium);
        _popup.PopupEntity(Loc.GetString("cmu-liaison-reinstated-notice"), liaison, liaison, PopupType.Large);
        _cmChat.ChatMessageToOne(Loc.GetString("cmu-liaison-reinstated-message", ("auditor", auditor)), liaison);
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(auditor):auditor} reinstated Corporate Liaison {ToPrettyString(liaison):liaison}");
    }
}
