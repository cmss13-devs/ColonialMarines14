using Content.Shared.Access.Components;
using Content.Shared.Examine;

namespace Content.Shared.CMU14.CorporateRelations;

/// <summary>
///     Strips suspended WY staff of all access: their ID, and anything else they carry, opens nothing.
/// </summary>
public sealed class CMUCorporateSuspensionSystem : EntitySystem
{
    public override void Initialize()
    {
        SubscribeLocalEvent<CMUCorporateSuspendedComponent, GetAdditionalAccessEvent>(OnGetAccess);
        SubscribeLocalEvent<CMUCorporateSuspendedComponent, ExaminedEvent>(OnExamined);
    }

    private void OnGetAccess(Entity<CMUCorporateSuspendedComponent> ent, ref GetAdditionalAccessEvent args)
    {
        args.Entities.Clear();
    }

    private void OnExamined(Entity<CMUCorporateSuspendedComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString("cmu-corporate-suspended-examine", ("by", ent.Comp.SuspendedBy)));
    }

    public bool IsSuspended(EntityUid target)
    {
        return HasComp<CMUCorporateSuspendedComponent>(target);
    }

    /// <summary>
    ///     Suspends <paramref name="target"/>. Returns false if they already were.
    /// </summary>
    public bool Suspend(EntityUid target, string by)
    {
        if (HasComp<CMUCorporateSuspendedComponent>(target))
            return false;

        var comp = AddComp<CMUCorporateSuspendedComponent>(target);
        comp.SuspendedBy = by;
        Dirty(target, comp);
        return true;
    }

    /// <summary>
    ///     Lifts a suspension, giving them their access back. Returns false if there was none.
    /// </summary>
    public bool Reinstate(EntityUid target)
    {
        return RemComp<CMUCorporateSuspendedComponent>(target);
    }
}
