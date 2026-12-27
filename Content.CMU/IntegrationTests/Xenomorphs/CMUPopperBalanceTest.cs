using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Xenomorphs.Pathogen.Popper;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Ghost.Roles.Events;
using Content.Shared._RMC14.Xenonids.Construction;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Rest;
using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Popper;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Ghost;
using Content.Shared.Ghost.Components;
using Content.Shared.Ghost.Roles.Components;
using Content.Shared.Ghost.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Moq;
using Robust.Shared.Physics.Components;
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
            var cocoon = SEntMan.SpawnEntity("CMU14PathogenPopperCocoon", map.GridCoords);
            var sporecaster = SEntMan.SpawnEntity("CMU14PathogenSporecaster", map.GridCoords);

            Assert.That(SEntMan.HasComponent<GhostRoleComponent>(sporecaster), Is.False);
            Assert.That(SEntMan.HasComponent<GhostRoleComponent>(cocoon), Is.False);

            Server.System<CMUPathogenPopperCocoonSystem>().Mature((cocoon, SComp<CMUPathogenPopperCocoonComponent>(cocoon)));
            Assert.That(SEntMan.HasComponent<GhostRoleComponent>(cocoon), Is.True);

            foreach (var seconds in new[] { 179, 180 })
            {
                Server.System<SharedGhostSystem>().SetTimeOfDeath((ghost, SComp<GhostComponent>(ghost)),
                    SGameTiming.RealTime - TimeSpan.FromSeconds(seconds));
                foreach (var role in new[] { popper, cocoon })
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
        EntityUid hive = default;
        EntityCoordinates weedTile = default;
        float damageAtRest = 0;
        float damageAfterStanding = 0;

        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var home = new Vector2i(1, 0);
            maps.SetTile(map.Grid, map.Grid.Comp, home, map.Tile.Tile);
            weedTile = maps.GridTileToLocal(map.Grid, map.Grid.Comp, home);
            hive = SEntMan.SpawnEntity("CMUPathogenHive", map.GridCoords);
            popper = SEntMan.SpawnEntity("CMU14XenoPopper", maps.GridTileToLocal(map.Grid, map.Grid.Comp, Vector2i.Zero));
            Server.System<SharedXenoHiveSystem>().SetHive(popper, hive);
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
            Assert.That(Server.System<SharedXenoWeedsSystem>().IsOnFriendlyWeeds(popper), Is.False);
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(popper).Float(), Is.EqualTo(damageAtRest));
            Assert.That(Server.System<XenoRestSystem>().TryRestAction(popper), Is.True);
        });
        await Pair.RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            damageAfterStanding = Server.System<DamageableSystem>().GetTotalDamage(popper).Float();
            Assert.That(damageAfterStanding, Is.GreaterThan(damageAtRest));
            var weeds = SEntMan.SpawnEntity("CMU14XenoMyceliumWeeds", weedTile);
            Server.System<SharedXenoHiveSystem>().SetHive(weeds, hive);
            Server.System<SharedTransformSystem>().SetCoordinates(popper, weedTile);
            Assert.That(Server.System<SharedXenoWeedsSystem>().IsOnFriendlyWeeds(popper), Is.True);
        });
        await Pair.RunSeconds(4);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(popper).Float(), Is.LessThan(damageAfterStanding)));
    }

    [Test]
    public async Task PopperCocoonGrowsMaturesHatchesRespectsHiveCapAndDestroysCleanly()
    {
        var map = await Pair.CreateTestMap();
        EntityUid hive = default;
        EntityUid cocoon = default;
        EntityUid growingDoomed = default;
        EntityUid grownDoomed = default;
        var extraPoppers = new List<EntityUid>();

        await Server.WaitAssertion(() =>
        {
            hive = SEntMan.SpawnEntity("CMUPathogenHive", map.GridCoords);
            var overmind = SEntMan.SpawnEntity("CMU14XenoOvermind", map.GridCoords);
            Assert.That(SComp<XenoConstructionComponent>(overmind).CanBuild, Does.Contain("CMU14PathogenPopperCocoon"));

            cocoon = SEntMan.SpawnEntity("CMU14PathogenPopperCocoon", map.GridCoords);
            Server.System<SharedXenoHiveSystem>().SetHive(cocoon, hive);

            var comp = SComp<CMUPathogenPopperCocoonComponent>(cocoon);
            Assert.That(comp.State, Is.EqualTo(CMUPathogenPopperCocoonState.Growing));
            Assert.That(SComp<XenoConstructionPlasmaCostComponent>(cocoon).Plasma, Is.EqualTo(FixedPoint2.New(500)));
            Assert.That(SComp<XenoSecretionLimitedComponent>(cocoon).Amount, Is.EqualTo(6));
            Assert.That(SEntMan.HasComponent<GhostRoleComponent>(cocoon), Is.False);

            // Damage while growing, shorten timers for test
            comp.MatureAt = SGameTiming.CurTime + TimeSpan.FromSeconds(3);
            comp.DecayDuration = TimeSpan.FromSeconds(1);
            Server.System<DamageableSystem>().TryChangeDamage(cocoon, new DamageSpecifier { DamageDict = { ["Blunt"] = 50 } }, true);

            // Growing cocoon dies at 300 damage
            growingDoomed = SEntMan.SpawnEntity("CMU14PathogenPopperCocoon", map.GridCoords);
            Server.System<SharedXenoHiveSystem>().SetHive(growingDoomed, hive);
            SComp<CMUPathogenPopperCocoonComponent>(growingDoomed).DecayDuration = TimeSpan.FromSeconds(1);
            Server.System<DamageableSystem>().TryChangeDamage(growingDoomed, new DamageSpecifier { DamageDict = { ["Blunt"] = 300 } }, true);
            Assert.That(SComp<CMUPathogenPopperCocoonComponent>(growingDoomed).State, Is.EqualTo(CMUPathogenPopperCocoonState.Dead));
            Assert.That(SComp<PhysicsComponent>(growingDoomed).CanCollide, Is.False);

            // Grown cocoon survives 350 and dies at 500
            grownDoomed = SEntMan.SpawnEntity("CMU14PathogenPopperCocoon", map.GridCoords);
            Server.System<SharedXenoHiveSystem>().SetHive(grownDoomed, hive);
            SComp<CMUPathogenPopperCocoonComponent>(grownDoomed).DecayDuration = TimeSpan.FromSeconds(1);
            Server.System<CMUPathogenPopperCocoonSystem>().Mature((grownDoomed, SComp<CMUPathogenPopperCocoonComponent>(grownDoomed)));
            Server.System<DamageableSystem>().TryChangeDamage(grownDoomed, new DamageSpecifier { DamageDict = { ["Blunt"] = 350 } }, true);
            Assert.That(SComp<CMUPathogenPopperCocoonComponent>(grownDoomed).State, Is.EqualTo(CMUPathogenPopperCocoonState.Grown));
            Server.System<DamageableSystem>().TryChangeDamage(grownDoomed, new DamageSpecifier { DamageDict = { ["Blunt"] = 150 } }, true);
            Assert.That(SComp<CMUPathogenPopperCocoonComponent>(grownDoomed).State, Is.EqualTo(CMUPathogenPopperCocoonState.Dead));
        });

        await Pair.RunSeconds(3.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(growingDoomed), Is.True);
            Assert.That(SEntMan.Deleted(grownDoomed), Is.True);

            var comp = SComp<CMUPathogenPopperCocoonComponent>(cocoon);
            Assert.That(comp.State, Is.EqualTo(CMUPathogenPopperCocoonState.Grown));
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(cocoon).Float(), Is.LessThan(50f));
            Assert.That(SEntMan.HasComponent<GhostRoleComponent>(cocoon), Is.True);
            Assert.That(SComp<GhostRoleMobSpawnerComponent>(cocoon).AvailableTakeovers, Is.EqualTo(1));

            // Fill hive popper cap (8 live poppers)
            for (var i = 0; i < comp.MaxPoppersPerHive; i++)
            {
                var p = SEntMan.SpawnEntity("CMU14XenoPopper", map.GridCoords);
                Server.System<SharedXenoHiveSystem>().SetHive(p, hive);
                extraPoppers.Add(p);
            }

            var ghost = SEntMan.SpawnEntity("MobObserver", map.GridCoords);
            Server.System<SharedGhostSystem>().SetTimeOfDeath((ghost, SComp<GhostComponent>(ghost)),
                SGameTiming.RealTime - TimeSpan.FromMinutes(5));
            var session = new Mock<ICommonSession>();
            session.SetupGet(player => player.AttachedEntity).Returns(ghost);

            var attemptFull = new GhostRoleRequestAttemptEvent(session.Object, cocoon, SComp<GhostRoleComponent>(cocoon));
            SEntMan.EventBus.RaiseLocalEvent(cocoon, ref attemptFull);
            Assert.That(attemptFull.Cancelled, Is.True);
        });

        await Pair.RunSeconds(1.2f);

        await Server.WaitAssertion(() =>
        {
            // Periodic sync hides spawner while at hive cap
            Assert.That(SComp<GhostRoleMobSpawnerComponent>(cocoon).AvailableTakeovers, Is.EqualTo(0));

            // Killing one popper frees a slot
            Server.System<MobStateSystem>().ChangeMobState(extraPoppers[0], MobState.Dead);
        });

        await Pair.RunSeconds(1.2f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<GhostRoleMobSpawnerComponent>(cocoon).AvailableTakeovers, Is.EqualTo(1));

            // Simulate hatch
            var hatchedPopper = SEntMan.SpawnEntity("CMU14XenoPopper", map.GridCoords);
            var ev = new GhostRoleSpawnerUsedEvent(cocoon, hatchedPopper);
            SEntMan.EventBus.RaiseLocalEvent(hatchedPopper, ref ev);

            Assert.That(Server.System<SharedXenoHiveSystem>().GetHive(hatchedPopper)?.Owner, Is.EqualTo(hive));
            Assert.That(SComp<CMUPathogenPopperCocoonComponent>(cocoon).State, Is.EqualTo(CMUPathogenPopperCocoonState.Hatched));
            Assert.That(SComp<PhysicsComponent>(cocoon).CanCollide, Is.False);
        });

        await Pair.RunSeconds(1.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(cocoon), Is.True);
        });
    }
}
