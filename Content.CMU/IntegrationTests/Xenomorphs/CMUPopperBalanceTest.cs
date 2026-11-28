using Content.IntegrationTests.Fixtures;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Ghost.Roles.Events;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Rest;
using Content.Shared.Damage.Systems;
using Content.Shared.Ghost.Components;
using Content.Shared.Ghost.Systems;
using Moq;
using Robust.Shared.Player;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUPopperBalanceTest : GameTest
{
    [Test]
    public async Task BothPopperRolesUnlockThreeMinutesAfterDeath()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var ghost = SEntMan.SpawnEntity("MobObserver", map.GridCoords);
            var session = new Mock<ICommonSession>();
            session.SetupGet(player => player.AttachedEntity).Returns(ghost);
            var popper = SEntMan.SpawnEntity("CMU14XenoPopper", map.GridCoords);
            var sporecaster = SEntMan.SpawnEntity("CMU14PathogenSporecaster", map.GridCoords);
            foreach (var seconds in new[] { 179, 180 })
            {
                Server.System<SharedGhostSystem>().SetTimeOfDeath((ghost, SComp<GhostComponent>(ghost)),
                    SGameTiming.RealTime - TimeSpan.FromSeconds(seconds));
                foreach (var role in new[] { popper, sporecaster })
                {
                    var attempt = new GhostRoleRequestAttemptEvent(session.Object, role, SComp<GhostRoleComponent>(role));
                    SEntMan.EventBus.RaiseLocalEvent(role, ref attempt);
                    Assert.That(attempt.Cancelled, Is.EqualTo(seconds < 180));
                }
            }
        });
    }

    [Test]
    public async Task RestPausesDecayAndFriendlyWeedsRestoreHealth()
    {
        var map = await Pair.CreateTestMap();
        EntityUid popper = default;
        EntityCoordinates weedTile = default;
        float damageAtRest = 0;
        float damageAfterStanding = 0;

        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var home = new Vector2i(1, 0);
            maps.SetTile(map.Grid, map.Grid.Comp, home, map.Tile.Tile);
            weedTile = maps.GridTileToLocal(map.Grid, map.Grid.Comp, home);
            var hive = SEntMan.SpawnEntity("CMUPathogenHive", map.GridCoords);
            var weeds = SEntMan.SpawnEntity("CMU14XenoMyceliumWeeds", weedTile);
            popper = SEntMan.SpawnEntity("CMU14XenoPopper", maps.GridTileToLocal(map.Grid, map.Grid.Comp, Vector2i.Zero));
            var hives = Server.System<SharedXenoHiveSystem>();
            hives.SetHive(popper, hive);
            hives.SetHive(weeds, hive);
        });

        await Pair.RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            damageAtRest = Server.System<DamageableSystem>().GetTotalDamage(popper).Float();
            Assert.That(damageAtRest, Is.Positive);
            Assert.That(Server.System<XenoRestSystem>().TryRestAction(popper), Is.True);
        });
        await Pair.RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(popper).Float(), Is.EqualTo(damageAtRest));
            Assert.That(Server.System<XenoRestSystem>().TryRestAction(popper), Is.True);
        });
        await Pair.RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            damageAfterStanding = Server.System<DamageableSystem>().GetTotalDamage(popper).Float();
            Assert.That(damageAfterStanding, Is.GreaterThan(damageAtRest));
            Server.System<SharedTransformSystem>().SetCoordinates(popper, weedTile);
        });
        await Pair.RunSeconds(4);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(popper).Float(), Is.LessThan(damageAfterStanding)));
    }
}
