using System.Diagnostics;
using System.Numerics;
using Content.Client.CMU14.ZLevels.Lighting;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.ZLevels;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using SourceLight = Content.Client.CMU14.ZLevels.Lighting.CMUZLevelProjectedLightingSystem.SourceLight;

namespace Content.IntegrationTests.CMU14.ZLevels;

[TestFixture, NonParallelizable]
public sealed class CMUProjectedLightBatchTest : GameTest
{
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

                // Both caps admit all four holes. Alternating them forces the
                // original radius search without changing rays or light output.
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
                    $"Fresh searches {fresh:F2} ms, reused {cached:F2} ms, floor checks {stats.TransmissionChecks}, reused {stats.TransmissionChecksReused}.");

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
