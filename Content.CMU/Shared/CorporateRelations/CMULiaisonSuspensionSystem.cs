using Content.Shared.Access.Components;
using Content.Shared.Examine;

namespace Content.Shared.CMU14.CorporateRelations;

/// <summary>
///     Strips a suspended Liaison of all access: their ID, and anything else they carry, opens nothing.
/// </summary>
public sealed class CMULiaisonSuspensionSystem : EntitySystem
{
    public override void Initialize()
    {
        SubscribeLocalEvent<CMULiaisonSuspendedComponent, GetAdditionalAccessEvent>(OnGetAccess);
        SubscribeLocalEvent<CMULiaisonSuspendedComponent, ExaminedEvent>(OnExamined);
    }

    private void OnGetAccess(Entity<CMULiaisonSuspendedComponent> ent, ref GetAdditionalAccessEvent args)
    {
        args.Entities.Clear();
    }

    private void OnExamined(Entity<CMULiaisonSuspendedComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString("cmu-liaison-suspended-examine", ("by", ent.Comp.SuspendedBy)));
    }

    public bool IsSuspended(EntityUid liaison)
    {
        return HasComp<CMULiaisonSuspendedComponent>(liaison);
    }

    /// <summary>
    ///     Suspends <paramref name="liaison"/>. Returns false if they already were.
    /// </summary>
    public bool Suspend(EntityUid liaison, string by)
    {
        if (HasComp<CMULiaisonSuspendedComponent>(liaison))
            return false;

        var comp = AddComp<CMULiaisonSuspendedComponent>(liaison);
        comp.SuspendedBy = by;
        Dirty(liaison, comp);
        return true;
    }

    /// <summary>
    ///     Lifts a suspension, giving the Liaison their access back. Returns false if there was none.
    /// </summary>
    public bool Reinstate(EntityUid liaison)
    {
        return RemComp<CMULiaisonSuspendedComponent>(liaison);
    }
}
