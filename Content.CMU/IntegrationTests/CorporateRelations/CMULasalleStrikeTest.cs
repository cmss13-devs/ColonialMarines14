using System.Linq;
using Content.Server.CMU14.CorporateRelations;
using Content.Server.CMU14.Medical;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Shared._RMC14.Intel;
using Content.Shared._RMC14.Intel.Tech;
using Content.Shared.CMU14.Medical;
using Content.Shared.CMU14.Threats;
using Content.Shared.GameTicking;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.CorporateRelations;

/// <summary>
///     The Lasalle strike team isn't bought or rolled at random any more. WY research making a monster
///     gives it a chance to come, once a round.
/// </summary>
[TestFixture]
[TestOf(typeof(CMULasalleStrikeSystem))]
public sealed class CMULasalleStrikeTest
{
    [Test]
    public async Task StrikeTeamIsNeitherBoughtNorRolled()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var party = server.ProtoMan.Index<ThirdPartyPrototype>(CMULasalleStrikeSystem.StrikeTeam);
            Assert.That(party.weight, Is.Zero, "The strike team can still be rolled at random.");

            foreach (var proto in server.ProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (!proto.TryGetComponent<IntelTechTreeComponent>(out var tree, server.EntMan.ComponentFactory))
                    continue;

                var offered = tree.Tree.Options.SelectMany(o => o)
                    .Any(o => o.Events.Any(e => e is TechPartySpawnEvent spawn && spawn.ThirdPartyId == CMULasalleStrikeSystem.StrikeTeam));
                Assert.That(offered, Is.False, $"The {proto.ID} tech tree still sells the strike team.");
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MonstersFromWYResearchCanSendTheStrikeTeamOnce()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            entities.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var strike = server.System<CMULasalleStrikeSystem>();
            var thirdParties = server.System<ThirdPartySystem>();
            int Queued() => thirdParties.GetQueuedThirdParties().Count(p => p.ID == CMULasalleStrikeSystem.StrikeTeam);

            // WY research making a monster is reported.
            var scientist = entities.SpawnEntity("CMMobHuman", map.GridCoords);
            var subject = entities.SpawnEntity("CMMobHuman", map.GridCoords);
            var applicator = entities.SpawnEntity("AU14WeYuBloodburstingHypospray", map.GridCoords);
            var made = strike.MonstersMade;
            Assert.That(server.System<CMUExperimentSystem>().TryApply(
                (applicator, entities.GetComponent<CMUExperimentComponent>(applicator)), scientist, subject), Is.True);
            Assert.That(strike.MonstersMade, Is.EqualTo(made + 1), "Making a monster in the lab wasn't reported.");

            // A missed roll sends nobody; a hit sends the team, and only once a round.
            var before = Queued();
            strike.TryCallStrikeTeam(false);
            Assert.That(strike.Called, Is.False);
            Assert.That(strike.TryCallStrikeTeam(true), Is.True);
            Assert.That(Queued(), Is.EqualTo(before + 1));
            Assert.That(strike.TryCallStrikeTeam(true), Is.False);
            Assert.That(Queued(), Is.EqualTo(before + 1), "The strike team came twice.");

            entities.DeleteEntity(subject);
            entities.DeleteEntity(scientist);
        });
        await pair.CleanReturnAsync();
    }
}
