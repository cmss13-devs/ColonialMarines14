using System.Diagnostics.CodeAnalysis;
using Content.Shared._RMC14.Marines.Roles.Ranks;
using Content.Shared.Access.Systems;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Roles.Ranks;

/// <summary>
///     Writes a person's rank onto the ID card they carry whenever it's set (at spawn, on promotion),
///     and reads rank back off whatever ID someone is carrying.
/// </summary>
public sealed class CMUIdCardRankSystem : EntitySystem
{
    [Dependency] private SharedIdCardSystem _idCard = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RankComponent, CMURankSetEvent>(OnRankSet);
        // A rank can be set before the starting gear, ID included, is handed out.
        SubscribeLocalEvent<RankComponent, StartingGearEquippedEvent>(OnStartingGear);
    }

    private void OnRankSet(Entity<RankComponent> ent, ref CMURankSetEvent args)
    {
        StampId(ent, args.Rank);
    }

    private void OnStartingGear(Entity<RankComponent> ent, ref StartingGearEquippedEvent args)
    {
        if (ent.Comp.Rank is { } rank)
            StampId(ent, rank);
    }

    /// <summary>
    ///     Issues the ID card <paramref name="holder"/> carries with <paramref name="rank"/> (none if null).
    /// </summary>
    public void StampId(EntityUid holder, ProtoId<RankPrototype>? rank)
    {
        if (!_idCard.TryFindIdCard(holder, out var card))
            return;

        var comp = EnsureComp<CMUIdCardRankComponent>(card);
        comp.Rank = rank;
        Dirty(card, comp);
    }

    /// <summary>
    ///     The rank on the ID card <paramref name="user"/> carries, if any.
    /// </summary>
    public bool TryGetIdRank(EntityUid user, [NotNullWhen(true)] out ProtoId<RankPrototype>? rank)
    {
        rank = null;
        if (!_idCard.TryFindIdCard(user, out var card) ||
            !TryComp<CMUIdCardRankComponent>(card, out var comp) ||
            comp.Rank is not { } cardRank)
        {
            return false;
        }

        rank = cardRank;
        return true;
    }
}
