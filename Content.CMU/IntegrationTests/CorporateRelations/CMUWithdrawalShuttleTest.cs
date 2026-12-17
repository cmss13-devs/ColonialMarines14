using System.Linq;
using Content.Server.CMU14.CorporateRelations;
using Content.Shared.CMU14.Round;
using Content.Shared.CMU14.Threats;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.CMU14.CorporateRelations;

/// <summary>
///     The withdrawal team's evac shuttle loads, can be flown by the third party, carries the whole
///     team, and lands centred on the landing zone.
/// </summary>
[TestFixture]
public sealed class CMUWithdrawalShuttleTest
{
    [Test]
    public async Task EvacShuttleCarriesTheWithdrawalTeam()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var party = server.ProtoMan.Index<ThirdPartyPrototype>(CMUCorporateRelationsSystem.WithdrawalTeam);
        var spawn = server.ProtoMan.Index<PartySpawnPrototype>(party.PartySpawn);

        await server.WaitAssertion(() =>
        {
            // Loaded the way ThirdPartySystem loads a party's dropship.
            var options = new MapLoadOptions { DeserializationOptions = DeserializationOptions.Default with { InitializeMaps = true, LogOrphanedGrids = false } };
            var loader = entities.System<MapLoaderSystem>();
            Assert.That(loader.TryLoadGeneric(party.dropshippath, out var result, options), $"Failed to load {party.dropshippath}");
            var grid = result!.Grids.First();

            bool OnShuttle(EntityUid uid) => entities.GetComponent<TransformComponent>(uid).GridUid == grid.Owner;

            Assert.That(entities.EntityQuery<WhitelistedShuttleComponent>().Any(c => c.Faction == "thirdparty" && OnShuttle(c.Owner)),
                "The evac shuttle has no navigation console the withdrawal team can fly.");

            var markers = entities.EntityQuery<ThreatSpawnMarkerComponent>().Where(m => m.ThirdParty && OnShuttle(m.Owner)).ToList();
            Assert.That(markers.Count(m => m.ThreatMarkerType == ThreatMarkerType.Leader), Is.GreaterThanOrEqualTo(spawn.LeadersToSpawn.Values.Sum()),
                "Not enough leader spawns on the evac shuttle.");
            Assert.That(markers.Count(m => m.ThreatMarkerType == ThreatMarkerType.Member), Is.GreaterThanOrEqualTo(spawn.GruntsToSpawn.Values.Sum()),
                "Not enough member spawns on the evac shuttle.");

            // Dropships land with the grid origin on the LZ, so the hull has to sit around it.
            var bounds = entities.GetComponent<MapGridComponent>(grid.Owner).LocalAABB;
            Assert.That(bounds.Center.Length(), Is.LessThan(2f), $"The evac shuttle is off-centre ({bounds}) and will land beside the LZ.");

            loader.Delete(result);
        });

        await pair.CleanReturnAsync();
    }
}
