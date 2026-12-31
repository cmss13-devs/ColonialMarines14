#pragma warning disable RA0002 // Inspect component state in integration tests alongside real system updates.
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Actions;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Pulling;
using Content.Shared._RMC14.Stun;
using Content.Shared._RMC14.Tackle;
using Content.Shared._RMC14.Xenonids.Abduct;
using Content.Shared._RMC14.Xenonids.Egg;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Hook;
using Content.Shared._RMC14.Xenonids.Pheromones;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared._RMC14.Xenonids.TailSeize;
using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.Actions;
using Content.Shared.CMU14.Xenonids.Queen;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Physics;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using NewStatusEffectsSystem = Content.Shared.StatusEffectNew.StatusEffectsSystem;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;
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
    public async Task WeedRipplePullsDisorientsLingersSurgesAndHitsHostileXenos()
    {
        var map = await Pair.CreateTestMap();
        EntityUid rippleEntity = default;
        EntityUid marine = default;
        EntityUid rifle = default;
        EntityUid lateMarine = default;
        EntityUid friendlyDrone = default;
        EntityUid hostileDrone = default;
        Vector2 centerPos = default;
        Vector2 marineStartPos = default;
        Angle baselineMinAngle = default;
        float friendlyDamageBefore = 0f;

        await Server.WaitAssertion(() =>
        {
            FillFloor(map, radius: 6);

            var center = map.GridCoords;
            var marineTile = center.Offset(new Vector2(-2, 0));
            var outerRegularTile = center.Offset(new Vector2(3, 0));
            var friendlyTile = center.Offset(new Vector2(0, 1));
            var hostileTile = center.Offset(new Vector2(0, -1));
            var safeTile = center.Offset(new Vector2(5, 0));

            var (hive, queen) = SpawnOvipositorQueen(center.Offset(new Vector2(0, 5)));
            var rivalHive = SSpawnAtPosition("CMXenoHive", center.Offset(new Vector2(0, -5)));

            // Hive weed center reaches regular weeds up to radius 3.
            SpawnWeeds(hive, center, "XenoHiveWeeds");
            SpawnWeeds(hive, center.Offset(new Vector2(-1, 0)));
            SpawnWeeds(hive, marineTile);
            SpawnWeeds(hive, outerRegularTile);
            SpawnWeeds(hive, friendlyTile);
            SpawnWeeds(hive, hostileTile);

            marine = SSpawnAtPosition("CMMobHuman", marineTile);
            rifle = SSpawnAtPosition("WeaponRifleM4SPR", marineTile);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(marine, rifle), Is.True);

            var guns = SEntMan.System<SharedGunSystem>();
            guns.RefreshModifiers(rifle);
            baselineMinAngle = SEntMan.GetComponent<GunComponent>(rifle).MinAngleModified;

            lateMarine = SSpawnAtPosition("CMMobHuman", safeTile);

            friendlyDrone = SSpawnAtPosition("CMXenoDrone", friendlyTile);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(friendlyDrone, hive);
            var damageable = SEntMan.System<DamageableSystem>();
            damageable.TryChangeDamage(friendlyDrone, new DamageSpecifier { DamageDict = { ["Blunt"] = 60 } }, true);
            friendlyDamageBefore = (float) SEntMan.GetComponent<DamageableComponent>(friendlyDrone).TotalDamage;
            Assert.That(friendlyDamageBefore, Is.GreaterThan(0f));

            hostileDrone = SSpawnAtPosition("CMXenoDrone", hostileTile);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(hostileDrone, rivalHive);

            var xforms = SEntMan.System<SharedTransformSystem>();
            centerPos = xforms.ToMapCoordinates(center).Position;
            marineStartPos = xforms.GetMapCoordinates(marine).Position;

            var ev = new CMUQueenWeedRippleActionEvent
            {
                Performer = queen,
                Target = center,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, ev);
            Assert.That(ev.Handled, Is.True);

            var query = SEntMan.EntityQueryEnumerator<CMUQueenWeedRippleTelegraphComponent>();
            Assert.That(query.MoveNext(out rippleEntity, out var comp), Is.True);
            Assert.That(comp.AffectedTiles, Does.Contain(comp.CenterTile + new Vector2i(3, 0)),
                "Hive-weed center ripple must extend across regular same-hive weeds up to radius 3.");
        });

        // Tick to ~1.0s into the 1.5s telegraph so the pre-detonation snare activates before detonation.
        await Server.WaitRunTicks(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.TryGetComponent<CMUQueenRippleSlowComponent>(marine, out var preSlow), Is.True,
                "Marines inside the final 0.75s of the Weed Ripple telegraph must be pre-snared.");
            Assert.That(preSlow!.SpeedMultiplier, Is.EqualTo(0.85f).Within(0.01f));
            Assert.That(SEntMan.HasComponent<CMUQueenWeedRippleImmunityComponent>(marine), Is.False,
                "Weed Ripple must not detonate before the 1.5s telegraph finishes.");
        });

        // Tick past the 1.5s telegraph and active detonation window (to ~2.1s total).
        await Server.WaitRunTicks(35);

        await Server.WaitAssertion(() =>
        {
            var xforms = SEntMan.System<SharedTransformSystem>();

            Assert.That(SEntMan.HasComponent<CMUQueenWeedRippleImmunityComponent>(marine), Is.True,
                "Marine on affected weeds must be hit on detonation.");
            Assert.That(SEntMan.TryGetComponent<CMUQueenRippleSlowComponent>(marine, out var hitSlow), Is.True);
            Assert.That(hitSlow!.SpeedMultiplier, Is.EqualTo(0.60f).Within(0.01f),
                "Detonation hit must upgrade pre-snare to the stronger hit slow.");

            Assert.That(SEntMan.HasComponent<CMUQueenRippleDisorientComponent>(marine), Is.True,
                "Detonation hit must disorient the target.");

            // Knockdown drops held items; re-equipping a gun while disoriented must apply scatter, and dropping must clear it.
            var hands = SEntMan.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(marine, rifle, checkActionBlocker: false), Is.True);
            Assert.That(SEntMan.HasComponent<CMUQueenRippleScatterComponent>(rifle), Is.True,
                "Held gun must receive scatter penalty while holder is disoriented.");

            var scatteredMinAngle = SEntMan.GetComponent<GunComponent>(rifle).MinAngleModified;
            Assert.That(scatteredMinAngle.Degrees, Is.GreaterThan(baselineMinAngle.Degrees),
                "Weed Ripple scatter must increase gun MinAngle.");

            Assert.That(hands.TryDrop(marine, rifle, checkActionBlocker: false), Is.True);
            Assert.That(SEntMan.HasComponent<CMUQueenRippleScatterComponent>(rifle), Is.False,
                "Dropping the gun must remove the Weed Ripple scatter penalty from the weapon.");

            var marinePosAfter = xforms.GetMapCoordinates(marine).Position;
            Assert.That((marinePosAfter - centerPos).Length(), Is.LessThan((marineStartPos - centerPos).Length() - 0.1f),
                "Weed Ripple must pull hit targets inward toward the center.");

            Assert.That(SEntMan.HasComponent<CMUQueenWeedRippleImmunityComponent>(hostileDrone), Is.True,
                "Weed Ripple must hit rival-hive hostile xenomorphs.");

            Assert.That(SEntMan.HasComponent<CMUQueenRippleXenoSurgeComponent>(friendlyDrone), Is.True,
                "Friendly same-hive xenomorphs on affected weeds must receive a speed surge on detonation.");
            var friendlyDamageAfter = (float) SEntMan.GetComponent<DamageableComponent>(friendlyDrone).TotalDamage;
            Assert.That(friendlyDamageAfter, Is.LessThan(friendlyDamageBefore),
                "Friendly same-hive xenomorphs on affected weeds must receive a heal pulse on detonation.");

            // Move a fresh marine onto a surviving weed tile during the lingering churned-weeds window.
            xforms.SetCoordinates(lateMarine, map.GridCoords.Offset(new Vector2(3, 0)));
        });

        await Server.WaitRunTicks(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(rippleEntity), Is.True,
                "Ripple entity must remain active during the lingering churned-weeds phase.");
            Assert.That(SEntMan.TryGetComponent<CMUQueenRippleSlowComponent>(lateMarine, out var lingeringSlow), Is.True,
                "Hostiles stepping onto churned weeds after detonation must be slowed.");
            Assert.That(lingeringSlow!.SpeedMultiplier, Is.EqualTo(0.75f).Within(0.01f));
            Assert.That(SEntMan.HasComponent<CMUQueenWeedRippleImmunityComponent>(lateMarine), Is.False,
                "Lingering churned weeds must slow without applying full detonation hit immunity.");
        });
    }

    [Test]
    public async Task WeedRippleDetonatesSurvivingTilesWhenCenterWeedIsCleared()
    {
        var map = await Pair.CreateTestMap();
        EntityUid rippleEntity = default;
        EntityUid centerWeed = default;
        EntityUid survivingMarine = default;
        Vector2i survivingOffset = new(1, 0);

        await Server.WaitAssertion(() =>
        {
            FillFloor(map);

            var center = map.GridCoords;
            var survivingTile = center.Offset(new Vector2(1, 0));
            var (hive, queen) = SpawnOvipositorQueen(center.Offset(new Vector2(0, 4)));

            centerWeed = SpawnWeeds(hive, center);
            SpawnWeeds(hive, survivingTile);
            survivingMarine = SSpawnAtPosition("CMMobHuman", survivingTile);

            var ev = new CMUQueenWeedRippleActionEvent
            {
                Performer = queen,
                Target = center,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, ev);
            Assert.That(ev.Handled, Is.True);

            var query = SEntMan.EntityQueryEnumerator<CMUQueenWeedRippleTelegraphComponent>();
            Assert.That(query.MoveNext(out rippleEntity, out _), Is.True);

            // Clear only the center weed tile before detonation.
            SEntMan.DeleteEntity(centerWeed);
        });

        await Server.WaitRunTicks(55);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.TryGetComponent<CMUQueenWeedRippleTelegraphComponent>(rippleEntity, out var comp), Is.True);
            Assert.That(comp!.Activated, Is.True);
            Assert.That(comp.ImpactTile, Is.EqualTo(comp.CenterTile + survivingOffset),
                "When the center weed is cleared, ImpactTile must fall back to the nearest surviving weed tile.");
            Assert.That(SEntMan.HasComponent<CMUQueenWeedRippleImmunityComponent>(survivingMarine), Is.True,
                "Marines on surviving surrounding weeds must still be hit when only the center weed was cleared.");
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

        // Tick past the faster 0.9s + step growth delay so the resin lattice materializes.
        await Server.WaitRunTicks(40);

        await Server.WaitAssertion(() =>
        {
            var lattices = SEntMan.EntityQueryEnumerator<CMUQueenResinLatticeComponent, PhysicsComponent>();
            Assert.That(lattices.MoveNext(out var latticeUid, out _, out var latticeBody), Is.True,
                "Closing Bloom growth should spawn a resin lattice.");

            var droneBody = SEntMan.GetComponent<PhysicsComponent>(drone);
            var droneCollide = new PreventCollideEvent(latticeUid, drone, latticeBody, droneBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref droneCollide);
            Assert.That(droneCollide.Cancelled, Is.True, "Same-hive xenomorphs must pass freely through resin lattices.");

            var marineBody = SEntMan.GetComponent<PhysicsComponent>(marine);
            var standingCollide = new PreventCollideEvent(latticeUid, marine, latticeBody, marineBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref standingCollide);
            Assert.That(standingCollide.Cancelled, Is.False, "Standing marines must be blocked by resin lattices.");

            // Healthy prone/resting marines must not be able to voluntarily crawl straight through the cutoff.
            SEntMan.System<StandingStateSystem>().Down(marine, playSound: false, dropHeldItems: false);
            var proneCollide = new PreventCollideEvent(latticeUid, marine, latticeBody, marineBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref proneCollide);
            Assert.That(proneCollide.Cancelled, Is.False, "Healthy prone marines must still be blocked by resin lattices.");

            // Actively knocked-down marines must pass through so drags/throws are never stuck.
            Assert.That(SEntMan.System<SharedStunSystem>().TryKnockdown(marine, TimeSpan.FromSeconds(2), true), Is.True);
            var knockedCollide = new PreventCollideEvent(latticeUid, marine, latticeBody, marineBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref knockedCollide);
            Assert.That(knockedCollide.Cancelled, Is.True, "Knocked-down marines must pass through resin lattices.");

            // Standing marine being pulled by a friendly xeno must also pass through.
            SEntMan.RemoveComponent<KnockedDownComponent>(marine);
            SEntMan.System<StandingStateSystem>().Stand(marine, force: true);
            Assert.That(SEntMan.System<PullingSystem>().TryStartPull(drone, marine), Is.True);
            var pulledCollide = new PreventCollideEvent(latticeUid, marine, latticeBody, marineBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref pulledCollide);
            Assert.That(pulledCollide.Cancelled, Is.True, "Marines dragged by friendly xenomorphs must pass through resin lattices.");
        });
    }

    [Test]
    public async Task ClosingBloomAnchorsOnWeededWallsUsesPathHiveWeedsAndCleansUpAnchorFx()
    {
        var map = await Pair.CreateTestMap();
        EntityUid queen = default;
        EntityUid hive = default;
        EntityCoordinates leftWallCoords = default;
        EntityCoordinates rightWallCoords = default;
        EntityCoordinates midTile = default;

        await Server.WaitAssertion(() =>
        {
            FillFloor(map, radius: 6);

            leftWallCoords = map.GridCoords.Offset(new Vector2(-4, 0));
            rightWallCoords = map.GridCoords.Offset(new Vector2(4, 0));
            midTile = map.GridCoords;

            (hive, queen) = SpawnOvipositorQueen(map.GridCoords.Offset(new Vector2(0, 5)));

            // Bare map walls without wall weeds must NOT anchor Closing Bloom.
            SSpawnAtPosition("RMCWallHybrisaRock", leftWallCoords);
            SSpawnAtPosition("RMCWallHybrisaRock", rightWallCoords);
            for (var x = -3; x <= 3; x++)
            {
                SpawnWeeds(hive, map.GridCoords.Offset(new Vector2(x, 0)), x == 0 ? "XenoHiveWeeds" : "XenoWeeds");
            }

            var bareWallEv = new CMUQueenClosingBloomActionEvent
            {
                Performer = queen,
                Target = leftWallCoords,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, bareWallEv);
            Assert.That(SEntMan.GetComponent<CMUQueenOvipositorAbilityComponent>(queen).ClosingBloomAnchor, Is.Null,
                "Bare unweeded walls must not be accepted as Closing Bloom anchors.");

            // Add same-hive wall weeds to both walls; 2-click select then cancel must clean up AnchorFx.
            var leftWallWeeds = SSpawnAtPosition("XenoWeedsWall", leftWallCoords);
            SEntMan.EnsureComponent<XenoWallWeedsComponent>(leftWallWeeds);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(leftWallWeeds, hive);

            var rightWallWeeds = SSpawnAtPosition("XenoWeedsWall", rightWallCoords);
            SEntMan.EnsureComponent<XenoWallWeedsComponent>(rightWallWeeds);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(rightWallWeeds, hive);

            var selectAnchorEv = new CMUQueenClosingBloomActionEvent
            {
                Performer = queen,
                Target = leftWallCoords,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, selectAnchorEv);
            var oviComp = SEntMan.GetComponent<CMUQueenOvipositorAbilityComponent>(queen);
            Assert.That(oviComp.ClosingBloomAnchor, Is.Not.Null,
                "Weeded walls must be accepted as Closing Bloom anchors.");
            Assert.That(oviComp.ClosingBloomAnchorFx, Is.Not.Null);
            var anchorFx = oviComp.ClosingBloomAnchorFx!.Value;
            Assert.That(SEntMan.EntityExists(anchorFx), Is.True);

            var cancelAnchorEv = new CMUQueenClosingBloomActionEvent
            {
                Performer = queen,
                Target = leftWallCoords,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, cancelAnchorEv);
            Assert.That(oviComp.ClosingBloomAnchor, Is.Null);
            Assert.That(SEntMan.Deleted(anchorFx) || SEntMan.IsQueuedForDeletion(anchorFx), Is.True,
                "Cancelling Closing Bloom anchor must delete the anchor FX immediately.");

            // Auto-route across the 7-tile corridor between the two weeded map walls using hive weeds on the floor.
            var autoRouteEv = new CMUQueenClosingBloomActionEvent
            {
                Performer = queen,
                Target = midTile,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, autoRouteEv);
            Assert.That(autoRouteEv.Handled, Is.True,
                "Auto-route must bridge two weeded map walls up to 7 tiles apart when hive weeds lie on the path.");

            var growthCount = 0;
            var growths = SEntMan.EntityQueryEnumerator<CMUQueenClosingBloomGrowthComponent>();
            while (growths.MoveNext(out _, out var growth))
            {
                growthCount++;
                Assert.That(growth.IsHiveWeeds, Is.True);
            }

            Assert.That(growthCount, Is.EqualTo(7));
        });

        await Server.WaitRunTicks(45);

        await Server.WaitAssertion(() =>
        {
            var latticeCount = 0;
            var lattices = SEntMan.EntityQueryEnumerator<CMUQueenResinLatticeComponent, TimedDespawnComponent>();
            while (lattices.MoveNext(out var uid, out _, out var despawn))
            {
                latticeCount++;
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID, Is.EqualTo("CMUQueenResinLatticeHive"),
                    "Hive-weed-powered Closing Bloom must spawn CMUQueenResinLatticeHive.");
                Assert.That(despawn.Lifetime, Is.InRange(20f, 22f),
                    "Hive-weed Closing Bloom lattices must have the extended 22s lifetime.");
            }

            Assert.That(latticeCount, Is.EqualTo(7));
        });
    }

    [Test]
    public async Task ClosingBloomBlocksBulletsAllowsXenoProjectilesAndSynergizesWithOppressor()
    {
        var map = await Pair.CreateTestMap();
        EntityUid latticeUid = default;
        EntityUid marine = default;
        EntityUid oppressor = default;
        EntityUid drone = default;
        TimeSpan abductCooldownEndBefore = default;

        await Server.WaitAssertion(() =>
        {
            FillFloor(map, radius: 5);

            var anchorPos = map.GridCoords;
            var latticePos = anchorPos.Offset(new Vector2(1, 0));
            var (hive, queen) = SpawnOvipositorQueen(anchorPos.Offset(new Vector2(0, 4)));
            var rivalHive = SSpawnAtPosition("CMXenoHive", anchorPos.Offset(new Vector2(0, -4)));

            var anchorWall = SSpawnAtPosition("WallXenoResin", anchorPos);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(anchorWall, hive);
            SpawnWeeds(hive, latticePos);

            oppressor = SSpawnAtPosition("RMCXenoPraetorianOppressor", anchorPos.Offset(new Vector2(1, 1)));
            SEntMan.System<SharedXenoHiveSystem>().SetHive(oppressor, hive);

            drone = SSpawnAtPosition("CMXenoDrone", anchorPos.Offset(new Vector2(1, -1)));
            SEntMan.System<SharedXenoHiveSystem>().SetHive(drone, hive);

            marine = SSpawnAtPosition("CMMobHuman", anchorPos.Offset(new Vector2(2, 0)));

            var castEv = new CMUQueenClosingBloomActionEvent
            {
                Performer = queen,
                Target = latticePos,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, castEv);
            Assert.That(castEv.Handled, Is.True);
        });

        await Server.WaitRunTicks(40);

        await Server.WaitAssertion(() =>
        {
            var lattices = SEntMan.EntityQueryEnumerator<CMUQueenResinLatticeComponent, PhysicsComponent, FixturesComponent>();
            Assert.That(lattices.MoveNext(out latticeUid, out _, out var latticeBody, out var fixtures), Is.True);
            Assert.That((fixtures.Fixtures["fix1"].CollisionLayer & (int) CollisionGroup.BulletImpassable) != 0, Is.True,
                "Closing Bloom lattice must carry BulletImpassable to block marine gunfire.");

            var hive = SEntMan.GetComponent<HiveMemberComponent>(latticeUid).Hive!.Value;
            var rivalHive = SEntMan.EntityQueryEnumerator<HiveComponent>();
            EntityUid otherHive = default;
            while (rivalHive.MoveNext(out var candidateHive, out _))
            {
                if (candidateHive != hive)
                {
                    otherHive = candidateHive;
                    break;
                }
            }

            // Marine bullet must NOT be exempted (blocked by BulletImpassable).
            var bullet = SSpawnAtPosition("BulletRifle10x24mm", map.GridCoords.Offset(new Vector2(3, 0)));
            var bulletBody = SEntMan.GetComponent<PhysicsComponent>(bullet);
            var bulletCollide = new PreventCollideEvent(latticeUid, bullet, latticeBody, bulletBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref bulletCollide);
            Assert.That(bulletCollide.Cancelled, Is.False, "Marine bullets must be blocked by Closing Bloom.");

            // Friendly Tail Hook and friendly acid spit must pass through freely.
            var hookProj = SSpawnAtPosition("XenoOppressorTailHook", map.GridCoords.Offset(new Vector2(1, 1)));
            SEntMan.System<SharedXenoHiveSystem>().SetHive(hookProj, hive);
            var hookBody = SEntMan.GetComponent<PhysicsComponent>(hookProj);
            var hookCollide = new PreventCollideEvent(latticeUid, hookProj, latticeBody, hookBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref hookCollide);
            Assert.That(hookCollide.Cancelled, Is.True, "Friendly Oppressor Tail Hook must pass through Closing Bloom.");

            var spitProj = SSpawnAtPosition("XenoAcidBallSpitProjectile", map.GridCoords.Offset(new Vector2(1, 1)));
            SEntMan.System<SharedXenoHiveSystem>().SetHive(spitProj, hive);
            var spitBody = SEntMan.GetComponent<PhysicsComponent>(spitProj);
            var spitCollide = new PreventCollideEvent(latticeUid, spitProj, latticeBody, spitBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref spitCollide);
            Assert.That(spitCollide.Cancelled, Is.True, "Friendly same-hive xeno projectiles must pass through Closing Bloom.");

            // Rival-hive xeno projectile must still be blocked.
            var rivalSpit = SSpawnAtPosition("XenoAcidBallSpitProjectile", map.GridCoords.Offset(new Vector2(3, 0)));
            SEntMan.System<SharedXenoHiveSystem>().SetHive(rivalSpit, otherHive);
            var rivalSpitBody = SEntMan.GetComponent<PhysicsComponent>(rivalSpit);
            var rivalCollide = new PreventCollideEvent(latticeUid, rivalSpit, latticeBody, rivalSpitBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref rivalCollide);
            Assert.That(rivalCollide.Cancelled, Is.False, "Rival-hive xeno projectiles must be blocked by Closing Bloom.");

            // Put Oppressor's Abduct on cooldown so we can verify the Web-Snag cooldown refund.
            var actions = SEntMan.System<SharedActionsSystem>();
            var rmcActions = SEntMan.System<SharedRMCActionsSystem>();
            var timing = Server.ResolveDependency<IGameTiming>();
            foreach (var action in rmcActions.GetActionsWithEvent<XenoAbductActionEvent>(oppressor))
            {
                actions.SetCooldown(action.AsNullable(), TimeSpan.FromSeconds(10));
                abductCooldownEndBefore = action.Comp.Cooldown!.Value.End;
            }
            Assert.That(abductCooldownEndBefore, Is.GreaterThan(timing.CurTime));

            // Hook the standing marine with the Oppressor and cross the lattice.
            var hookSys = SEntMan.System<XenoHookSystem>();
            var oppHookComp = SEntMan.GetComponent<XenoHookComponent>(oppressor);
            Assert.That(hookSys.TryHookTarget((oppressor, oppHookComp), marine), Is.True);
            SEntMan.EnsureComponent<VictimTailSeizedComponent>(marine);

            var marineBody = SEntMan.GetComponent<PhysicsComponent>(marine);
            var hookedCollide = new PreventCollideEvent(latticeUid, marine, latticeBody, marineBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref hookedCollide);
            Assert.That(hookedCollide.Cancelled, Is.True, "Standing marines pulled by a friendly Oppressor must pass through Closing Bloom.");
        });

        // Tick once to process pending Web-Snag and Oppressor aura buff updates.
        await Server.WaitRunTicks(10);

        await Server.WaitAssertion(() =>
        {
            var statusEffects = SEntMan.System<NewStatusEffectsSystem>();
            Assert.That(SEntMan.TryGetComponent<CMUQueenBloomSnagComponent>(marine, out var snag), Is.True,
                "Marines pulled through Closing Bloom by an Oppressor must receive Web-Snag slow.");
            Assert.That(snag!.SpeedMultiplier, Is.EqualTo(0.55f).Within(0.01f));
            Assert.That(statusEffects.HasStatusEffect(marine, RMCDazedSystem.StatusEffectDazed), Is.True,
                "Marines pulled through Closing Bloom by an Oppressor must be briefly dazed.");

            var rmcActions = SEntMan.System<SharedRMCActionsSystem>();
            foreach (var action in rmcActions.GetActionsWithEvent<XenoAbductActionEvent>(oppressor))
            {
                Assert.That(action.Comp.Cooldown!.Value.End, Is.LessThan(abductCooldownEndBefore - TimeSpan.FromSeconds(1.5)),
                    "Web-Snagging a marine through Closing Bloom must shave cooldown off Oppressor's Abduct.");
            }

            Assert.That(SEntMan.TryGetComponent<CMUQueenBloomOppressorBuffComponent>(oppressor, out var oppBuff), Is.True,
                "Friendly Oppressors near Closing Bloom must receive the speed buff.");
            Assert.That(oppBuff!.SpeedMultiplier, Is.EqualTo(1.10f).Within(0.01f));
            Assert.That(SEntMan.HasComponent<CMUQueenBloomOppressorBuffComponent>(drone), Is.False,
                "Non-Oppressor xenonids must not receive the Oppressor-specific Bloom buff.");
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

        // Tick past the 0.5-second telegraph so the Reclamation Pulse activates.
        await Server.WaitRunTicks(20);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.TryGetComponent<CMUQueenReclamationPulseComponent>(drone, out var pulse), Is.True,
                "Xenomorphs inside an active Reclamation Pulse cloud should receive the drag-speed buff.");
            Assert.That(pulse!.SlowdownReduction, Is.EqualTo(0.50f).Within(0.01f),
                "Regular-weed Reclamation Pulse must grant 50% drag slowdown reduction.");

            var slowEv = new PullSlowdownAttemptEvent(marine);
            SEntMan.EventBus.RaiseLocalEvent(drone, ref slowEv);
            Assert.That(slowEv.SlowdownReduction, Is.EqualTo(0.50f).Within(0.01f),
                "Reclamation Pulse must report 50% drag slowdown reduction on regular weeds.");
        });
    }

    [Test]
    public async Task ReclamationPulseLingersRelaysThroughBroodAegisGrantsPullArmorAndHealsPulledAlly()
    {
        var map = await Pair.CreateTestMap();
        EntityUid rescuer = default;
        EntityUid woundedAlly = default;
        EntityUid aegisDrone = default;
        var baseArmor = 0;
        var damageBefore = 0f;

        await Server.WaitAssertion(() =>
        {
            FillFloor(map, radius: 14);

            var center = map.GridCoords;
            var aegisPos = center.Offset(new Vector2(12, 0));
            var (hive, queen) = SpawnOvipositorQueen(center.Offset(new Vector2(0, 6)));

            SpawnWeeds(hive, center, "XenoHiveWeeds");
            SpawnWeeds(hive, aegisPos, "XenoHiveWeeds");

            var aegis = SSpawnAtPosition("CMUQueenBroodAegis", aegisPos);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(aegis, hive);

            rescuer = SSpawnAtPosition("CMXenoDrone", center);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(rescuer, hive);

            woundedAlly = SSpawnAtPosition("CMXenoRunner", center.Offset(new Vector2(0, -10)));
            SEntMan.System<SharedXenoHiveSystem>().SetHive(woundedAlly, hive);
            SEntMan.System<DamageableSystem>().TryChangeDamage(
                woundedAlly,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 60 } },
                true);
            damageBefore = (float) SEntMan.GetComponent<DamageableComponent>(woundedAlly).TotalDamage;
            Assert.That(damageBefore, Is.GreaterThan(0f));

            aegisDrone = SSpawnAtPosition("CMXenoDrone", aegisPos.Offset(new Vector2(1, 0)));
            SEntMan.System<SharedXenoHiveSystem>().SetHive(aegisDrone, hive);

            var castEv = new CMUQueenReclamationPulseActionEvent
            {
                Performer = queen,
                Target = center,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, castEv);
            Assert.That(castEv.Handled, Is.True);
        });

        // Tick past the 0.5-second telegraph.
        await Server.WaitRunTicks(20);

        await Server.WaitAssertion(() =>
        {
            var timing = Server.ResolveDependency<IGameTiming>();
            Assert.That(SEntMan.TryGetComponent<CMUQueenReclamationPulseComponent>(rescuer, out var pulse), Is.True,
                "Rescuer inside the hive-weed Reclamation Pulse cloud must receive the buff.");
            Assert.That(pulse!.IsHiveWeeds, Is.True);
            Assert.That(pulse.SlowdownReduction, Is.EqualTo(0.75f).Within(0.01f),
                "Hive-weed Reclamation Pulse must grant 75% drag slowdown reduction.");
            Assert.That(pulse.ExpiresAt, Is.GreaterThan(timing.CurTime + TimeSpan.FromSeconds(4)),
                "Reclamation Pulse must grant a lingering carry-out duration.");

            Assert.That(SEntMan.HasComponent<CMUQueenReclamationPulseComponent>(aegisDrone), Is.True,
                "Reclamation Pulse must relay bursts through same-hive Brood Aegis nodes.");

            // Move rescuer far outside the cloud and verify the buff lingers while rescuing a wounded ally.
            var xforms = SEntMan.System<SharedTransformSystem>();
            xforms.SetCoordinates(rescuer, map.GridCoords.Offset(new Vector2(0, -10)));
            var baseArmorEv = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(rescuer, ref baseArmorEv);
            baseArmor = baseArmorEv.XenoArmor;
        });

        await Server.WaitRunTicks(35);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<CMUQueenReclamationPulseComponent>(rescuer), Is.True,
                "Reclamation Pulse buff must linger well after stepping out of the cloud.");

            var pulling = SEntMan.System<PullingSystem>();
            Assert.That(pulling.TryStartPull(rescuer, woundedAlly), Is.True);

            var armorWhilePullingEv = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(rescuer, ref armorWhilePullingEv);
            Assert.That(armorWhilePullingEv.XenoArmor, Is.EqualTo(baseArmor + 8),
                "Hive-weed Reclamation Pulse must grant +8 extraction armor while actively pulling a mob.");
        });

        await Server.WaitRunTicks(35);

        await Server.WaitAssertion(() =>
        {
            var damageAfter = (float) SEntMan.GetComponent<DamageableComponent>(woundedAlly).TotalDamage;
            Assert.That(damageAfter, Is.LessThan(damageBefore),
                "Dragging a wounded friendly xeno under Reclamation Pulse must stabilize/heal them.");

            var pulling = SEntMan.System<PullingSystem>();
            var pullable = SEntMan.GetComponent<Content.Shared.Movement.Pulling.Components.PullableComponent>(woundedAlly);
            Assert.That(pulling.TryStopPull(woundedAlly, pullable), Is.True);

            var armorAfterStopEv = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(rescuer, ref armorAfterStopEv);
            Assert.That(armorAfterStopEv.XenoArmor, Is.EqualTo(baseArmor),
                "Extraction armor bonus must clear once pulling stops.");
        });
    }

    [Test]
    public async Task ReclamationPulseBroodSanctuaryPhasesRefreshesAndPaysOffAtAegisAndBloom()
    {
        var map = await Pair.CreateTestMap();
        EntityUid queen = default;
        EntityUid hive = default;
        EntityUid rescuer = default;
        EntityUid bystanderXeno = default;
        EntityUid blockerMarine = default;
        EntityUid healthyAlly = default;
        EntityUid woundedAlly = default;
        EntityUid captiveMarine = default;
        EntityUid latticeUid = default;
        EntityCoordinates aegisPos = default;
        TimeSpan queenCooldownBeforeAegis = default;
        TimeSpan queenCooldownAfterAegis = default;
        TimeSpan rescuerExpiresBeforeBloom = default;
        float woundedDamageBeforeDelivery = 0f;
        float rescuerPlasmaBeforeDelivery = 0f;

        await Server.WaitAssertion(() =>
        {
            FillFloor(map, radius: 18);

            var center = map.GridCoords;
            aegisPos = center.Offset(new Vector2(15, 0));
            var bloomAnchorPos = center.Offset(new Vector2(0, -4));
            var bloomTilePos = center.Offset(new Vector2(1, -4));
            (hive, queen) = SpawnOvipositorQueen(center.Offset(new Vector2(0, 6)));

            SpawnWeeds(hive, center);
            SpawnWeeds(hive, aegisPos);
            SpawnWeeds(hive, bloomTilePos);

            var aegis = SSpawnAtPosition("CMUQueenBroodAegis", aegisPos);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(aegis, hive);

            var bloomWall = SSpawnAtPosition("WallXenoResin", bloomAnchorPos);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(bloomWall, hive);

            rescuer = SSpawnAtPosition("CMXenoDrone", center);
            bystanderXeno = SSpawnAtPosition("CMXenoDrone", center.Offset(new Vector2(0, 1)));
            healthyAlly = SSpawnAtPosition("CMXenoRunner", center.Offset(new Vector2(-1, 0)));
            woundedAlly = SSpawnAtPosition("CMXenoRunner", center.Offset(new Vector2(-2, 0)));
            SEntMan.System<SharedXenoHiveSystem>().SetHive(rescuer, hive);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(bystanderXeno, hive);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(healthyAlly, hive);
            SEntMan.System<SharedXenoHiveSystem>().SetHive(woundedAlly, hive);

            // Damage woundedAlly below 40% HP so it qualifies for Brood Reclaimed delivery.
            SEntMan.System<DamageableSystem>().TryChangeDamage(
                woundedAlly,
                new DamageSpecifier { DamageDict = { ["Blunt"] = 250 } },
                true);

            blockerMarine = SSpawnAtPosition("CMMobHuman", center.Offset(new Vector2(0, -1)));
            captiveMarine = SSpawnAtPosition("CMMobHuman", center.Offset(new Vector2(-1, -1)));

            // Cast Closing Bloom and Reclamation Pulse.
            var bloomEv = new CMUQueenClosingBloomActionEvent
            {
                Performer = queen,
                Target = bloomTilePos,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, bloomEv);
            Assert.That(bloomEv.Handled, Is.True);

            var pulseEv = new CMUQueenReclamationPulseActionEvent
            {
                Performer = queen,
                Target = center,
            };
            SEntMan.EventBus.RaiseLocalEvent(queen, pulseEv);
            Assert.That(pulseEv.Handled, Is.True);

            // Grant and set cooldown on Queen's Reclamation Pulse action so we can measure both refunds.
            var actions = SEntMan.System<SharedActionsSystem>();
            var rmcActions = SEntMan.System<SharedRMCActionsSystem>();
            actions.AddAction(queen, "CMUActionXenoQueenReclamationPulse");
            foreach (var action in rmcActions.GetActionsWithEvent<CMUQueenReclamationPulseActionEvent>(queen))
            {
                actions.SetCooldown(action.AsNullable(), TimeSpan.FromSeconds(60));
                queenCooldownBeforeAegis = action.Comp.Cooldown!.Value.End;
            }
            Assert.That(queenCooldownBeforeAegis, Is.GreaterThan(TimeSpan.Zero));
        });

        // Tick past Closing Bloom (0.9s) and Reclamation Pulse (0.5s) telegraphs.
        await Server.WaitRunTicks(40);

        await Server.WaitAssertion(() =>
        {
            var lattices = SEntMan.EntityQueryEnumerator<CMUQueenResinLatticeComponent>();
            Assert.That(lattices.MoveNext(out latticeUid, out _), Is.True);

            // Move rescuer outside the cloud first so we can observe the on-grab timer refresh cleanly.
            var xforms = SEntMan.System<SharedTransformSystem>();
            xforms.SetCoordinates(rescuer, map.GridCoords.Offset(new Vector2(-10, 0)));
            xforms.SetCoordinates(healthyAlly, map.GridCoords.Offset(new Vector2(-10, 1)));
            xforms.SetCoordinates(woundedAlly, map.GridCoords.Offset(new Vector2(-11, 0)));
        });

        await Server.WaitRunTicks(30);

        await Server.WaitAssertion(() =>
        {
            var pulling = SEntMan.System<PullingSystem>();
            var pulse = SEntMan.GetComponent<CMUQueenReclamationPulseComponent>(rescuer);

            // Pulling a healthy full-HP ally must NOT consume the one-time on-grab timer refresh.
            Assert.That(pulling.TryStartPull(rescuer, healthyAlly), Is.True);
            Assert.That(pulse.GrabRefreshUsed, Is.False,
                "Pulling a healthy full-HP ally must not consume on-grab Extraction Surge refresh.");

            var healthyPullable = SEntMan.GetComponent<Content.Shared.Movement.Pulling.Components.PullableComponent>(healthyAlly);
            Assert.That(pulling.TryStopPull(healthyAlly, healthyPullable), Is.True);

            var expiresBeforeGrab = pulse.ExpiresAt;
            Assert.That(pulling.TryStartPull(rescuer, woundedAlly), Is.True);
            Assert.That(pulse.GrabRefreshUsed, Is.True,
                "Pulling a wounded/crit ally must trigger the one-time on-grab timer refresh.");
            Assert.That(pulse.ExpiresAt, Is.GreaterThan(expiresBeforeGrab),
                "On-grab refresh must extend carry-out duration back to full.");
            Assert.That(pulse.PullStartedOutsideAegis, Is.True);
            Assert.That(SEntMan.HasComponent<CMUQueenReclamationPulledComponent>(woundedAlly), Is.True,
                "Dragged body must carry CMUQueenReclamationPulledComponent for friendly-xeno phase-through.");

            // Friendly xeno phase-through applies to same-hive xenos ONLY, not marines.
            var rescuerBody = SEntMan.GetComponent<PhysicsComponent>(rescuer);
            var allyBody = SEntMan.GetComponent<PhysicsComponent>(woundedAlly);
            var bystanderBody = SEntMan.GetComponent<PhysicsComponent>(bystanderXeno);
            var marineBody = SEntMan.GetComponent<PhysicsComponent>(blockerMarine);

            var pullerVsXeno = new PreventCollideEvent(rescuer, bystanderXeno, rescuerBody, bystanderBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(rescuer, ref pullerVsXeno);
            Assert.That(pullerVsXeno.Cancelled, Is.True, "Puller must phase through same-hive xenos while pulling.");

            var bodyVsXeno = new PreventCollideEvent(woundedAlly, bystanderXeno, allyBody, bystanderBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(woundedAlly, ref bodyVsXeno);
            Assert.That(bodyVsXeno.Cancelled, Is.True, "Dragged body must phase through same-hive xenos.");

            var pullerVsMarine = new PreventCollideEvent(rescuer, blockerMarine, rescuerBody, marineBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(rescuer, ref pullerVsMarine);
            Assert.That(pullerVsMarine.Cancelled, Is.False, "Marines must still bodyblock the puller.");

            var bodyVsMarine = new PreventCollideEvent(woundedAlly, blockerMarine, allyBody, marineBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(woundedAlly, ref bodyVsMarine);
            Assert.That(bodyVsMarine.Cancelled, Is.False, "Marines must still bodyblock the dragged body.");

            // Deliver the wounded ally into the Brood Aegis aura.
            var plasma = SEntMan.GetComponent<XenoPlasmaComponent>(rescuer);
            SEntMan.System<XenoPlasmaSystem>().TryRemovePlasma(rescuer, 100);
            rescuerPlasmaBeforeDelivery = (float) plasma.Plasma;
            woundedDamageBeforeDelivery = (float) SEntMan.GetComponent<DamageableComponent>(woundedAlly).TotalDamage;

            var xforms = SEntMan.System<SharedTransformSystem>();
            xforms.SetCoordinates(rescuer, aegisPos.Offset(new Vector2(-1, 0)));
            xforms.SetCoordinates(woundedAlly, aegisPos);
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var pulse = SEntMan.GetComponent<CMUQueenReclamationPulseComponent>(rescuer);
            Assert.That(pulse.AegisDeliveryUsed, Is.True,
                "Delivering a <=40% HP friendly xeno from outside into Brood Aegis must trigger Brood Reclaimed.");

            var woundedDamageAfter = (float) SEntMan.GetComponent<DamageableComponent>(woundedAlly).TotalDamage;
            Assert.That(woundedDamageAfter, Is.LessThanOrEqualTo(woundedDamageBeforeDelivery - 20f),
                "Brood Reclaimed must apply the +25 HP burst stabilize heal.");

            var rescuerPlasmaAfter = (float) SEntMan.GetComponent<XenoPlasmaComponent>(rescuer).Plasma;
            Assert.That(rescuerPlasmaAfter, Is.GreaterThan(rescuerPlasmaBeforeDelivery),
                "Brood Reclaimed must grant a plasma burst to the rescuer.");

            var rmcActions = SEntMan.System<SharedRMCActionsSystem>();
            foreach (var action in rmcActions.GetActionsWithEvent<CMUQueenReclamationPulseActionEvent>(queen))
            {
                queenCooldownAfterAegis = action.Comp.Cooldown!.Value.End;
                Assert.That(queenCooldownAfterAegis, Is.LessThanOrEqualTo(queenCooldownBeforeAegis - TimeSpan.FromSeconds(4.5)),
                    "Brood Reclaimed must refund 5s off the Queen's Reclamation Pulse cooldown.");
            }

            // Stop pulling ally (must clean up CMUQueenReclamationPulledComponent) and drag captive marine through Closing Bloom.
            var pulling = SEntMan.System<PullingSystem>();
            var allyPullable = SEntMan.GetComponent<Content.Shared.Movement.Pulling.Components.PullableComponent>(woundedAlly);
            Assert.That(pulling.TryStopPull(woundedAlly, allyPullable), Is.True);
            Assert.That(SEntMan.HasComponent<CMUQueenReclamationPulledComponent>(woundedAlly), Is.False,
                "Stopping pull must remove CMUQueenReclamationPulledComponent.");

            var xforms = SEntMan.System<SharedTransformSystem>();
            xforms.SetCoordinates(rescuer, map.GridCoords.Offset(new Vector2(1, -3)));
            xforms.SetCoordinates(captiveMarine, map.GridCoords.Offset(new Vector2(1, -4)));
            Assert.That(pulling.TryStartPull(rescuer, captiveMarine), Is.True);

            rescuerExpiresBeforeBloom = pulse.ExpiresAt;
            var latticeBody = SEntMan.GetComponent<PhysicsComponent>(latticeUid);
            var captiveBody = SEntMan.GetComponent<PhysicsComponent>(captiveMarine);
            var bloomCollide = new PreventCollideEvent(latticeUid, captiveMarine, latticeBody, captiveBody, default!, default!);
            SEntMan.EventBus.RaiseLocalEvent(latticeUid, ref bloomCollide);
            Assert.That(bloomCollide.Cancelled, Is.True,
                "Reclamation-pulled captive marine must pass through friendly Closing Bloom.");
        });

        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            var pulse = SEntMan.GetComponent<CMUQueenReclamationPulseComponent>(rescuer);
            Assert.That(pulse.BloomDeliveryUsed, Is.True,
                "Dragging a living hostile through Closing Bloom must trigger Prey Claimed.");
            Assert.That(pulse.ExpiresAt, Is.GreaterThanOrEqualTo(rescuerExpiresBeforeBloom + TimeSpan.FromSeconds(0.9)),
                "Prey Claimed must extend carry-out duration by +1s.");

            var statusEffects = SEntMan.System<NewStatusEffectsSystem>();
            Assert.That(SEntMan.HasComponent<CMUQueenBloomSnagComponent>(captiveMarine), Is.False,
                "Prey Claimed must be non-CC (no Web Snag slow without Oppressor hook).");
            Assert.That(statusEffects.HasStatusEffect(captiveMarine, RMCDazedSystem.StatusEffectDazed), Is.False,
                "Prey Claimed must be non-CC (no free daze).");

            var rmcActions = SEntMan.System<SharedRMCActionsSystem>();
            foreach (var action in rmcActions.GetActionsWithEvent<CMUQueenReclamationPulseActionEvent>(queen))
            {
                Assert.That(action.Comp.Cooldown!.Value.End, Is.LessThanOrEqualTo(queenCooldownAfterAegis - TimeSpan.FromSeconds(2.5)),
                    "Prey Claimed must refund 3s off the Queen's Reclamation Pulse cooldown.");
            }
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
        EntityUid bull = default;
        EntityUid burrower = default;
        EntityUid venatorSpitter = default;
        EntityUid praetorian = default;
        EntityUid oppressor = default;
        EntityUid ravager = default;
        EntityUid berserker = default;
        EntityUid crusher = default;
        EntityUid hedgehog = default;
        EntityUid valkyrie = default;
        EntityUid vanguard = default;
        EntityUid auraQueen = default;
        EntityUid carrier = default;
        EntityUid hivelord = default;
        EntityUid warrior = default;
        var droneArmorWithAegis = 0;
        var droneArmorWithHiveAegis = 0;
        var defenderArmorWithAegis = 0;
        var defenderArmorWithHiveAegis = 0;
        var despoilerArmorWithAegis = 0;
        var despoilerArmorWithHiveAegis = 0;
        var bullArmorWithAegis = 0;
        var bullArmorWithHiveAegis = 0;
        var burrowerArmorWithAegis = 0;
        var burrowerArmorWithHiveAegis = 0;
        var venatorSpitterArmorWithAegis = 0;
        var venatorSpitterArmorWithHiveAegis = 0;
        var praetorianArmorWithAegis = 0;
        var praetorianArmorWithHiveAegis = 0;
        var oppressorArmorWithAegis = 0;
        var oppressorArmorWithHiveAegis = 0;
        var ravagerArmorWithAegis = 0;
        var ravagerArmorWithHiveAegis = 0;
        var berserkerArmorWithAegis = 0;
        var berserkerArmorWithHiveAegis = 0;
        var crusherArmorWithAegis = 0;
        var hedgehogArmorWithAegis = 0;
        var valkyrieArmorWithAegis = 0;
        var vanguardArmorWithAegis = 0;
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
            bull = SSpawnAtPosition("CMXenoBull", center.Offset(new Vector2(2, 1)));
            burrower = SSpawnAtPosition("CMXenoBurrower", center.Offset(new Vector2(2, -1)));
            venatorSpitter = SSpawnAtPosition("CMXenoSpitterVenator", center.Offset(new Vector2(1, -2)));
            praetorian = SSpawnAtPosition("CMXenoPraetorian", center.Offset(new Vector2(-1, -2)));
            oppressor = SSpawnAtPosition("RMCXenoPraetorianOppressor", center.Offset(new Vector2(1, 2)));
            ravager = SSpawnAtPosition("CMXenoRavager", center.Offset(new Vector2(-1, 2)));
            berserker = SSpawnAtPosition("RMCXenoRavagerBerserker", center.Offset(new Vector2(-2, 1)));
            crusher = SSpawnAtPosition("RMCXenoCrusher", center.Offset(new Vector2(-1, 0)));
            hedgehog = SSpawnAtPosition("RMCXenoRavagerHedgehog", center.Offset(new Vector2(2, 0)));
            valkyrie = SSpawnAtPosition("RMCXenoPraetorianValkyrie", center.Offset(new Vector2(0, 2)));
            vanguard = SSpawnAtPosition("RMCXenoPraetorianVanguard", center.Offset(new Vector2(-2, -1)));
            auraQueen = SSpawnAtPosition("CMXenoQueen", center.Offset(new Vector2(0, -2)));
            carrier = SSpawnAtPosition("CMXenoCarrier", center.Offset(new Vector2(0, 1)));
            hivelord = SSpawnAtPosition("CMXenoHivelord", center.Offset(new Vector2(1, 1)));
            warrior = SSpawnAtPosition("CMXenoWarrior", center.Offset(new Vector2(-1, 1)));
            hives.SetHive(drone, hive);
            hives.SetHive(defender, hive);
            hives.SetHive(despoiler, hive);
            hives.SetHive(bull, hive);
            hives.SetHive(burrower, hive);
            hives.SetHive(venatorSpitter, hive);
            hives.SetHive(praetorian, hive);
            hives.SetHive(oppressor, hive);
            hives.SetHive(ravager, hive);
            hives.SetHive(berserker, hive);
            hives.SetHive(crusher, hive);
            hives.SetHive(hedgehog, hive);
            hives.SetHive(valkyrie, hive);
            hives.SetHive(vanguard, hive);
            hives.SetHive(auraQueen, hive);
            hives.SetHive(carrier, hive);
            hives.SetHive(hivelord, hive);
            hives.SetHive(warrior, hive);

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
            var bullArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(bull, ref bullArmor);
            var burrowerArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(burrower, ref burrowerArmor);
            var venatorSpitterArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(venatorSpitter, ref venatorSpitterArmor);
            var praetorianArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(praetorian, ref praetorianArmor);
            var oppressorArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(oppressor, ref oppressorArmor);
            var ravagerArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(ravager, ref ravagerArmor);
            var berserkerArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(berserker, ref berserkerArmor);
            var crusherArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(crusher, ref crusherArmor);
            var hedgehogArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(hedgehog, ref hedgehogArmor);
            var valkyrieArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(valkyrie, ref valkyrieArmor);
            var vanguardArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(vanguard, ref vanguardArmor);
            var queenArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(auraQueen, ref queenArmor);

            droneArmorWithAegis = droneArmor.XenoArmor;
            defenderArmorWithAegis = defenderArmor.XenoArmor;
            despoilerArmorWithAegis = despoilerArmor.XenoArmor;
            bullArmorWithAegis = bullArmor.XenoArmor;
            burrowerArmorWithAegis = burrowerArmor.XenoArmor;
            venatorSpitterArmorWithAegis = venatorSpitterArmor.XenoArmor;
            praetorianArmorWithAegis = praetorianArmor.XenoArmor;
            oppressorArmorWithAegis = oppressorArmor.XenoArmor;
            ravagerArmorWithAegis = ravagerArmor.XenoArmor;
            berserkerArmorWithAegis = berserkerArmor.XenoArmor;
            crusherArmorWithAegis = crusherArmor.XenoArmor;
            hedgehogArmorWithAegis = hedgehogArmor.XenoArmor;
            valkyrieArmorWithAegis = valkyrieArmor.XenoArmor;
            vanguardArmorWithAegis = vanguardArmor.XenoArmor;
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
            var bullHiveArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(bull, ref bullHiveArmor);
            var burrowerHiveArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(burrower, ref burrowerHiveArmor);
            var venatorSpitterHiveArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(venatorSpitter, ref venatorSpitterHiveArmor);
            var praetorianHiveArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(praetorian, ref praetorianHiveArmor);
            var oppressorHiveArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(oppressor, ref oppressorHiveArmor);
            var ravagerHiveArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(ravager, ref ravagerHiveArmor);
            var berserkerHiveArmor = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(berserker, ref berserkerHiveArmor);

            droneArmorWithHiveAegis = droneHiveArmor.XenoArmor;
            defenderArmorWithHiveAegis = defenderHiveArmor.XenoArmor;
            despoilerArmorWithHiveAegis = despoilerHiveArmor.XenoArmor;
            bullArmorWithHiveAegis = bullHiveArmor.XenoArmor;
            burrowerArmorWithHiveAegis = burrowerHiveArmor.XenoArmor;
            venatorSpitterArmorWithHiveAegis = venatorSpitterHiveArmor.XenoArmor;
            praetorianArmorWithHiveAegis = praetorianHiveArmor.XenoArmor;
            oppressorArmorWithHiveAegis = oppressorHiveArmor.XenoArmor;
            ravagerArmorWithHiveAegis = ravagerHiveArmor.XenoArmor;
            berserkerArmorWithHiveAegis = berserkerHiveArmor.XenoArmor;

            // 2. Frenzy: Drone gets max tackle reduced by 1, Carrier, Hivelord, and Warrior are exempt.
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

            var hivelordTackle = new RMCGetTackleEvent(2, 4);
            SEntMan.EventBus.RaiseLocalEvent(hivelord, ref hivelordTackle);
            Assert.That(hivelordTackle.Max, Is.EqualTo(4),
                "Hivelords must be exempt from Brood Aegis Frenzy max-tackle reduction.");

            var warriorTackle = new RMCGetTackleEvent(2, 4);
            SEntMan.EventBus.RaiseLocalEvent(warrior, ref warriorTackle);
            Assert.That(warriorTackle.Max, Is.EqualTo(4),
                "Warriors must be exempt from Brood Aegis Frenzy max-tackle reduction.");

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
            var bullArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(bull, ref bullArmorWithoutAegis);
            var burrowerArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(burrower, ref burrowerArmorWithoutAegis);
            var venatorSpitterArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(venatorSpitter, ref venatorSpitterArmorWithoutAegis);
            var praetorianArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(praetorian, ref praetorianArmorWithoutAegis);
            var oppressorArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(oppressor, ref oppressorArmorWithoutAegis);
            var ravagerArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(ravager, ref ravagerArmorWithoutAegis);
            var berserkerArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(berserker, ref berserkerArmorWithoutAegis);
            var crusherArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(crusher, ref crusherArmorWithoutAegis);
            var hedgehogArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(hedgehog, ref hedgehogArmorWithoutAegis);
            var valkyrieArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(valkyrie, ref valkyrieArmorWithoutAegis);
            var vanguardArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(vanguard, ref vanguardArmorWithoutAegis);
            var queenArmorWithoutAegis = new CMGetArmorEvent(SlotFlags.NONE);
            SEntMan.EventBus.RaiseLocalEvent(auraQueen, ref queenArmorWithoutAegis);

            Assert.That(droneArmorWithAegis, Is.EqualTo(droneArmorWithoutAegis.XenoArmor + 10),
                "Brood Aegis Warding on normal weeds must grant +10 armor to eligible xenos.");
            Assert.That(droneArmorWithHiveAegis, Is.EqualTo(droneArmorWithoutAegis.XenoArmor + 10),
                "Brood Aegis Warding on hive weeds must also grant a flat +10 armor to eligible xenos.");
            Assert.That(defenderArmorWithAegis, Is.EqualTo(defenderArmorWithoutAegis.XenoArmor + 5),
                "Defenders must receive a flat +5 Brood Aegis Warding armor bonus on normal weeds.");
            Assert.That(defenderArmorWithHiveAegis, Is.EqualTo(defenderArmorWithoutAegis.XenoArmor + 5),
                "Defenders must remain capped at +5 Brood Aegis Warding armor bonus on hive weeds.");
            Assert.That(despoilerArmorWithAegis, Is.EqualTo(despoilerArmorWithoutAegis.XenoArmor + 5),
                "Despoilers must receive a flat +5 Brood Aegis Warding armor bonus on normal weeds.");
            Assert.That(despoilerArmorWithHiveAegis, Is.EqualTo(despoilerArmorWithoutAegis.XenoArmor + 5),
                "Despoilers must remain capped at +5 Brood Aegis Warding armor bonus on hive weeds.");
            Assert.That(bullArmorWithAegis, Is.EqualTo(bullArmorWithoutAegis.XenoArmor + 5),
                "Bulls must receive a flat +5 Brood Aegis Warding armor bonus on normal weeds.");
            Assert.That(bullArmorWithHiveAegis, Is.EqualTo(bullArmorWithoutAegis.XenoArmor + 5),
                "Bulls must remain capped at +5 Brood Aegis Warding armor bonus on hive weeds.");
            Assert.That(burrowerArmorWithAegis, Is.EqualTo(burrowerArmorWithoutAegis.XenoArmor + 5),
                "Burrowers must receive a flat +5 Brood Aegis Warding armor bonus on normal weeds.");
            Assert.That(burrowerArmorWithHiveAegis, Is.EqualTo(burrowerArmorWithoutAegis.XenoArmor + 5),
                "Burrowers must remain capped at +5 Brood Aegis Warding armor bonus on hive weeds.");
            Assert.That(venatorSpitterArmorWithAegis, Is.EqualTo(venatorSpitterArmorWithoutAegis.XenoArmor + 5),
                "Venator Spitters must receive a flat +5 Brood Aegis Warding armor bonus on normal weeds.");
            Assert.That(venatorSpitterArmorWithHiveAegis, Is.EqualTo(venatorSpitterArmorWithoutAegis.XenoArmor + 5),
                "Venator Spitters must remain capped at +5 Brood Aegis Warding armor bonus on hive weeds.");
            Assert.That(praetorianArmorWithAegis, Is.EqualTo(praetorianArmorWithoutAegis.XenoArmor + 5),
                "Base Praetorians must receive a flat +5 Brood Aegis Warding armor bonus on normal weeds.");
            Assert.That(praetorianArmorWithHiveAegis, Is.EqualTo(praetorianArmorWithoutAegis.XenoArmor + 5),
                "Base Praetorians must remain capped at +5 Brood Aegis Warding armor bonus on hive weeds.");
            Assert.That(oppressorArmorWithAegis, Is.EqualTo(oppressorArmorWithoutAegis.XenoArmor + 5),
                "Oppressor Praetorians must receive a flat +5 Brood Aegis Warding armor bonus on normal weeds.");
            Assert.That(oppressorArmorWithHiveAegis, Is.EqualTo(oppressorArmorWithoutAegis.XenoArmor + 5),
                "Oppressor Praetorians must remain capped at +5 Brood Aegis Warding armor bonus on hive weeds.");
            Assert.That(ravagerArmorWithAegis, Is.EqualTo(ravagerArmorWithoutAegis.XenoArmor + 5),
                "Base Ravagers must receive a flat +5 Brood Aegis Warding armor bonus on normal weeds.");
            Assert.That(ravagerArmorWithHiveAegis, Is.EqualTo(ravagerArmorWithoutAegis.XenoArmor + 5),
                "Base Ravagers must remain capped at +5 Brood Aegis Warding armor bonus on hive weeds.");
            Assert.That(berserkerArmorWithAegis, Is.EqualTo(berserkerArmorWithoutAegis.XenoArmor + 5),
                "Berserker Ravagers must receive a flat +5 Brood Aegis Warding armor bonus on normal weeds.");
            Assert.That(berserkerArmorWithHiveAegis, Is.EqualTo(berserkerArmorWithoutAegis.XenoArmor + 5),
                "Berserker Ravagers must remain capped at +5 Brood Aegis Warding armor bonus on hive weeds.");
            Assert.That(crusherArmorWithAegis, Is.EqualTo(crusherArmorWithoutAegis.XenoArmor),
                "Crushers must be exempt from Brood Aegis Warding armor bonus.");
            Assert.That(hedgehogArmorWithAegis, Is.EqualTo(hedgehogArmorWithoutAegis.XenoArmor),
                "Hedgehog Ravagers must be exempt from Brood Aegis Warding armor bonus.");
            Assert.That(valkyrieArmorWithAegis, Is.EqualTo(valkyrieArmorWithoutAegis.XenoArmor),
                "Valkyrie Praetorians must be exempt from Brood Aegis Warding armor bonus.");
            Assert.That(vanguardArmorWithAegis, Is.EqualTo(vanguardArmorWithoutAegis.XenoArmor),
                "Vanguard Praetorians must be exempt from Brood Aegis Warding armor bonus.");
            Assert.That(queenArmorWithAegis, Is.EqualTo(queenArmorWithoutAegis.XenoArmor),
                "Queens must be exempt from Brood Aegis Warding armor bonus.");
        });
    }
}
