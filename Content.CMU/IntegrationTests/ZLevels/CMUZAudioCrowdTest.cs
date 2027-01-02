using System.Diagnostics;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.CMU14.ZLevels;

public sealed class CMUZAudioCrowdTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    [Test]
    public async Task MovingCrowdAcrossThreeDecks()
    {
        const int count = 120;
        var sessions = await Server.AddDummySessions(count);
        var report = new List<string>();
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var levels = Server.System<CMUZLevelsSystem>();
            var xforms = Server.System<SharedTransformSystem>();
            var tiles = Server.ResolveDependency<ITileDefinitionManager>();
            var floor = new Tile(tiles["CMFloorSteel"].TileId);
            var grate = new Tile(tiles["Lattice"].TileId);
            var network = levels.CreateZNetwork();
            var decks = new EntityUid[3];
            var grids = new MapGridComponent[3];
            var patch = new List<(Vector2i, Tile)>();
            for (var x = -30; x <= 30; x++)
            for (var y = -30; y <= 30; y++)
                patch.Add((new Vector2i(x, y), floor));

            for (var i = 0; i < decks.Length; i++)
            {
                decks[i] = maps.CreateMap(runMapInit: true);
                grids[i] = SEntMan.EnsureComponent<MapGridComponent>(decks[i]);
                maps.SetTiles(decks[i], grids[i], patch);
            }
            Assert.That(levels.TryAddMapsIntoZNetwork(network, new()
                { [decks[0]] = 0, [decks[1]] = 1, [decks[2]] = 2 }), Is.True);

            var actors = new EntityUid[count];
            var positions = new Vector2[count];
            for (var i = 0; i < count; i++)
            {
                var slot = i / 3;
                positions[i] = new Vector2(slot % 8 * 1.5f - 5, slot / 8 * 2 - 4.25f);
                actors[i] = SSpawnAtPosition(i % 2 == 0 ? "CMMobHuman" : "CMXenoDrone",
                    new EntityCoordinates(decks[i % 3], positions[i]));
                Server.PlayerMan.SetAttachedEntity(sessions[i], actors[i]);
            }

            const float range = 18f;
            var times = new long[21];
            var allocations = new long[times.Length];
            foreach (var mode in new[] { "solid", "shafts", "grates" })
            {
                for (var d = 1; d < 3; d++)
                {
                    patch.Clear();
                    for (var x = -12; x <= 12; x++)
                    for (var y = -12; y <= 12; y++)
                    {
                        if (mode == "grates" && (x + 2 * y + d) % 3 == 0 ||
                            mode == "shafts" && x % 5 == 0 && y % 5 == 0)
                            patch.Add((new Vector2i(x, y), grate));
                    }
                    if (patch.Count != 0)
                        maps.SetTiles(decks[d], grids[d], patch);
                }

                for (var sample = -3; sample < times.Length; sample++)
                {
                    for (var i = 0; i < count; i++)
                    {
                        var step = new Vector2((i % 5 - 2) * 0.03f, (i % 7 - 3) * 0.02f);
                        positions[i] += step;
                        xforms.SetLocalPosition(actors[i], positions[i]);
                    }
                    var bytes = GC.GetAllocatedBytesForCurrentThread();
                    var start = Stopwatch.GetTimestamp();
                    for (var i = 0; i < count; i++)
                    {
                        var map = decks[i % 3];
                        levels.FindAudioRoutes(map, positions[i], range, actors[i], includeSource: true);
                    }
                    var elapsed = Stopwatch.GetTimestamp() - start;
                    if (sample < 0)
                        continue;
                    times[sample] = elapsed;
                    allocations[sample] = GC.GetAllocatedBytesForCurrentThread() - bytes;
                }
                // The two stacks of grates intersect at the centre in the last
                // two layouts. A source at that point can reach every player.
                var origin = new Vector2(0.5f);
                var direct = levels.FindAudioRoutes(decks[0], origin, range, actors[0], includeSource: true)!;
                Assert.That(direct.Count, Is.EqualTo(count / 3 - 1));
                var heard = direct.Recipients.ToHashSet();
                foreach (var (exit, group) in levels.AudioExits)
                {
                    Assert.That(exit.Position, Is.EqualTo(origin));
                    var depth = Array.IndexOf(decks, exit.Map);
                    Assert.That(depth, Is.Positive);
                    Assert.That(group.Remaining, Is.EqualTo(range - 3 * depth));
                    foreach (var recipient in group.Audience.Recipients)
                        Assert.That(heard.Add(recipient), Is.True, "Only one copy of the sound per listener");
                }

                Assert.That(heard.Contains(sessions[0]), Is.False, "Predicted shooter should not hear a duplicate");
                Assert.That(heard.Count, Is.EqualTo(mode == "solid" ? count / 3 - 1 : count - 1));

                // Consecutive shots reuse the filters, never their membership.
                var next = levels.FindAudioRoutes(decks[0], origin, range, actors[1], includeSource: true)!;
                Assert.That(next.Recipients, Does.Contain(sessions[0]));
                Assert.That(next.Count, Is.EqualTo(count / 3));
                foreach (var group in levels.AudioExits.Values)
                    Assert.That(group.Audience.Recipients, Does.Not.Contain(sessions[1]));

                var distant = levels.FindAudioRoutes(decks[0], new Vector2(1000f), range, null, includeSource: true)!;
                Assert.That(distant.Count, Is.Zero);
                Assert.That(levels.AudioExits, Is.Empty);

                Array.Sort(times);
                Array.Sort(allocations);
                report.Add(FormattableString.Invariant(
                    $"CMU audio {mode} 120 routes median {times[10] * 1000d / Stopwatch.Frequency:F3} ms min {times[0] * 1000d / Stopwatch.Frequency:F3} ms bytes {allocations[10]}"));
                report.Add(MeasureShots(SEntMan, levels, actors, positions, decks, mode));
            }

            foreach (var session in sessions)
                Server.PlayerMan.SetAttachedEntity(session, null);
            foreach (var deck in decks)
                SEntMan.DeleteEntity(deck);
            SEntMan.DeleteEntity(network);
        });
        foreach (var line in report)
            TestContext.Out.WriteLine(line);
    }

    // Rotate 12 human shooters, four per deck. Include sound creation and
    // admission in this timer. Verify delivery and clean up outside it.
    private static string MeasureShots(IEntityManager entities, CMUZLevelsSystem levels,
        EntityUid[] actors, Vector2[] positions, EntityUid[] decks, string mode)
    {
        var parameters = AudioParams.Default.WithMaxDistance(18f);
        const string shotPath = "/Audio/CMU14/Weapons/m41/gun_m41a_1f.ogg";
        var shot = new SoundPathSpecifier(shotPath);
        var bursts = new long[15];
        var burstBytes = new long[bursts.Length];
        var projected = new int[bursts.Length];
        var delivered = new int[bursts.Length];
        var spawned = new List<EntityUid>();
        for (var burst = -3; burst < bursts.Length; burst++)
        {
            var offset = 2 * ((burst + 5) % 5);
            var expected = 0;
            for (var i = offset; i < actors.Length; i += 10)
            {
                var reference = levels.FindAudioRoutes(decks[i % 3], positions[i], 18, actors[i], true)!;
                expected += reference.Count;
                foreach (var g in levels.AudioExits.Values)
                    expected += g.Audience.Count;
            }

            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var i = offset; i < actors.Length; i += 10)
                levels.PlayPredictedThroughOpenings(shot, actors[i], actors[i], parameters);
            var elapsed = Stopwatch.GetTimestamp() - start;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;

            var query = entities.EntityQueryEnumerator<AudioComponent>();
            var copied = 0;
            var projections = 0;
            while (query.MoveNext(out var id, out var component))
            {
                if (!string.Equals(component.FileName, shotPath, StringComparison.OrdinalIgnoreCase))
                    continue;
                copied += component.IncludedEntities!.Count;
                if (entities.HasComponent<CMUZAudioProjectionComponent>(id))
                    projections++;
                spawned.Add(id);
            }

            var burstsOnDecks = entities.EntityQueryEnumerator<CMUZAudioBurstComponent>();
            while (burstsOnDecks.MoveNext(out var id, out var burstAudio))
            {
                copied += burstAudio.Listeners!.Count;
                projections++;
                spawned.Add(id);
            }

            Assert.That(copied, Is.EqualTo(expected));
            Assert.That(spawned.Count, Is.EqualTo(projections + 12));
            Assert.That(projections, Is.EqualTo(mode == "solid" ? 0 : 24),
                "One record per audible destination deck per shot");
            if (burst >= 0)
            {
                bursts[burst] = elapsed;
                burstBytes[burst] = allocated;
                projected[burst] = projections;
                delivered[burst] = copied;
            }
            foreach (var id in spawned)
                entities.DeleteEntity(id);
            spawned.Clear();
        }

        Array.Sort(bursts);
        Array.Sort(burstBytes);
        Array.Sort(projected);
        Array.Sort(delivered);
        return FormattableString.Invariant(
            $"CMU audio burst {mode} 12 shots complete server submission {bursts[7] * 1000d / Stopwatch.Frequency:F3} ms bytes {burstBytes[7]} projections {projected[7]} delivered {delivered[7]}");
    }
}
