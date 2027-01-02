using System.Diagnostics;
using System.Numerics;
using Content.Client.CMU14.Audio;
using Content.IntegrationTests.Fixtures;
using Robust.Client.Audio;
using Robust.Shared.Graphics;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Diagnostics;

public sealed class CMUAudioOcclusionTest : GameTest
{
    [Test]
    public async Task ShortPathsMatchStockThroughMovingAndRotatedCover()
    {
        var measurement = string.Empty;
        await Client.WaitAssertion(() =>
        {
            var maps = Client.System<SharedMapSystem>();
            var transforms = Client.System<SharedTransformSystem>();
            var audio = Client.System<AudioSystem>();
            var cache = Client.System<CMUAudioOcclusionSystem>();
            var map = maps.CreateMap(out var id, runMapInit: true);
            var grid = maps.CreateGridEntity(id);
            try
            {
                var floor = new Tile(Client.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
                // A long line of bulkheads continues well beyond the test shots.
                // The long part must never contribute to their attenuation.
                for (var x = -5; x < 127; x++)
                    maps.SetTile(grid, new Vector2i(x, 0), floor);

                var first = EntityUid.Invalid;
                for (var x = 2; x < 127; x++)
                {
                    var wall = CEntMan.SpawnAtPosition("CMWallMetalAlmayer",
                        new EntityCoordinates(grid.Owner, new Vector2(x + 0.5f, 0.5f)));
                    if (x == 2)
                        first = wall;
                }

                var random = new Random(912);
                var directions = new Vector2[512];
                directions[0] = new Vector2(1.5f, 0);
                directions[1] = new Vector2(1.4999f, 0);
                directions[2] = new Vector2(1.5001f, 0);
                directions[3] = new Vector2(8f, 0);
                directions[4] = new Vector2(100f, 0);
                directions[5] = new Vector2(0, 4f);
                directions[6] = new Vector2(4f, 0.0000001f);
                directions[7] = new Vector2(-10f, -5f);
                for (var i = 8; i < directions.Length; i++)
                    directions[i] = new Vector2(random.NextSingle() * 35, random.NextSingle() * 10 - 5);

                foreach (var degrees in new[] { 0, 37, 90, -147 })
                {
                    var angle = Angle.FromDegrees(degrees);
                    transforms.SetWorldRotation(grid.Owner, angle);
                    var origin = new MapCoordinates(angle.RotateVec(new Vector2(0.5f, 0.5f)), id);
                    cache.FinishStreams();
                    var reference = new float[directions.Length];
                    for (var i = 0; i < directions.Length; i++)
                    {
                        var delta = angle.RotateVec(directions[i]);
                        reference[i] = audio.GetOcclusion(origin, delta, delta.Length(), i % 2 == 0 ? first : grid.Owner);
                    }
                    Assert.That(reference[3], Is.Positive);
                    cache.FrameUpdate(1f / 30);
                    for (var i = 0; i < directions.Length; i++)
                    {
                        var delta = angle.RotateVec(directions[i]);
                        var measured = audio.GetOcclusion(origin, delta, delta.Length(), i % 2 == 0 ? first : grid.Owner);
                        if (!measured.Equals(reference[i]))
                            Assert.Fail($"Ray {i} at {degrees} degrees returned {measured}, expected {reference[i]}");
                    }
                    cache.FinishStreams();

                    if (degrees != 0)
                        continue;

                    // Time the same 120 distinct paths, alternating order. A
                    // timing increase should be investigated, not fail slow CI.
                    var direct = new long[31];
                    var bounded = new long[31];
                    for (var sample = -6; sample < direct.Length; sample++)
                    {
                        for (var pass = 0; pass < 2; pass++)
                        {
                            var useCache = (pass + sample) % 2 == 0;
                            if (useCache)
                                cache.FrameUpdate(1f / 30);
                            var start = Stopwatch.GetTimestamp();
                            for (var i = 0; i < 120; i++)
                            {
                                var delta = new Vector2(2 + i * 0.1f, (i - 60) * 0.002f);
                                audio.GetOcclusion(origin, delta, delta.Length(), grid.Owner);
                            }
                            var elapsed = Stopwatch.GetTimestamp() - start;
                            cache.FinishStreams();
                            if (sample >= 0)
                                (useCache ? bounded : direct)[sample] = elapsed;
                        }
                    }
                    Array.Sort(direct);
                    Array.Sort(bounded);
                    measurement = FormattableString.Invariant(
                        $"CMU client audio rays 120 distinct paths, stockMs={direct[15] * 1000d / Stopwatch.Frequency:F3} boundedMs={bounded[15] * 1000d / Stopwatch.Frequency:F3}");
                }
            }
            finally
            {
                cache.FinishStreams();
                CEntMan.DeleteEntity(map);
            }
        });
        TestContext.Out.WriteLine(measurement);
    }

    [Test]
    public async Task ReuseOnlyIdenticalRaysDuringOneStreamUpdate()
    {
        await Client.WaitAssertion(() =>
        {
            var map = Client.System<SharedMapSystem>().CreateMap(out var id, runMapInit: true);
            var cache = Client.System<CMUAudioOcclusionSystem>();
            try
            {
                var audio = Client.System<AudioSystem>();
                var listener = new MapCoordinates(Vector2.Zero, id);
                var direction = new Vector2(5f, 0f);
                var source = CEntMan.SpawnAtPosition(null, new EntityCoordinates(map, direction));
                cache.FinishStreams();
                var expected = audio.GetOcclusion(listener, direction, 5f, source);
                var before = cache.Counts;
                cache.FrameUpdate(0f);
                for (var i = 0; i < 128; i++)
                    Assert.That(audio.GetOcclusion(listener, direction, 5f, source), Is.EqualTo(expected));
                Assert.That(cache.Counts, Is.EqualTo((before.Traced + 1, before.Reused + 127)));
                audio.GetOcclusion(listener, direction, 5f, map);
                audio.GetOcclusion(listener, -direction, 5f, source);
                audio.GetOcclusion(new MapCoordinates(Vector2.One, id), direction, 5f, source);
                audio.GetOcclusion(listener, Vector2.Zero, 0f, source);
                audio.GetOcclusion(listener, direction, 5f);
                cache.FinishStreams();
                audio.GetOcclusion(listener, direction, 5f, source);
                Assert.That(cache.Counts, Is.EqualTo((before.Traced + 4, before.Reused + 127)));
                cache.FrameUpdate(0f);
                audio.GetOcclusion(listener, direction, 5f, source);
                Assert.That(cache.Counts, Is.EqualTo((before.Traced + 5, before.Reused + 127)));
            }
            finally
            {
                cache.FinishStreams();
                CEntMan.DeleteEntity(map);
            }
        });
    }
}
