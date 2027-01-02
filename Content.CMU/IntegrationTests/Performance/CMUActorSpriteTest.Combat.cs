using System.Diagnostics;
using System.Numerics;
using Content.Client._RMC14.Water;
using Content.Client._RMC14.Xenonids;
using Content.Client.Animations;
using Content.Client.CMU14.Particles;
using Content.Client.CMU14.Sprite;
using Content.Client.CMU14.Weapons.Ranged;
using Content.Client.CMU14.ZLevels.Core;
using Content.Client.Effects;
using Content.Client.Weapons.Melee;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared._RMC14.Xenonids.Damage;
using Content.Shared.CMU14.Particles;
using Content.Shared.Effects;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Station;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Client.GameObjects;
using Robust.Client.Timing;
using Robust.Server.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Wounds = Content.Client._RMC14.Xenonids.Damage.RMCXenoDamageVisualsSystem;

namespace Content.IntegrationTests.CMU14.Performance;

public sealed partial class CMUActorSpriteTest
{
    [Test]
    public async Task MovingRiflemenAndAttackingXenos()
    {
        const int count = 60;
        var crowd = new NetEntity[count * 2];
        var guns = new NetEntity[count];
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var terrain = maps.CreateMap(runMapInit: true);
            var below = maps.CreateMap(runMapInit: true);
            Entity<MapGridComponent> grid = (terrain, SEntMan.EnsureComponent<MapGridComponent>(terrain));
            SEntMan.EnsureComponent<MapGridComponent>(below);
            var levels = Server.System<CMUZLevelsSystem>();
            Assert.That(levels.TryAddMapsIntoZNetwork(levels.CreateZNetwork(),
                new Dictionary<EntityUid, int> { [terrain] = 0, [below] = -1 }), Is.True);
            var floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["CMFloorSteel"].TileId);
            var equipment = Server.System<SharedStationSpawningSystem>();
            var hands = Server.System<SharedHandsSystem>();
            var pvs = Server.System<PvsOverrideSystem>();
            for (var i = 0; i < crowd.Length; i++)
            {
                var tile = new Vector2i(i % 12 - 6, i / 12 - 5);
                maps.SetTile(grid.Owner, grid.Comp, tile, floor);
                var coords = maps.GridTileToLocal(grid.Owner, grid.Comp, tile);
                var uid = SSpawnAtPosition(i < count ? "CMMobHuman" : i % 2 == 0 ? "CMXenoRunner" : "RMCXenoCrusher", coords);
                pvs.AddSessionOverride(uid, ServerSession!);
                crowd[i] = SEntMan.GetNetEntity(uid);
                if (i >= count)
                    continue;
                equipment.EquipStartingGear(uid, SProtoMan.Index(Rifleman));
                var gun = SSpawnAtPosition("RMCWeaponRifleM54C", coords);
                Assert.That(hands.TryPickupAnyHand(uid, gun), Is.True);
                pvs.AddSessionOverride(gun, ServerSession!);
                guns[i] = SEntMan.GetNetEntity(gun);
            }
        });
        await Pair.RunTicksSync(12);
        await Pair.RunUntilSynced();
        var skin = await Bake("Textures/Mobs/Species/Human/parts.rsi/", "ActiveSkin");
        var runners = await Bake("Textures/CMU14/Mobs/Xenos/Runner/runner.rsi/", "ActiveRunner");
        var crushers = await Bake("Textures/CMU14/Mobs/Xenos/Crusher/crusher.rsi/", "ActiveCrusher");
        await Client.WaitAssertion(() =>
        {
            var moves = Client.System<TransformSystem>();
            var water = Client.System<RMCWaterVisualsSystem>();
            var visuals = Client.System<XenoVisualizerSystem>();
            var effects = Client.System<CMUCombatEffectSystem>();
            var particles = Client.System<ParticleSystem>();
            var impacts = new List<CMUImpactParticles>(8);
            var melee = Client.System<MeleeWeaponSystem>();
            var animations = Client.System<AnimationPlayerSystem>();
            var flashes = Client.System<ColorFlashEffectSystem>();
            var appearance = Client.System<AppearanceSystem>();
            var wounds = Client.System<Wounds>();
            var actors = Client.System<CMUActorSpriteSystem>();
            var sprites = Client.System<SpriteSystem>();
            var members = crowd.Select(id => CEntMan.GetEntity(id)).Select(uid => (Uid: uid,
                Sprite: CComp<SpriteComponent>(uid), Xform: CComp<TransformComponent>(uid),
                Start: CComp<TransformComponent>(uid).LocalPosition, Input: CEntMan.EnsureComponent<InputMoverComponent>(uid))).ToArray();
            var parts = new[] { HumanoidVisualLayers.Chest, HumanoidVisualLayers.Head,
                HumanoidVisualLayers.RArm, HumanoidVisualLayers.LArm, HumanoidVisualLayers.RLeg, HumanoidVisualLayers.LLeg,
                HumanoidVisualLayers.LFoot, HumanoidVisualLayers.RFoot, HumanoidVisualLayers.LHand, HumanoidVisualLayers.RHand };
            for (var i = 0; i < members.Length; i++)
            {
                var actor = members[i];
                if (i >= count)
                {
                    sprites.SetBaseRsi((actor.Uid, actor.Sprite), i % 2 == 0 ? runners : crushers);
                    continue;
                }

                foreach (var key in parts)
                {
                    Assert.That(sprites.TryGetLayer((actor.Uid, actor.Sprite), key, out var layer, false));
                    sprites.LayerSetRsi(layer!, skin, layer!.State);
                }
                actors.QueueBody(actor.Uid);
            }
            using var counter = new SpriteCounter();
            // Stage real stock interpolation endpoints, then replay the same fraction with
            // and without the content pass. Exclude setup and reference work from combat timing.
            var timing = Client.ResolveDependency<IClientGameTiming>();
            var levels = Client.System<CMUClientZLevelsSystem>();
            const float dt = 1 / 60f;
            var first = new (Vector2 Position, Angle Angle)[members.Length];
            var baseline = new long[64];
            long stockBytes = 0, combinedBytes = 0;
            var stockMoves = 0;
            var combinedMoves = 0;
            var events = 0;
            void CountMove(ref MoveEvent args) => events++;

            (long Ticks, long Bytes, int Moves) MeasureMovement(bool combine)
            {
                using (timing.StartStateApplicationArea())
                {
                    foreach (var actor in members)
                    {
                        var xform = actor.Xform;
                        moves.SetCoordinates(actor.Uid, xform,
                            new EntityCoordinates(xform.ParentUid, xform.PrevPosition), xform.PrevRotation);
                    }
                }

                events = 0;
                moves.OnGlobalMoveEvent += CountMove;
                try
                {
                    var bytes = GC.GetAllocatedBytesForCurrentThread();
                    var started = Stopwatch.GetTimestamp();
                    if (combine)
                        levels.FrameUpdate(dt);
                    moves.FrameUpdate(dt);
                    return (Stopwatch.GetTimestamp() - started, GC.GetAllocatedBytesForCurrentThread() - bytes, events);
                }
                finally
                {
                    moves.OnGlobalMoveEvent -= CountMove;
                }
            }

            var remainder = timing.TickRemainder;
            timing.TickRemainder = timing.TickPeriod * 0.5;
            // This fixture uses a fresh, disposable client. Use the launcher default
            // so per-move profiler samples don't dominate either measurement.
            Client.CfgMan.SetCVar(Robust.Shared.CVars.ProfEnabled, false);
            var elapsed = Enumerable.Range(0, 6).Select(_ => new long[64]).ToArray();
            var expired = new List<EntityUid>();
            var shots = 0;
            var lunges = 0;
            var total = 0;
            var allocated = 0L;
            // Drive the client presentation events, not a server ballistics or GPU benchmark.
            // Eight staggered volleys and thirty melee phases keep the load continuous.
            for (var frame = 0; frame < 96; frame++)
            {
                moves.Reset();
                using (timing.StartStateApplicationArea())
                {
                    for (var i = 0; i < members.Length; i++)
                    {
                        var member = members[i];
                        var angle = new Angle((frame + i) * 0.17);
                        var step = angle.ToVec() * 0.32f;
                        member.Input.HeldMoveButtons = step.X > 0 ? MoveButtons.Right : MoveButtons.Left;
                        moves.SetLocalPositionRotation(member.Uid, member.Start + step, angle, member.Xform);
                    }
                }
                // Alternate the order so both paths run first equally often.
                var combinedFirst = frame % 2 == 0;
                var firstRun = MeasureMovement(combinedFirst);
                for (var i = 0; i < members.Length; i++)
                    first[i] = (members[i].Xform.LocalPosition, members[i].Xform.LocalRotation);
                var secondRun = MeasureMovement(!combinedFirst);
                var (combined, stock) = combinedFirst ? (firstRun, secondRun) : (secondRun, firstRun);
                for (var i = 0; i < members.Length; i++)
                {
                    var xform = members[i].Xform;
                    Assert.That(xform.LocalPosition, Is.EqualTo(first[i].Position));
                    Assert.That(xform.LocalRotation.Theta, Is.EqualTo(first[i].Angle.Theta));
                }
                var memory = GC.GetAllocatedBytesForCurrentThread();
                var moved = Stopwatch.GetTimestamp();
                water.FrameUpdate(dt);
                var sampled = Stopwatch.GetTimestamp();
                impacts.Clear();
                for (var i = frame % 8; i < count; i += 8)
                {
                    var angle = members[i].Xform.LocalRotation;
                    CEntMan.EventBus.RaiseEvent(EventSource.Local, new MuzzleFlashEvent(guns[i],
                        "MuzzleFlashEffect", angle, new Vector2(0.65f, 0), new Vector2(0, 0.1f)));
                    CEntMan.EventBus.RaiseEvent(EventSource.Local,
                        new ColorFlashEffectEvent(Color.Red, [crowd[count + i]]));
                    appearance.SetData(members[count + i].Uid, RMCDamageVisuals.State, 1 + frame / 8 % 3);
                    impacts.Add(new CMUImpactParticles(moves.GetMapCoordinates(members[count + i].Xform),
                        angle, Color.Yellow, null, 1f));
                    shots++;
                }
                CEntMan.EventBus.RaiseEvent(EventSource.Local, new CMUParticleEffectBatchEvent([], [], impacts));
                for (var i = frame % 30; i < count; i += 30)
                {
                    var attacker = members[count + i];
                    var angle = attacker.Xform.LocalRotation;
                    melee.DoLunge(attacker.Uid, attacker.Uid, angle, angle.ToVec(), null);
                    CEntMan.EventBus.RaiseEvent(EventSource.Local, new ColorFlashEffectEvent(Color.Red, [crowd[i]]));
                    lunges++;
                }
                var fired = Stopwatch.GetTimestamp();
                flashes.Update(dt);
                animations.FrameUpdate(dt);
                melee.FrameUpdate(dt);
                appearance.FrameUpdate(dt);
                visuals.Update(dt);
                visuals.FrameUpdate(dt);
                wounds.FrameUpdate(dt);
                effects.FrameUpdate(dt);
                particles.FrameUpdate(dt);
                actors.FrameUpdate(dt);
                var updated = Stopwatch.GetTimestamp();
                counter.Quads = 0;
                foreach (var member in members)
                    sprites.RenderSprite((member.Uid, member.Sprite), counter, Angle.Zero,
                        member.Xform.LocalRotation, member.Xform.LocalPosition);
                var drewActors = counter.Quads;
                var query = CEntMan.EntityQueryEnumerator<CMUCombatEffectComponent, SpriteComponent, TransformComponent>();
                while (query.MoveNext(out var uid, out var effect, out var sprite, out var xform))
                {
                    if (effect.Elapsed >= effect.Duration)
                        expired.Add(uid);
                    else
                        sprites.RenderSprite((uid, sprite), counter, Angle.Zero, xform.LocalRotation, xform.LocalPosition);
                }
                var drawn = Stopwatch.GetTimestamp();
                if (frame >= 32)
                {
                    allocated += GC.GetAllocatedBytesForCurrentThread() - memory + combined.Bytes;
                    var slot = frame - 32;
                    baseline[slot] = stock.Ticks;
                    elapsed[0][slot] = combined.Ticks;
                    elapsed[1][slot] = sampled - moved;
                    elapsed[2][slot] = fired - sampled;
                    elapsed[3][slot] = updated - fired;
                    elapsed[4][slot] = drawn - updated;
                    elapsed[5][slot] = drawn - moved + combined.Ticks;
                    total += counter.Quads;
                    stockMoves += stock.Moves;
                    combinedMoves += combined.Moves;
                    stockBytes += stock.Bytes;
                    combinedBytes += combined.Bytes;
                }
                Assert.That(counter.Quads, Is.GreaterThan(drewActors));
                Assert.That(drewActors, Is.GreaterThanOrEqualTo(crowd.Length));
                if (frame is 0 or 48 or 95)
                {
                    var attacker = members[count + frame % 30];
                    var expected = attacker.Xform.LocalRotation.ToVec() * (0.15f * (dt / (0.1f * 0.4f)));
                    Assert.That(Vector2.Distance(attacker.Sprite.Offset, expected), Is.LessThan(0.0001f));
                    Assert.That(members[frame % 30].Sprite.Color.G, Is.LessThan(1f));
                    var tracked = 0;
                    var lights = CEntMan.EntityQueryEnumerator<TrackUserComponent, TransformComponent, PointLightComponent>();
                    while (lights.MoveNext(out _, out var track, out var transform, out var light))
                    {
                        if (track.User is not { } gun || !light.Enabled)
                            continue;
                        var muzzle = moves.GetWorldPosition(gun) + moves.GetWorldRotation(transform).RotateVec(track.Offset)
                            + moves.GetWorldRotation(gun).RotateVec(track.OriginOffset ?? Vector2.Zero);
                        Assert.That(Vector2.Distance(moves.GetWorldPosition(transform), muzzle), Is.LessThan(0.0001f));
                        tracked++;
                    }
                    Assert.That(tracked, Is.GreaterThan(frame == 0 ? 0 : count));
                }
                foreach (var uid in expired)
                    CEntMan.DeleteEntity(uid);
                expired.Clear();
            }
            timing.TickRemainder = remainder;
            TestContext.Out.WriteLine($"Movement events {stockMoves} => {combinedMoves}, bytes/frame {stockBytes / 64} => {combinedBytes / 64}, " +
                $"median stock us/frame {baseline.Order().ElementAt(32) * 1e6 / Stopwatch.Frequency:F1}");
            Assert.That(combinedMoves, Is.EqualTo(64 * members.Length));
            Assert.That(stockMoves, Is.EqualTo(2 * combinedMoves));
            Assert.That(shots, Is.EqualTo(720));
            Assert.That(lunges, Is.EqualTo(192));
            Assert.That(particles.LiveParticleCount, Is.Positive);
            Assert.That(wounds.ActiveWounds, Is.GreaterThanOrEqualTo(count));
            TestContext.Out.WriteLine($"Active combat {shots} shots {lunges} lunges, {total} texture submissions over 64 frames, " +
                $"mean bytes/frame {allocated / 64}, median us/frame move, surface, fire, update, draw, total " +
                string.Join(", ", elapsed.Select(t => (t.Order().ElementAt(32) * 1e6 / Stopwatch.Frequency).ToString("F1"))));
        });
    }
}
