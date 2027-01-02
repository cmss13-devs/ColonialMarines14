using System.Diagnostics;
using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Content.Client.CMU14.ZLevels.Lighting;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.ZLevels;
using Content.Shared.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using SourceLight = Content.Client.CMU14.ZLevels.Lighting.CMUZLevelProjectedLightingSystem.SourceLight;

namespace Content.IntegrationTests.CMU14.ZLevels;

[TestFixture, NonParallelizable]
public sealed class CMUProjectedLightBatchTest : GameTest
{
    [Test]
    public async Task MovingLightsMatchFullSearchAcrossCellsTiesAndGeometryChanges()
    {
        var results = new List<string>();
        await Client.WaitAssertion(() =>
        {
            var maps = Client.System<SharedMapSystem>();
            var transform = Client.System<SharedTransformSystem>();
            var lighting = Client.System<CMUZLevelProjectedLightingSystem>();
            var cache = Client.System<CMUClientZLevelsSystem>().OpeningCache;
            var stats = CMUZLevelProjectedLightingSystem.LastProjectedLightingDebugStats;
            var tiles = Client.ResolveDependency<ITileDefinitionManager>();
            var floor = new Tile(tiles["Plating"].TileId);
            var hole = new Tile(tiles["Lattice"].TileId);
            var map = maps.CreateMap(out var id, runMapInit: true);
            var grid = maps.CreateGridEntity(id);
            var diagnostic = Client.CfgMan.GetCVar(CMUZLevelsCVars.ClientDiagnosticsEnabled);
            try
            {
                Client.CfgMan.SetCVar(CMUZLevelsCVars.ClientDiagnosticsEnabled, true);
                var lights = new SourceLight[128];
                for (var i = 0; i < lights.Length; i++)
                {
                    var pos = new Vector2((i % 16 - 8) * 0.5f, i / 16 - 4);
                    var uid = CEntMan.SpawnAtPosition(null, new EntityCoordinates(map, pos));
                    lights[i] = new SourceLight(uid, pos, 10.25f, 1f, Color.White, 1f, 1f, 1f);
                }

                var grids = new List<Entity<MapGridComponent>>();
                var reference = new List<CMUZOpeningPortal>();
                var nearest = new CMUZOpeningPortal[5];
                List<CMUZOpeningPortal> Full(SourceLight light, int limit)
                {
                    reference.Clear();
                    cache.FindOpeningPortalsNear(id, light.WorldPosition, light.Radius, reference, grids,
                        maps, transform, tiles, edgeOnly: false);
                    CMUZLevelProjectedLightingSystem.KeepNearestOpenings(reference, limit, nearest);
                    return reference;
                }

                double Run(bool shared, bool verify, int frames, int limit = 4, int stride = 1)
                {
                    stats.Reset();
                    var start = Stopwatch.GetTimestamp();
                    for (var frame = 0; frame < frames; frame++)
                    {
                        // The first step deliberately includes exact distance ties.
                        var shift = new Vector2(frame * 0.041f, frame * -0.013f);
                        for (var i = 0; i < lights.Length; i += stride)
                        {
                            var source = lights[i];
                            var light = source with { WorldPosition = source.WorldPosition + shift };
                            var selected = shared
                                ? lighting.SelectLightOpenings(id, light, 0, limit)
                                : Full(light, limit);
                            if (verify && !selected.SequenceEqual(Full(light, limit)))
                                Assert.Fail($"Different tiles, order or distances at {light.WorldPosition}, limit {limit}.");
                        }
                    }
                    return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }

                void Measure(string label)
                {
                    Run(true, true, 8);
                    // Use the default source budget and a crowded stress case.
                    // Alternate the order and report medians without timing gates.
                    foreach (var stride in new[] { 4, 1 })
                    {
                        var frames = 32 * stride;
                        var baseline = new double[3];
                        var shared = new double[3];
                        for (var sample = 0; sample < baseline.Length; sample++)
                        {
                            if (sample != 1)
                                baseline[sample] = Run(false, false, frames, stride: stride);
                            shared[sample] = Run(true, false, frames, stride: stride);
                            Assert.That(stats.OpeningSearchesReused, Is.Zero);
                            Assert.That(stats.OpeningWindowHits, Is.GreaterThan(3900));
                            if (sample == 1)
                                baseline[sample] = Run(false, false, frames, stride: stride);
                        }
                        Array.Sort(baseline);
                        Array.Sort(shared);
                        results.Add($"{label}, {frames} steps of {lights.Length / stride} moving lights. " +
                            $"Full {baseline[1]:F2} ms, shared {shared[1]:F2} ms, searches {stats.OpeningSearches}, " +
                            $"window hits {stats.OpeningWindowHits}, nearby selections {stats.NearbySelections}.");
                    }
                }

                for (var x = -20; x <= 20; x++)
                for (var y = -20; y <= 20; y++)
                    maps.SetTile(grid, new Vector2i(x, y), floor);
                Measure("Solid");
                for (var x = -8; x <= 8; x += 8)
                for (var y = -8; y <= 8; y += 8)
                    maps.SetTile(grid, new Vector2i(x, y), hole);
                Measure("Sparse");
                for (var x = -16; x <= 16; x++)
                for (var y = -16; y <= 16; y++)
                    maps.SetTile(grid, new Vector2i(x, y), hole);
                Measure("Dense");
                Assert.That(stats.NearbySelections, Is.GreaterThan(3000));
                transform.SetLocalRotation(grid, Angle.FromDegrees(31));
                transform.SetLocalPosition(grid, new Vector2(0.25f, -0.5f));
                foreach (var limit in new[] { 1, 4, 5, 8 })
                    Run(true, true, 4, limit);

                // The expanded query can touch another grid outside the
                // original radius. Then move it inside the same light cell.
                var other = maps.CreateGridEntity(id);
                maps.SetTile(other, Vector2i.Zero, hole);
                transform.SetLocalPosition(other, new Vector2(13, 0));
                Run(true, true, 3);
                transform.SetLocalPosition(other, new Vector2(0.5f, 0));
                Run(true, true, 3);

                // An oversized two-deck window gets one unsuccessful probe
                // per frame. Every source still receives its full search.
                stats.Reset();
                for (var i = 0; i < 12; i++)
                {
                    var light = lights[i] with { WorldPosition = new Vector2(0.01f * i, 0.25f), Radius = 16 };
                    var selected = lighting.SelectLightOpenings(id, light, 0, 4);
                    Assert.That(selected, Is.EqualTo(Full(light, 4)));
                }
                Assert.That(stats.OpeningSearches, Is.EqualTo(13));
                Assert.That(stats.OpeningWindowHits, Is.Zero);
            }
            finally
            {
                lighting.CleanupAllProjectedLights();
                Client.CfgMan.SetCVar(CMUZLevelsCVars.ClientDiagnosticsEnabled, diagnostic);
                CEntMan.DeleteEntity(map);
            }
        });
        foreach (var result in results)
            TestContext.Out.WriteLine(result);
    }

