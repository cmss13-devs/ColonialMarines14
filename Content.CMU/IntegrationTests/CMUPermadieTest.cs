using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Medical;
using Content.Shared.Atmos.Rotting;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Traits.Assorted;
using NUnit.Framework;

namespace Content.IntegrationTests.CMU14;

public sealed class CMUPermadieTest : GameTest
{
    [TestCase("CMMobHuman")]
    [TestCase("CMXenoDrone")]
    public async Task PermadieRequiresCriticalOrDeadBody(string prototype)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var system = Server.System<CMUPermadieSystem>();
            var state = Server.System<MobStateSystem>();
            foreach (var initial in new[] { MobState.Critical, MobState.Dead })
            {
                var body = SSpawnAtPosition(prototype, map.GridCoords);
                Assert.That(system.TryPermadie(body), Is.False);
                Assert.That(state.IsAlive(body), Is.True);
                state.ChangeMobState(body, initial);
                Assert.That(system.TryPermadie(body), Is.True);
                Assert.That(state.IsDead(body), Is.True);
                Assert.That(SEntMan.HasComponent<RottingComponent>(body), Is.True);
                var blocked = SEntMan.GetComponent<UnrevivableComponent>(body);
                Assert.That(blocked.Cloneable, Is.False);
                Assert.That(blocked.FromRevivalTimer, Is.False);
            }
        });
    }
}
