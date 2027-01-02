using Content.Shared._RMC14.Communications;
using Content.Shared._RMC14.Xenonids.Weeds;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

// ReSharper disable CheckNamespace
namespace Content.Shared._RMC14.Xenonids.ManageHive.Boons;

public sealed partial class HiveBoonSystem
{
    // BUG-1899: count only live, non-queued pylons; for tower-backed pylons verify the tower is
    // still broken and xeno-controlled and never count the same tower twice.
    private int CountActiveHivePylons(EntityUid hiveMember)
    {
        var pylons = 0;
        HashSet<EntityUid>? seenTowers = null;
        var pylonQuery = EntityQueryEnumerator<HivePylonComponent>();
        while (pylonQuery.MoveNext(out var pylonId, out var pylon))
        {
            if (TerminatingOrDeleted(pylonId) || EntityManager.IsQueuedForDeletion(pylonId))
                continue;

            if (!_hive.FromSameHive(hiveMember, pylonId))
                continue;

            if (pylon.Tower is { } tower)
            {
                if (TerminatingOrDeleted(tower) ||
                    !TryComp(tower, out CommunicationsTowerComponent? towerComp) ||
                    !towerComp.XenoControlled ||
                    towerComp.State != CommunicationsTowerState.Broken)
                {
                    continue;
                }

                seenTowers ??= new HashSet<EntityUid>();
                if (!seenTowers.Add(tower))
                    continue;
            }

            pylons++;
        }

        return pylons;
    }

    private bool HasOtherActivePylonForTower(EntityUid excludingPylon, EntityUid tower)
    {
        var pylonQuery = EntityQueryEnumerator<HivePylonComponent>();
        while (pylonQuery.MoveNext(out var pylonId, out var pylon))
        {
            if (pylonId == excludingPylon ||
                TerminatingOrDeleted(pylonId) ||
                EntityManager.IsQueuedForDeletion(pylonId))
            {
                continue;
            }

            if (pylon.Tower == tower)
                return true;
        }

        return false;
    }

    private bool CanHiveTakeAnotherPylon(EntityUid hiveMember, EntProtoId pylonProto)
    {
        if (_hive.GetHive(hiveMember) is not { } hive)
            return true;

        var limit = _hive.TryGetStructureLimit(hive, pylonProto, out var configured)
            ? configured
            : 2;
        return CountActiveHivePylons(hiveMember) < limit;
    }

    // the takeover only ran when the weeds reached the tower or the tower broke. a cluster planted early
    // never got another look once the round passed the takeover time, so it had to be rebuilt by hand
    public void RetryClusterTowerTakeovers()
    {
        if (_gameTicker.RoundDuration() < CommunicationTowerXenoTakeoverTime)
            return;

        var towers = EntityQueryEnumerator<CommunicationsTowerComponent>();
        while (towers.MoveNext(out var uid, out var tower))
        {
            TryTakeOverTower((uid, tower));
        }
    }

    private void TryTakeOverTower(Entity<CommunicationsTowerComponent> tower)
    {
        if (tower.Comp.XenoControlled || tower.Comp.State != CommunicationsTowerState.Broken)
            return;

        // The TC-3T fixture covers the anchor and three more tiles in tower-local space.
        for (var y = 0; y < 2; y++)
        {
            for (var x = 0; x < 2; x++)
            {
                var anchored = _rmcMap.GetAnchoredEntitiesEnumerator(new EntityCoordinates(tower.Owner, x, y));
                while (anchored.MoveNext(out var uid))
                {
                    if (!TryComp(uid, out XenoWeedsComponent? weeds) ||
                        !TryComp(weeds.Source, out HiveClusterComponent? cluster) ||
                        TerminatingOrDeleted(weeds.Source.Value) || EntityManager.IsQueuedForDeletion(weeds.Source.Value))
                        continue;

                    ReplaceCluster((weeds.Source.Value, cluster), tower);
                    return;
                }
            }
        }
    }
}
