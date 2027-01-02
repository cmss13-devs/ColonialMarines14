#pragma warning disable RA0002 // Regression tests verify internal component fields directly.

using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.ZLevels.Core;
using Content.Server.Explosion.EntitySystems;
using Content.Shared._RMC14.Actions;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.CCVar;
using Content.Shared._RMC14.Communications;
using Content.Shared._RMC14.Xenonids.Destroy;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.ManageHive;
using Content.Shared._RMC14.Xenonids.ManageHive.Boons;
using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.Actions;
using Content.Shared.Buckle;
using Content.Shared.CMU14.Threats.Mobs.Xeno.ZJump;
using Content.Shared.CMU14.Vehicle.Open;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Destructible;
using Content.Shared.FixedPoint;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.CMU14.BugReports;

[TestFixture]
public sealed class CMUBugBatchJan2Test : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    // BUG-1900: King's Destroy leap used GetTilesIntersecting (world bounds) with grid-local mover coords,
    // missing every tile on offset/rotated grids such as dropships and shuttles.
    [Test]
    public async Task KingDestroyBreaksBarricadesAndGibsMobsOnOffsetGrid()
    {
        var map = await Pair.CreateTestMap();
        EntityUid offsetGrid = default;
        EntityUid king = default;
        EntityUid barricade = default;
        EntityUid marine = default;

        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var xforms = SEntMan.System<SharedTransformSystem>();
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);

            var created = maps.CreateGridEntity(map.MapId);
            offsetGrid = created.Owner;
            xforms.SetWorldPosition(offsetGrid, new Vector2(50f, 35f));

            for (var x = -2; x <= 6; x++)
            for (var y = -2; y <= 2; y++)
                maps.SetTile(offsetGrid, created.Comp, new Vector2i(x, y), plating);

            var areas = SEntMan.EnsureComponent<AreaGridComponent>(offsetGrid);
            var areaSys = SEntMan.System<AreaSystem>();
            for (var x = -2; x <= 6; x++)
            for (var y = -2; y <= 2; y++)
                areaSys.ReplaceArea(areas, new Vector2i(x, y), "AU14AreaUSSGeorgeBushFlightdeck");

            var hive = SSpawnAtPosition("CMXenoHive", new EntityCoordinates(offsetGrid, 0.5f, 0.5f));
            king = SSpawnAtPosition("RMCXenoKing", new EntityCoordinates(offsetGrid, 0.5f, 0.5f));
            SEntMan.System<SharedXenoHiveSystem>().SetHive(king, hive);

            var destroy = SEntMan.GetComponent<XenoDestroyComponent>(king);
            destroy.JumpTime = TimeSpan.FromSeconds(0.1);
            destroy.CrashTime = TimeSpan.FromSeconds(0.1);

            barricade = SSpawnAtPosition("CMBarricadeMetal", new EntityCoordinates(offsetGrid, 3.5f, 0.5f));
            marine = SSpawnAtPosition("CMMobHuman", new EntityCoordinates(offsetGrid, 2.5f, 1.5f));

            var ev = new XenoDestroyActionEvent
            {
                Performer = king,
                Target = new EntityCoordinates(offsetGrid, 2.5f, 0.5f),
            };
            SEntMan.EventBus.RaiseLocalEvent(king, ev);
        });

        await Pair.RunSeconds(0.6f);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.Deleted(king), Is.False);
                Assert.That(SEntMan.HasComponent<XenoDestroyLeapingComponent>(king), Is.False);
                Assert.That(SEntMan.GetComponent<PhysicsComponent>(king).CanCollide, Is.True);
                Assert.That(SEntMan.Deleted(barricade), Is.True, "Barricade in 3x3 landing area must be destroyed.");
                Assert.That(SEntMan.Deleted(marine), Is.True, "Hostile marine in 3x3 landing area must be gibbed.");
            });
        });

        await Pair.DeleteEntityTreeLeafFirst(offsetGrid);
    }

    // BUG-1899: King boon and cocoon require two distinct live pylons backed by broken, xeno-controlled towers,
    // and hives must not convert more than their pylon slot cap on maps with 3+ towers.
    [Test]
    public async Task KingRequiresTwoDistinctActivePylonsAndCapsPylonCount()
    {
        var map = await Pair.CreateTestMap();
        var oldMarines = Server.CfgMan.GetCVar(RMCCVars.RMCBoonsLiveMarineRequirement);
        var oldTakeover = Server.CfgMan.GetCVar(RMCCVars.RMCCommunicationTowerXenoTakeoverMinutes);

        EntityUid hive = default;
        EntityUid queen = default;
        EntityUid tower1 = default;
        EntityUid tower2 = default;
        EntityUid tower3 = default;
        EntityUid pylon1 = default;
        EntityUid pylon2 = default;
        EntityUid cocoon = default;
        TimeSpan pausedTimeLeft = default;

        try
        {
            await Server.WaitAssertion(() =>
            {
                Server.CfgMan.SetCVar(RMCCVars.RMCBoonsLiveMarineRequirement, 0);
                Server.CfgMan.SetCVar(RMCCVars.RMCCommunicationTowerXenoTakeoverMinutes, 0);

                var maps = SEntMan.System<SharedMapSystem>();
                var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
                for (var x = 0; x <= 25; x++)
                for (var y = 0; y <= 5; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), plating);

                var hives = SEntMan.System<SharedXenoHiveSystem>();
                var boons = SEntMan.System<HiveBoonSystem>();

                hive = SSpawnAtPosition("CMXenoHive", new EntityCoordinates(map.Grid.Owner, 1.5f, 1.5f));
                var core = SSpawnAtPosition("HiveCoreXeno", new EntityCoordinates(map.Grid.Owner, 1.5f, 1.5f));
                hives.SetHive(core, hive);

                queen = SSpawnAtPosition("CMXenoQueen", new EntityCoordinates(map.Grid.Owner, 2.5f, 1.5f));
                hives.SetHive(queen, hive);
                var manage = SEntMan.EnsureComponent<ManageHiveComponent>(queen);

                var hiveBoons = boons.EnsureBoons((hive, SComp<HiveComponent>(hive)));
                hiveBoons.Comp.UnlockAt["RMCHiveBoonKing"] = TimeSpan.Zero;

                tower1 = SSpawnAtPosition("RMCCommunicationsTower", new EntityCoordinates(map.Grid.Owner, 6.5f, 1.5f));
                SComp<CommunicationsTowerComponent>(tower1).State = CommunicationsTowerState.Broken;
                SComp<CommunicationsTowerComponent>(tower1).XenoControlled = true;

                tower2 = SSpawnAtPosition("RMCCommunicationsTower", new EntityCoordinates(map.Grid.Owner, 12.5f, 1.5f));
                SComp<CommunicationsTowerComponent>(tower2).State = CommunicationsTowerState.Broken;
                SComp<CommunicationsTowerComponent>(tower2).XenoControlled = true;

                pylon1 = SSpawnAtPosition("HivePylonXeno", new EntityCoordinates(map.Grid.Owner, 6.5f, 3.5f));
                hives.SetHive(pylon1, hive);
                SComp<HivePylonComponent>(pylon1).Tower = tower1;

                // Duplicate pylon linked to the same tower must NOT satisfy the 2-pylon requirement.
                var dupPylon = SSpawnAtPosition("HivePylonXeno", new EntityCoordinates(map.Grid.Owner, 7.5f, 3.5f));
                hives.SetHive(dupPylon, hive);
                SComp<HivePylonComponent>(dupPylon).Tower = tower1;

                boons.TryActivateBoon((queen, manage), "RMCHiveBoonKing");
                Assert.That(SEntMan.EntityQuery<HiveKingCocoonComponent>(), Is.Empty,
                    "Two pylons on one tower must not count as two active pylons.");

                SEntMan.DeleteEntity(dupPylon);
                Assert.That(SComp<CommunicationsTowerComponent>(tower1).XenoControlled, Is.True,
                    "Deleting a duplicate pylon must not revoke tower control while another live pylon owns it.");

                // A second pylon on a repaired tower must also NOT count.
                pylon2 = SSpawnAtPosition("HivePylonXeno", new EntityCoordinates(map.Grid.Owner, 12.5f, 3.5f));
                hives.SetHive(pylon2, hive);
                SComp<HivePylonComponent>(pylon2).Tower = tower2;
                SComp<CommunicationsTowerComponent>(tower2).State = CommunicationsTowerState.On;

                boons.TryActivateBoon((queen, manage), "RMCHiveBoonKing");
                Assert.That(SEntMan.EntityQuery<HiveKingCocoonComponent>(), Is.Empty,
                    "A pylon whose tower is no longer broken must not count toward King.");

                // Make tower2 broken again -> now 2 distinct active pylons exist.
                SComp<CommunicationsTowerComponent>(tower2).State = CommunicationsTowerState.Broken;

                // A 3rd tower with cluster weeds must not convert past the hive's 2-pylon cap.
                tower3 = SSpawnAtPosition("RMCCommunicationsTower", new EntityCoordinates(map.Grid.Owner, 18.5f, 1.5f));
                SComp<CommunicationsTowerComponent>(tower3).State = CommunicationsTowerState.Broken;
                var cluster3 = SSpawnAtPosition("HiveClusterXeno", new EntityCoordinates(map.Grid.Owner, 21.5f, 1.5f));
                hives.SetHive(cluster3, hive);
                var weed3 = SSpawnAtPosition("XenoHiveWeedsCluster", new EntityCoordinates(map.Grid.Owner, 18.5f, 1.5f));
                SComp<XenoWeedsComponent>(weed3).Source = cluster3;
                boons.RetryClusterTowerTakeovers();
                Assert.That(SComp<CommunicationsTowerComponent>(tower3).XenoControlled, Is.False,
                    "Hive must not exceed its 2-pylon cap on maps with 3+ comms towers.");

                // Activate King boon with 2 valid active pylons.
                boons.TryActivateBoon((queen, manage), "RMCHiveBoonKing");
                var cocoonQuery = SEntMan.EntityQueryEnumerator<HiveKingCocoonComponent>();
                Assert.That(cocoonQuery.MoveNext(out cocoon, out _), Is.True, "King cocoon must spawn with 2 active pylons.");
                Assert.That(cocoonQuery.MoveNext(out _, out _), Is.False, "Only one King cocoon should spawn.");

                // Destroy one pylon: cocoon must pause and stop counting down.
                SEntMan.DeleteEntity(pylon2);
                pausedTimeLeft = SComp<HiveKingCocoonComponent>(cocoon).TimeLeft;
            });

            await Pair.RunSeconds(0.5f);

            await Server.WaitAssertion(() =>
            {
                Assert.That(SComp<HiveKingCocoonComponent>(cocoon).TimeLeft, Is.EqualTo(pausedTimeLeft),
                    "King cocoon must stay paused while only 1 pylon is active.");
            });
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                Server.CfgMan.SetCVar(RMCCVars.RMCBoonsLiveMarineRequirement, oldMarines);
                Server.CfgMan.SetCVar(RMCCVars.RMCCommunicationTowerXenoTakeoverMinutes, oldTakeover);
            });
        }
    }

    // Multi-Z leap: Xenomorph Z-jump must keep BodyStatus.OnGround so WASD movement works during flight,
    // never shoot past the top-level clamp, and land on Z+1 without self-damage or knockdown.
    [Test]
    public async Task XenoZJumpKeepsMovementControlAndLandsCleanlyOnUpperDeck()
    {
        EntityUid lower = default, upper = default, network = default, xeno = default;
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            lower = maps.CreateMap(runMapInit: true);
            upper = maps.CreateMap(runMapInit: true);
            var lowerGrid = SEntMan.EnsureComponent<MapGridComponent>(lower);
            var upperGrid = SEntMan.EnsureComponent<MapGridComponent>(upper);

            for (var x = -2; x <= 12; x++)
            for (var y = -2; y <= 2; y++)
            {
                maps.SetTile(lower, lowerGrid, new Vector2i(x, y), plating);
                // Opening at x in [0, 1], solid landing floor at x >= 2.
                if (x is >= 0 and <= 1 && y is >= -1 and <= 1)
                    continue;

                maps.SetTile(upper, upperGrid, new Vector2i(x, y), plating);
            }

            var z = SEntMan.System<CMUZLevelsSystem>();
            var levels = z.CreateZNetwork();
            network = levels.Owner;
            Assert.That(z.TryAddMapsIntoZNetwork(levels, new() { [lower] = 0, [upper] = 1 }), Is.True);

            xeno = SEntMan.SpawnAttachedTo("CMXenoRunner", new EntityCoordinates(lower, 0.5f, 0.5f));
            var jumpComp = SComp<CMUXenoZJumpComponent>(xeno);
            jumpComp.Windup = TimeSpan.FromSeconds(0.05);

            var action = SEntMan.System<SharedRMCActionsSystem>()
                .GetActionsWithEvent<CMUXenoZJumpActionEvent>(xeno).Single();
            var ev = new CMUXenoZJumpActionEvent { Target = new EntityCoordinates(lower, 3.5f, 0.5f) };
            SEntMan.System<SharedActionsSystem>().PerformAction(xeno, action, ev);
            Assert.That(ev.Handled, Is.True);
        });

        try
        {
            // Right after windup finishes, xeno is mid-jump: must remain OnGround (not locked out of WASD) and not Thrown.
            await Pair.RunSeconds(0.12f);
            await Server.WaitAssertion(() =>
            {
                var phys = SComp<PhysicsComponent>(xeno);
                var zPhys = SComp<CMUZPhysicsComponent>(xeno);
                Assert.Multiple(() =>
                {
                    Assert.That(phys.BodyStatus, Is.EqualTo(BodyStatus.OnGround),
                        "Xeno Z-jump must keep BodyStatus.OnGround so player movement input works mid-jump.");
                    Assert.That(SEntMan.HasComponent<ThrownItemComponent>(xeno), Is.False,
                        "Xeno Z-jump must not self-throw and lock out movement.");
                    Assert.That(zPhys.LocalPosition, Is.LessThanOrEqualTo(1.01f),
                        "LocalPosition must stay clamped within the top Z-level.");
                });

                // Hold Right mid-jump to steer across the 2-tile opening onto the upper ledge at x >= 2.
                SEntMan.EnsureComponent<InputMoverComponent>(xeno).HeldMoveButtons = MoveButtons.Right;
            });

            await Pair.RunSeconds(0.35f);
            await Server.WaitPost(() =>
            {
                SEntMan.EnsureComponent<InputMoverComponent>(xeno).HeldMoveButtons = MoveButtons.None;
            });

            await Pair.RunSeconds(0.95f);
            await Server.WaitAssertion(() =>
            {
                var xform = Server.Transform(xeno);
                var zPhys = SComp<CMUZPhysicsComponent>(xeno);
                var totalDamage = SEntMan.System<DamageableSystem>().GetTotalDamage(xeno);
                Assert.Multiple(() =>
                {
                    Assert.That(xform.MapUid, Is.EqualTo(upper), "Xeno should land on the upper deck.");
                    Assert.That(zPhys.LocalPosition, Is.InRange(-0.05f, 1.0f));
                    Assert.That(totalDamage, Is.EqualTo(FixedPoint2.Zero),
                        "Landing a Z-jump onto the deck one level up must not inflict fall damage.");
                    Assert.That(SEntMan.HasComponent<KnockedDownComponent>(xeno), Is.False,
                        "Landing a Z-jump onto the deck one level up must not knock the xeno down.");
                });
            });
        }
        finally
        {
            await Pair.DeleteEntityTreeLeafFirst(upper);
            await Pair.DeleteEntityTreeLeafFirst(lower);
            await Pair.DeleteEntityTreeLeafFirst(network);
        }
    }

    // BUG-1887: Destroying a rowboat (or hitting an M19 AT mine) while a rider is buckled or unbuckling
    // in the same tick must never recursively delete the rider and their equipment.
    [Test]
    public async Task RowboatDestroyedByAtMineOrSameTickUnbuckleDoesNotEvaporateRider()
    {
        var map = await Pair.CreateTestMap();
        EntityUid boat1 = default;
        EntityUid rider1 = default;
        EntityUid boat2 = default;
        EntityUid rider2 = default;

        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = -3; x <= 10; x++)
            for (var y = -3; y <= 3; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), plating);

            var buckle = SEntMan.System<SharedBuckleSystem>();

            // Case 1: Rider unbuckles onto the boat (pending _exiting) and boat is QueueDel'd in the same tick.
            boat1 = SSpawnAtPosition("CMURowboat", new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f));
            rider1 = SSpawnAtPosition("CMMobHuman", new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f));
            var seat1 = SComp<CMUVehicleSeatsComponent>(boat1).SeatEntities.First();
            Assert.That(buckle.TryBuckle(rider1, rider1, seat1), Is.True);

            buckle.Unbuckle((rider1, null), null);
            SEntMan.QueueDeleteEntity(boat1);

            // Case 2: Rider seated in a rowboat drives onto an M19 anti-tank mine that explodes.
            boat2 = SSpawnAtPosition("CMURowboat", new EntityCoordinates(map.Grid.Owner, 7.5f, 0.5f));
            rider2 = SSpawnAtPosition("CMMobHuman", new EntityCoordinates(map.Grid.Owner, 7.5f, 0.5f));
            var seat2 = SComp<CMUVehicleSeatsComponent>(boat2).SeatEntities.First();
            Assert.That(buckle.TryBuckle(rider2, rider2, seat2), Is.True);

            var mine = SSpawnAtPosition("CMUExplosiveAntitankMineM19", new EntityCoordinates(map.Grid.Owner, 7.5f, 0.5f));
            SEntMan.System<ExplosionSystem>().TriggerExplosive(mine);
        });

        await Pair.RunSeconds(0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.Deleted(boat1), Is.True);
                Assert.That(SEntMan.Deleted(rider1), Is.False,
                    "Rider unbuckling in the same tick as boat deletion must not be evaporated.");
                Assert.That(Server.Transform(rider1).GridUid, Is.EqualTo(map.Grid.Owner));

                Assert.That(SEntMan.Deleted(boat2), Is.True, "M19 AT mine should destroy the rowboat.");
                Assert.That(SEntMan.Deleted(rider2), Is.False,
                    "Rider in a rowboat hit by an M19 AT mine must not be evaporated with the boat.");
                Assert.That(Server.Transform(rider2).GridUid, Is.EqualTo(map.Grid.Owner));
            });
        });
    }
}
