#pragma warning disable RA0002 // Inspect component state in integration tests alongside real system updates.
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Pulling;
using Content.Shared._RMC14.Stun;
using Content.Shared._RMC14.Tackle;
using Content.Shared._RMC14.Xenonids.Egg;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Pheromones;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared.CMU14.Xenonids.Queen;
using Content.Shared.Inventory;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using NewStatusEffectsSystem = Content.Shared.StatusEffectNew.StatusEffectsSystem;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUQueenOvipositorAbilitiesTest : GameTest
{
    private void FillFloor(TestMapData map, int radius = 5)
    {
        var maps = SEntMan.System<SharedMapSystem>();
        for (var x = -radius; x <= radius; x++)
        {
            for (var y = -radius; y <= radius; y++)
            {
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
            }
        }
    }

    private (EntityUid Hive, EntityUid Queen) SpawnOvipositorQueen(EntityCoordinates coords)
    {
        var hives = SEntMan.System<SharedXenoHiveSystem>();
        var hive = SSpawnAtPosition("CMXenoHive", coords);
        var queen = SSpawnAtPosition("CMXenoQueen", coords);
        hives.SetHive(queen, hive);
        hives.SetHiveQueen(queen, (hive, SEntMan.GetComponent<HiveComponent>(hive)));
        SEntMan.EnsureComponent<XenoAttachedOvipositorComponent>(queen);
        SEntMan.System<XenoPlasmaSystem>().RegenPlasma(queen, 1000);
        return (hive, queen);
    }

    private EntityUid SpawnWeeds(EntityUid hive, EntityCoordinates coords, string proto = "XenoWeeds")
    {
        var weeds = SSpawnAtPosition(proto, coords);
        SEntMan.System<SharedXenoHiveSystem>().SetHive(weeds, hive);
        return weeds;
    }

    [Test]
    public async Task WeedRipplePrunesClearedWeedTilesBeforeDetonation()
    {
        var map = await Pair.CreateTestMap();
        EntityUid clearedMarine = default;
        EntityUid survivingMarine = default;
        EntityUid yautja = default;
        EntityUid clearedWeed = default;
        Vector2 yautjaStartPos = default;

        await Server.WaitAssertion(() =>
        {
            FillFloor(map);

            var center = map.GridCoords;
            var clearedTile = center.Offset(new Vector2(1, 0));
            var survivingTile = center.Offset(new Vector2(-1, 0));
            var yautjaTile = center.Offset(new Vector2(0, -1));

            var (hive, queen) = SpawnOvipositorQueen(center.Offset(new Vector2(0, 4)));
            SpawnWeeds(hive, center);
            clearedWeed = SpawnWeeds(hive, clearedTile);
            SpawnWeeds(hive, survivingTile);
            SpawnWeeds(hive, yautjaTile);

            clearedMarine = SSpawnAtPosition("CMMobHuman", clearedTile);
            survivingMarine = SSpawnAtPosition("CMMobHuman", survivingTile);
            yautja = SSpawnAtPosition("CMUMobYautja", yautjaTile);
            yautjaStartPos = SEntMan.System<SharedTransformSystem>().GetMapCoordinates(yautja).Position;

            var ev = new CMUQueenWeedRippleActionEvent
            {
                Performer = queen,
                Target = center,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, ev);
            Assert.That(ev.Handled, Is.True);

            var query = SEntMan.EntityQueryEnumerator<CMUQueenWeedRippleTelegraphComponent>();
            Assert.That(query.MoveNext(out _, out var comp), Is.True);
            Assert.That(comp.AffectedTiles.Count, Is.EqualTo(4));

            // Clear the weed tile under clearedMarine during the telegraph window.
            SEntMan.DeleteEntity(clearedWeed);
        });

        // Tick past the 2-second telegraph so the ripple prunes and detonates.
        await Server.WaitRunTicks(75);

        await Server.WaitAssertion(() =>
        {
            var statusEffects = SEntMan.System<NewStatusEffectsSystem>();
            var standing = SEntMan.System<StandingStateSystem>();
            var xforms = SEntMan.System<SharedTransformSystem>();

            Assert.That(SEntMan.HasComponent<CMUQueenWeedRippleImmunityComponent>(clearedMarine), Is.False,
                "Clearing the weed tile during telegraph must spare marines standing on that tile.");
            Assert.That(SEntMan.HasComponent<CMUQueenRippleSlowComponent>(clearedMarine), Is.False);

            Assert.That(SEntMan.HasComponent<CMUQueenWeedRippleImmunityComponent>(survivingMarine), Is.True,
                "Marines on surviving weed tiles must still be hit by Weed Ripple.");
            Assert.That(SEntMan.HasComponent<CMUQueenRippleSlowComponent>(survivingMarine), Is.True);
            Assert.That(statusEffects.HasStatusEffect(survivingMarine, RMCDazedSystem.StatusEffectDazed), Is.True);

            Assert.That(SEntMan.HasComponent<CMUQueenWeedRippleImmunityComponent>(yautja), Is.True,
                "Yautja on surviving weed tiles must receive Weed Ripple immunity after being hit.");
            Assert.That(SEntMan.HasComponent<CMUQueenRippleSlowComponent>(yautja), Is.True,
                "Weed Ripple must still slow Yautja.");
            Assert.That(statusEffects.HasStatusEffect(yautja, RMCDazedSystem.StatusEffectDazed), Is.True,
                "Weed Ripple must still daze Yautja.");
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(yautja), Is.False,
                "Weed Ripple must not knock down Yautja.");
            Assert.That(standing.IsDown(yautja), Is.False,
                "Yautja must remain standing when hit by Weed Ripple.");
            Assert.That((xforms.GetMapCoordinates(yautja).Position - yautjaStartPos).Length(), Is.LessThan(0.1f),
                "Weed Ripple must not knock back Yautja.");
        });
    }

    [Test]
    public async Task ClosingBloomAutoRouteGrowsLatticeBlockingStandingMarinesOnly()
    {
        var map = await Pair.CreateTestMap();
        EntityUid drone = default;
        EntityUid marine = default;

        await Server.WaitAssertion(() =>
        {
            FillFloor(map);

            var anchorPos = map.GridCoords;
            var openTile1 = anchorPos.Offset(new Vector2(1, 0));
            var openTile2 = anchorPos.Offset(new Vector2(2, 0));

            var (hive, queen) = SpawnOvipositorQueen(anchorPos.Offset(new Vector2(0, 4)));

            var anchorWall = SSpawnAtPosition("WallXenoResin", anchorPos);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(anchorWall, hive);
            SpawnWeeds(hive, openTile1);
            SpawnWeeds(hive, openTile2);

            drone = SSpawnAtPosition("CMXenoDrone", anchorPos.Offset(new Vector2(0, -3)));
            SEntMan.System<SharedXenoHiveSystem>().SetHive(drone, hive);
            marine = SSpawnAtPosition("CMMobHuman", anchorPos.Offset(new Vector2(1, -3)));

            var ev = new CMUQueenClosingBloomActionEvent
            {
                Performer = queen,
                Target = openTile1,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, ev);
            Assert.That(ev.Handled, Is.True);

            var growths = SEntMan.EntityQueryEnumerator<CMUQueenClosingBloomGrowthComponent>();
            Assert.That(growths.MoveNext(out _, out _), Is.True,
                "Clicking an open weed tile near a valid anchor should auto-route Closing Bloom.");
        });

        // Tick past the 2-second growth delay so the resin lattice materializes.
        await Server.WaitRunTicks(80);

        await Server.WaitAssertion(() =>
        {
            var lattices = SEntMan.EntityQueryEnumerator<CMUQueenResinLatticeComponent, PhysicsComponent>();
            Assert.That(lattices.MoveNext(out var latticeUid, out _, out var latticeBody), Is.True,
                "Closing Bloom growth should spawn a resin lattice.");

            var droneBody = SEntMan.GetComponent<PhysicsComponent>(drone);
            var droneCollide = new PreventCollideEvent(latticeUid, drone, latticeBody, droneBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref droneCollide);
            Assert.That(droneCollide.Cancelled, Is.True, "Xenomorphs must pass freely through resin lattices.");

            var marineBody = SEntMan.GetComponent<PhysicsComponent>(marine);
            var standingCollide = new PreventCollideEvent(latticeUid, marine, latticeBody, marineBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref standingCollide);
            Assert.That(standingCollide.Cancelled, Is.False, "Standing marines must be blocked by resin lattices.");

            SEntMan.System<StandingStateSystem>().Down(marine, playSound: false, dropHeldItems: false);
            var downedCollide = new PreventCollideEvent(latticeUid, marine, latticeBody, marineBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref downedCollide);
            Assert.That(downedCollide.Cancelled, Is.True, "Knocked-down marines must be draggable through resin lattices.");
        });
    }

    [Test]
    public async Task ReclamationPulseReducesDragSlowdown()
    {
        var map = await Pair.CreateTestMap();
        EntityUid drone = default;
        EntityUid marine = default;

        await Server.WaitAssertion(() =>
        {
            FillFloor(map);

            var center = map.GridCoords;
            var (hive, queen) = SpawnOvipositorQueen(center.Offset(new Vector2(0, 4)));
            SpawnWeeds(hive, center);

            drone = SSpawnAtPosition("CMXenoDrone", center);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(drone, hive);
            marine = SSpawnAtPosition("CMMobHuman", center.Offset(new Vector2(1, 0)));

            var ev = new CMUQueenReclamationPulseActionEvent
            {
                Performer = queen,
                Target = center,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, ev);
            Assert.That(ev.Handled, Is.True);
        });

        // Tick past the 1-second telegraph so the Reclamation Pulse activates.
        await Server.WaitRunTicks(45);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<CMUQueenReclamationPulseComponent>(drone), Is.True,
                "Xenomorphs inside an active Reclamation Pulse cloud should receive the drag-speed buff.");

            var slowEv = new PullSlowdownAttemptEvent(marine);
            SEntMan.EventBus.RaiseLocalEvent(drone, ref slowEv);
            Assert.That(slowEv.SlowdownReduction, Is.GreaterThan(0f),
                "Reclamation Pulse must report positive drag slowdown reduction.");
        });
    }

    [Test]
    public async Task BroodAegisMirrorsPheromonesAndEnforcesCasteExemptions()
    {
        var map = await Pair.CreateTestMap();
        EntityUid hive = default;
        EntityUid queen = default;
        EntityUid node = default;
        EntityUid centerWeeds = default;
        EntityUid drone = default;
        EntityUid defender = default;
        EntityUid despoiler = default;
        EntityUid crusher = default;
        EntityUid hedgehog = default;
        EntityUid valkyrie = default;
        EntityUid auraQueen = default;
        EntityUid carrier = default;
        var droneArmorWithAegis = 0;
        var droneArmorWithHiveAegis = 0;
        var defenderArmorWithAegis = 0;
        var defenderArmorWithHiveAegis = 0;
        var despoilerArmorWithAegis = 0;
        var despoilerArmorWithHiveAegis = 0;
        var crusherArmorWithAegis = 0;
        var hedgehogArmorWithAegis = 0;
        var valkyrieArmorWithAegis = 0;
        var queenArmorWithAegis = 0;

        await Server.WaitAssertion(() =>
        {
            FillFloor(map);
            var maps = SEntMan.System<SharedMapSystem>();
            maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(0, 20), map.Tile.Tile);

            var center = map.GridCoords;
            var (h, q) = SpawnOvipositorQueen(center.Offset(new Vector2(0, 20)));
            hive = h;
            queen = q;
            centerWeeds = SpawnWeeds(hive, center);

            var hives = SEntMan.System<SharedXenoHiveSystem>();
            node = SSpawnAtPosition("CMUQueenBroodAegis", center);
            hives.SetHive(node, hive);
            SEntMan.GetComponent<CMUQueenBroodAegisComponent>(node).Queen = queen;

            drone = SSpawnAtPosition("CMXenoDrone", center.Offset(new Vector2(1, 0)));
            defender = SSpawnAtPosition("CMXenoDefender", center.Offset(new Vector2(0, -1)));
            despoiler = SSpawnAtPosition("RMCXenoDespoiler", center.Offset(new Vector2(-2, 0)));
            crusher = SSpawnAtPosition("RMCXenoCrusher", center.Offset(new Vector2(-1, 0)));
            hedgehog = SSpawnAtPosition("RMCXenoRavagerHedgehog", center.Offset(new Vector2(2, 0)));
            valkyrie = SSpawnAtPosition("RMCXenoPraetorianValkyrie", center.Offset(new Vector2(0, 2)));
            auraQueen = SSpawnAtPosition("CMXenoQueen", center.Offset(new Vector2(0, -2)));
            carrier = SSpawnAtPosition("CMXenoCarrier", center.Offset(new Vector2(0, 1)));
            hives.SetHive(drone, hive);
            hives.SetHive(defender, hive);
            hives.SetHive(despoiler, hive);
            hives.SetHive(crusher, hive);
            hives.SetHive(hedgehog, hive);
            hives.SetHive(valkyrie, hive);
            hives.SetHive(auraQueen, hive);
            hives.SetHive(carrier, hive);

            // 1. Warding: Drone gets armor bonus, Crusher is exempt.
            var queenActive = SEntMan.EnsureComponent<XenoActivePheromonesComponent>(queen);
            queenActive.Pheromones = XenoPheromones.Warding;
        });

        await Server.WaitRunTicks(35);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<XenoActivePheromonesComponent>(node), Is.True,
                "Brood Aegis should mirror the ovipositor Queen's active pheromones.");
            Assert.That(SEntMan.HasComponent<CMUQueenBroodAegisAuraComponent>(drone), Is.True);
            Assert.That(SEntMan.HasComponent<CMUQueenBroodAegisAuraComponent>(crusher), Is.True);

            var droneArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(drone, ref droneArmor);
            var defenderArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(defender, ref defenderArmor);
            var despoilerArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(despoiler, ref despoilerArmor);
            var crusherArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(crusher, ref crusherArmor);
            var hedgehogArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(hedgehog, ref hedgehogArmor);
            var valkyrieArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(valkyrie, ref valkyrieArmor);
            var queenArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(auraQueen, ref queenArmor);

            droneArmorWithAegis = droneArmor.XenoArmor;
            defenderArmorWithAegis = defenderArmor.XenoArmor;
            despoilerArmorWithAegis = despoilerArmor.XenoArmor;
            crusherArmorWithAegis = crusherArmor.XenoArmor;
            hedgehogArmorWithAegis = hedgehogArmor.XenoArmor;
            valkyrieArmorWithAegis = valkyrieArmor.XenoArmor;
            queenArmorWithAegis = queenArmor.XenoArmor;

            // Upgrade weeds under the Brood Aegis to hive weeds and re-check capped armor.
            SEntMan.DeleteEntity(centerWeeds);
            SpawnWeeds(hive, map.GridCoords, "XenoHiveWeeds");
        });

        await Server.WaitRunTicks(35);

        await Server.WaitAssertion(() =>
        {
            var droneHiveArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(drone, ref droneHiveArmor);
            var defenderHiveArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(defender, ref defenderHiveArmor);
            var despoilerHiveArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(despoiler, ref despoilerHiveArmor);

            droneArmorWithHiveAegis = droneHiveArmor.XenoArmor;
            defenderArmorWithHiveAegis = defenderHiveArmor.XenoArmor;
            despoilerArmorWithHiveAegis = despoilerHiveArmor.XenoArmor;

            // 2. Frenzy: Drone gets max tackle reduced by 1, Carrier is exempt.
            SEntMan.GetComponent<XenoActivePheromonesComponent>(queen).Pheromones = XenoPheromones.Frenzy;
        });

        await Server.WaitRunTicks(35);

        await Server.WaitAssertion(() =>
        {
            var droneTackle = new RMCGetTackleEvent(2, 4);
            SEntMan.EventBus.RaiseLocalEvent(drone, ref droneTackle);
            Assert.That(droneTackle.Max, Is.EqualTo(3),
                "Brood Aegis Frenzy must reduce max tackle attempts by 1 for eligible castes.");

            var carrierTackle = new RMCGetTackleEvent(2, 4);
            SEntMan.EventBus.RaiseLocalEvent(carrier, ref carrierTackle);
            Assert.That(carrierTackle.Max, Is.EqualTo(4),
                "Carriers must be exempt from Brood Aegis Frenzy max-tackle reduction.");

            // 3. Dismounting ovipositor clears mirrored pheromones and aura buffs.
            SEntMan.RemoveComponent<XenoAttachedOvipositorComponent>(queen);
        });

        await Server.WaitRunTicks(35);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<XenoActivePheromonesComponent>(node), Is.False,
                "Brood Aegis must stop mirroring pheromones when the Queen leaves ovipositor.");
            Assert.That(SEntMan.HasComponent<CMUQueenBroodAegisAuraComponent>(drone), Is.False);

            var droneArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(drone, ref droneArmorWithoutAegis);
            var defenderArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(defender, ref defenderArmorWithoutAegis);
            var despoilerArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(despoiler, ref despoilerArmorWithoutAegis);
            var crusherArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(crusher, ref crusherArmorWithoutAegis);
            var hedgehogArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(hedgehog, ref hedgehogArmorWithoutAegis);
            var valkyrieArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(valkyrie, ref valkyrieArmorWithoutAegis);
            var queenArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(auraQueen, ref queenArmorWithoutAegis);

            Assert.That(droneArmorWithAegis, Is.EqualTo(droneArmorWithoutAegis.XenoArmor + 10),
                "Brood Aegis Warding on normal weeds must grant +10 armor to eligible xenos.");
            Assert.That(droneArmorWithHiveAegis, Is.EqualTo(droneArmorWithoutAegis.XenoArmor + 15),
                "Brood Aegis Warding on hive weeds must grant +15 armor to eligible xenos.");
            Assert.That(defenderArmorWithAegis, Is.EqualTo(defenderArmorWithoutAegis.XenoArmor + 5),
                "Defenders must receive a flat +5 Brood Aegis Warding armor bonus on normal weeds.");
            Assert.That(defenderArmorWithHiveAegis, Is.EqualTo(defenderArmorWithoutAegis.XenoArmor + 5),
                "Defenders must remain capped at +5 Brood Aegis Warding armor bonus on hive weeds.");
            Assert.That(despoilerArmorWithAegis, Is.EqualTo(despoilerArmorWithoutAegis.XenoArmor + 5),
                "Despoilers must receive a flat +5 Brood Aegis Warding armor bonus on normal weeds.");
            Assert.That(despoilerArmorWithHiveAegis, Is.EqualTo(despoilerArmorWithoutAegis.XenoArmor + 5),
                "Despoilers must remain capped at +5 Brood Aegis Warding armor bonus on hive weeds.");
            Assert.That(crusherArmorWithAegis, Is.EqualTo(crusherArmorWithoutAegis.XenoArmor),
                "Crushers must be exempt from Brood Aegis Warding armor bonus.");
            Assert.That(hedgehogArmorWithAegis, Is.EqualTo(hedgehogArmorWithoutAegis.XenoArmor),
                "Hedgehog Ravagers must be exempt from Brood Aegis Warding armor bonus.");
            Assert.That(valkyrieArmorWithAegis, Is.EqualTo(valkyrieArmorWithoutAegis.XenoArmor),
                "Valkyrie Praetorians must be exempt from Brood Aegis Warding armor bonus.");
            Assert.That(queenArmorWithAegis, Is.EqualTo(queenArmorWithoutAegis.XenoArmor),
                "Queens must be exempt from Brood Aegis Warding armor bonus.");
        });
    }
}