    [Test]
    public async Task RepeatedLightsKeepRealAperturesAcrossTileEditsCameraChangesAndMovingGrids()
    {
        await Client.WaitAssertion(() =>
        {
            var maps = Client.System<SharedMapSystem>();
            var transform = Client.System<SharedTransformSystem>();
            var lighting = Client.System<CMUZLevelProjectedLightingSystem>();
            var stats = CMUZLevelProjectedLightingSystem.LastProjectedLightingDebugStats;
            var tiles = Client.ResolveDependency<ITileDefinitionManager>();
            var floor = new Tile(tiles["Plating"].TileId);
            var hole = new Tile(tiles["Lattice"].TileId);
            var upper = maps.CreateMap(out var upperId, runMapInit: true);
            var lower = maps.CreateMap(out var lowerId, runMapInit: true);
            var bottom = maps.CreateMap(out var bottomId, runMapInit: true);
            var network = CEntMan.AddComponent<CMUZLevelsNetworkComponent>(upper);
            var diagnostic = Client.CfgMan.GetCVar(CMUZLevelsCVars.ClientDiagnosticsEnabled);
            try
            {
                Client.CfgMan.SetCVar(CMUZLevelsCVars.ClientDiagnosticsEnabled, true);
                CMUZLevelMapComponent Link(EntityUid map, int depth)
                {
                    var member = CEntMan.AddComponent<CMUZLevelMapComponent>(map);
                    member.Depth = depth;
                    member.NetworkUid = upper;
#pragma warning disable RA0002 // Build the replicated client network without loading a station.
                    network.ZLevels.Add(depth, map);
#pragma warning restore RA0002
                    return member;
                }

                var top = Link(upper, 0);
                Link(lower, -1);
                var deep = Link(bottom, -2);
                var grid = maps.CreateGridEntity(upperId);
                for (var x = -10; x <= 10; x++)
                for (var y = -10; y <= 10; y++)
                    maps.SetTile(grid, new Vector2i(x, y), floor);
                Vector2i[] openings = [new(-2, -2), new(-2, 2), new(2, -2), new(2, 2)];
                foreach (var tile in openings)
                    maps.SetTile(grid, tile, hole);

                var lights = new List<SourceLight>();
                for (var i = 0; i < 64; i++)
                {
                    var pos = new Vector2((i % 8 - 3) / 8f, (i / 8 - 3) / 8f);
                    var uid = CEntMan.SpawnAtPosition(null, new EntityCoordinates(upper, pos));
                    lights.Add(new SourceLight(uid, pos, 8f, 1f, Color.White, 1f, 1f, 1f));
                }

                void Collect(int limit = 4, bool filtered = false)
                {
                    stats.Reset();
                    lighting.BeginCandidateCollection();
                    lighting.CollectCandidates(lights, (upper, top), upperId, lower, lowerId,
                        filtered ? upper : lower, filtered ? upperId : lowerId, 1, 0.1f, 0.1f, 0.25f, 8, 0.01f, limit);
                }

                Collect();
                var first = lighting.CollectedCandidates.ToArray();
                Assert.That(first.Select(c => c.SourceLight).Distinct(), Is.EquivalentTo(lights.Select(l => l.Entity)));
                Assert.That(first.Select(c => c.PortalTile).Distinct(), Is.EquivalentTo(openings));
                Collect();
                Assert.That(lighting.CollectedCandidates, Is.EqualTo(first));
                Assert.That(stats.OpeningSearchesReused, Is.EqualTo(lights.Count));
                Assert.That(stats.TransmissionChecks, Is.EqualTo(openings.Length));
                Assert.That(stats.TransmissionChecksReused, Is.EqualTo((lights.Count - 1) * openings.Length));

                // Both caps admit all four holes. Alternating them bypasses
                // exact lamp reuse without changing rays or light output.
                double TimeBatches(bool reuse)
                {
                    var start = Stopwatch.GetTimestamp();
                    for (var i = 0; i < 64; i++)
                        Collect(reuse || i % 2 == 1 ? 4 : 5);
                    return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }

                TimeBatches(true);
                var fresh = TimeBatches(false);
                Assert.That(lighting.CollectedCandidates, Is.EqualTo(first));
                var cached = TimeBatches(true);
                Assert.That(lighting.CollectedCandidates, Is.EqualTo(first));
                TestContext.Out.WriteLine($"64 batches of 64 lights over four apertures. " +
                    $"Reselected {fresh:F2} ms, reused {cached:F2} ms, floor checks {stats.TransmissionChecks}, reused {stats.TransmissionChecksReused}.");

                lights.RemoveRange(1, lights.Count - 1);
                lights[0] = lights[0] with { Color = Color.Red, Energy = 2f };
                Collect();
                Assert.That(lighting.CollectedCandidates.Select(c => c.Color), Is.All.EqualTo(Color.Red));
                Assert.That(lighting.CollectedCandidates[0].ProjectedEnergy, Is.EqualTo(first[0].ProjectedEnergy * 2));
                var tick = grid.Comp.LastTileModifiedTick;
                maps.SetTile(grid, openings[0], floor);
                Assert.That(grid.Comp.LastTileModifiedTick, Is.EqualTo(tick));
                Collect();
                Assert.That(lighting.CollectedCandidates.Select(c => c.PortalTile), Is.EquivalentTo(openings.Skip(1)));
                maps.SetTile(grid, openings[0], hole);

                void Pan(Box2 bounds, Vector2i expected)
                {
                    Assert.That(lighting.TryUpdateCurrentViewOpenings(upperId, bounds, Vector2.Zero, 512, 0), Is.True);
                    Collect(filtered: true);
                    Assert.That(lighting.CollectedCandidates.Select(c => c.PortalTile), Is.EqualTo(new[] { expected }));
                    var original = lights[0];
                    lights[0] = original with { WorldPosition = original.WorldPosition + new Vector2(0.05f, 0) };
                    Collect(filtered: true);
                    Assert.That(stats.OpeningWindowHits, Is.EqualTo(1));
                    Assert.That(lighting.CollectedCandidates.Select(c => c.PortalTile), Is.EqualTo(new[] { expected }));
                    lights[0] = original;
                }

                Pan(new Box2(-2.1f, -2.1f, -1.1f, -1.1f), openings[0]);
                Pan(new Box2(2.1f, 2.1f, 2.9f, 2.9f), openings[3]);
                Collect();
                Assert.That(lighting.CollectedCandidates, Has.Count.EqualTo(openings.Length));

                // A fragmented viewport covers every hole in range. Its point
                // index must select exactly the same nearest real tiles.
                for (var x = -8; x <= 8; x += 2)
                for (var y = -8; y <= 8; y += 2)
                    maps.SetTile(grid, new Vector2i(x, y), hole);
                Collect();
                var dense = lighting.CollectedCandidates.ToArray();
                Assert.That(dense, Is.Not.Empty);
                Assert.That(lighting.TryUpdateCurrentViewOpenings(upperId,
                    new Box2(-9, -9, 9, 9), Vector2.Zero, 512, 0), Is.True);
                Collect(filtered: true);
                Assert.That(lighting.CollectedCandidates, Is.EqualTo(dense));
                transform.SetLocalPosition(grid, new Vector2(0.25f, 0));
                Collect();
                Assert.That(lighting.CollectedCandidates, Is.Not.Empty);
                foreach (var c in lighting.CollectedCandidates)
                    Assert.That(c.OpeningCenter, Is.EqualTo((Vector2)c.PortalTile + new Vector2(0.75f, 0.5f)));

                lights[0] = lights[0] with { Radius = 0.1f };
                Collect();
                Assert.That(lighting.CollectedCandidates, Is.Empty);
                lights[0] = lights[0] with { WorldPosition = new Vector2(-1.25f, -1.5f) };
                Collect();
                Assert.That(lighting.CollectedCandidates.Single().PortalTile, Is.EqualTo(openings[0]));

                // A cached top hole cannot bypass a solid intermediate floor.
                var middle = maps.CreateGridEntity(lowerId);
                maps.SetTile(middle, openings[0], floor);
                var below = CEntMan.SpawnAtPosition(null, new EntityCoordinates(bottom, lights[0].WorldPosition));
                lights[0] = lights[0] with { Entity = below };
                void FromBelow()
                {
                    lighting.BeginCandidateCollection();
                    lighting.CollectCandidates(lights, (bottom, deep), bottomId, upper, upperId,
                        bottom, bottomId, -2, 0.1f, 0.1f, 0.25f, 8, 0.01f, 4);
                }

                FromBelow();
                Assert.That(lighting.CollectedCandidates, Is.Empty);
                maps.SetTile(middle, openings[0], hole);
                FromBelow();
                Assert.That(lighting.CollectedCandidates.Single().PortalTile, Is.EqualTo(openings[0]));
                maps.SetTile(middle, openings[0], floor);
                FromBelow();
                Assert.That(lighting.CollectedCandidates, Is.Empty);
                transform.SetLocalPosition(middle, new Vector2(24, 0));
                FromBelow();
                Assert.That(lighting.CollectedCandidates, Has.Count.EqualTo(1));
                CEntMan.DeleteEntity(grid.Owner);
                FromBelow();
                Assert.That(lighting.CollectedCandidates, Is.Empty);
            }
            finally
            {
                lighting.CleanupAllProjectedLights();
                Client.CfgMan.SetCVar(CMUZLevelsCVars.ClientDiagnosticsEnabled, diagnostic);
                CEntMan.DeleteEntity(bottom);
                CEntMan.DeleteEntity(lower);
                CEntMan.DeleteEntity(upper);
            }
        });
    }
}
