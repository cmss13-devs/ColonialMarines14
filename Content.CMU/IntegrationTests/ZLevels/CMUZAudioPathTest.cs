using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.CMU14.ZLevels;

public sealed class CMUZAudioPathTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task AChildGridMustReallyBeOpenEvenWhenTheMapHasNoTiles()
    {
        await Server.WaitAssertion(() =>
        {
            var levels = Server.System<CMUZLevelsSystem>();
            var maps = Server.System<SharedMapSystem>();
            var map = maps.CreateMap(out var id, runMapInit: true);
            var position = new Vector2(0.5f);
            var paths = new CMUAudioPaths();
            levels.CollectAudioPaths(map, position, 3f, null, paths);
            Assert.That(paths.Count, Is.Zero);

            var grid = maps.CreateGridEntity(id);
            var steel = TileFor("CMFloorSteel");
            for (var x = -3; x <= 3; x++)
            for (var y = -3; y <= 3; y++)
                maps.SetTile(grid, new Vector2i(x, y), steel);
            maps.SetTile(grid, new Vector2i(2, 0), Tile.Empty);
            levels.CollectAudioPaths(map, position, 1.99f, null, paths);
            Assert.That(paths.Count, Is.Zero);
            levels.CollectAudioPaths(map, position, 2f, null, paths);
            Assert.That(paths.Count, Is.EqualTo(1), "An opening two metres away is usable with two metres left");
            maps.SetTile(grid, new Vector2i(2, 0), steel);
            maps.SetTile(grid, Vector2i.Zero, TileFor("Lattice"));
            var cover = maps.CreateGridEntity(id);
            maps.SetTile(cover, Vector2i.Zero, steel);
            levels.CollectAudioPaths(map, position, 3f, null, paths);
            Assert.That(paths.Count, Is.Zero, "An overlapping solid tile closes the grate");
            SEntMan.DeleteEntity(cover);
            levels.CollectAudioPaths(map, position, 3f, null, paths);
            Assert.That(paths.Count, Is.EqualTo(1));
            SEntMan.DeleteEntity(map);
        });
    }

    [Test]
    public async Task AShotMustReachBothAperturesAndThenTheListener()
    {
        await Server.WaitAssertion(() =>
        {
            var levels = Server.System<CMUZLevelsSystem>();
            var maps = Server.System<SharedMapSystem>();
            var network = levels.CreateZNetwork();
            var bottom = MakeDeck();
            var middle = MakeDeck();
            var top = MakeDeck();
            Assert.That(levels.TryAddMapsIntoZNetwork(network, new()
                { [bottom] = 0, [middle] = 1, [top] = 2 }), Is.True);
            var source = SSpawnAtPosition(null, new EntityCoordinates(bottom, new Vector2(0.5f, 0.5f)));
            var listener = SSpawnAtPosition("CMMobHuman", new EntityCoordinates(top, new Vector2(11.5f, 0.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, listener);
            var sound = new SoundPathSpecifier("/Audio/Announcements/announce.ogg");

            void Play(float range)
                => Assert.That(levels.PlayPredictedThroughOpenings(sound, source, null,
                    AudioParams.Default.WithMaxDistance(range)), Is.True);

            Play(30f);
            Assert.That(CountProjections(top), Is.Zero, "Solid deck");
            SetTile(middle, 4, Tile.Empty);
            SetTile(top, 8, TileFor("CMURoofOuterHull8Destroyable"));
            Play(30f);
            Assert.That(CountProjections(top), Is.Zero, "Transparent but sealed second roof");
            SetTile(top, 8, Tile.Empty);
            // The nearest hole on each deck leads away from this listener. Only
            // the two farther openings allow 4 + 3 + 4 + 3 + 3 = 17 metres.
            SetTile(middle, -1, Tile.Empty);
            SetTile(top, -2, Tile.Empty);
            Play(16.99f);
            Assert.That(CountProjections(top), Is.Zero, "Do not reset the range at either opening");
            Play(17f);
            Assert.That(CountProjections(top), Is.EqualTo(1));
            var query = SEntMan.EntityQueryEnumerator<CMUZAudioProjectionComponent, AudioComponent, TransformComponent>();
            while (query.MoveNext(out _, out var route, out var audio, out var transform))
            {
                if (transform.MapUid != top)
                    continue;
                Assert.That(route.SourceRange, Is.EqualTo(17f));
                Assert.That(audio.Params.MaxDistance, Is.EqualTo(3f));
                Assert.That(transform.LocalPosition, Is.EqualTo(new Vector2(8.5f, 0.5f)));
                Assert.That(audio.IncludedEntities, Does.Contain(listener));
            }

            SetTile(middle, 4, TileFor("CMFloorSteel"));
            Play(17f);
            Assert.That(CountProjections(top), Is.EqualTo(1), "Closing the first hole blocks new shots immediately");
            Play(19f);
            Assert.That(CountProjections(top), Is.EqualTo(2), "A longer-ranged sound can still take the detour");
            SEntMan.DeleteEntity(top);
            SEntMan.DeleteEntity(middle);
            SEntMan.DeleteEntity(bottom);
            SEntMan.DeleteEntity(network);
        });
    }

    [Test]
    public async Task DownwardLoopUsesTheUpperSurfaceAndStopsWhenSealed()
    {
        EntityUid upper = default;
        EntityUid lower = default;
        EntityUid network = default;
        EntityUid source = default;
        await Server.WaitAssertion(() =>
        {
            var levels = Server.System<CMUZLevelsSystem>();
            var audio = Server.System<SharedAudioSystem>();
            var levelsNetwork = levels.CreateZNetwork();
            network = levelsNetwork.Owner;
            lower = MakeDeck();
            upper = MakeDeck();
            Assert.That(levels.TryAddMapsIntoZNetwork(levelsNetwork, new() { [lower] = 0, [upper] = 1 }), Is.True);
            var listener = SSpawnAtPosition("CMMobHuman", new EntityCoordinates(lower, new Vector2(0.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, listener);
            SetTile(upper, 4, Tile.Empty);
            source = SSpawnAtPosition(null, new EntityCoordinates(upper, new Vector2(0.5f)));
            audio.PlayPvs(new SoundPathSpecifier("/Audio/Announcements/announce.ogg"), source,
                AudioParams.Default.WithLoop(true).WithMaxDistance(12f));
        });
        await Pair.RunTicksSync(8);
        EntityUid first = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(CountProjections(lower), Is.EqualTo(1));
            var query = SEntMan.EntityQueryEnumerator<CMUZAudioProjectionComponent, AudioComponent>();
            Assert.That(query.MoveNext(out first, out _, out var sound), Is.True);
            Assert.That(sound!.Params.MaxDistance, Is.EqualTo(5f));
            Server.System<SharedTransformSystem>().SetCoordinates(source, new EntityCoordinates(upper, new Vector2(4.5f, 0.5f)));
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(CountProjections(lower), Is.EqualTo(1));
            Assert.That(SEntMan.GetComponent<AudioComponent>(first).Params.MaxDistance, Is.EqualTo(9f),
                "Motion should update the existing stream");
            SetTile(upper, 4, TileFor("CMFloorSteel"));
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(CountProjections(lower), Is.Zero);
            SEntMan.DeleteEntity(upper);
            SEntMan.DeleteEntity(lower);
            SEntMan.DeleteEntity(network);
        });
    }

    private int CountProjections(EntityUid map)
    {
        var count = 0;
        var query = SEntMan.EntityQueryEnumerator<CMUZAudioProjectionComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var transform))
            if (transform.MapUid == map)
                count++;
        return count;
    }

    private EntityUid MakeDeck()
    {
        var maps = Server.System<SharedMapSystem>();
        var map = maps.CreateMap(runMapInit: true);
        var grid = SEntMan.EnsureComponent<MapGridComponent>(map);
        var floor = TileFor("CMFloorSteel");
        var tiles = new List<(Vector2i, Tile)>();
        for (var x = -30; x <= 30; x++)
        for (var y = -30; y <= 30; y++)
            tiles.Add((new Vector2i(x, y), floor));
        maps.SetTiles(map, grid, tiles);
        return map;
    }

    private Tile TileFor(string id) => new(Server.ResolveDependency<ITileDefinitionManager>()[id].TileId);

    private void SetTile(EntityUid map, int x, Tile tile) =>
        Server.System<SharedMapSystem>().SetTile(map, SEntMan.GetComponent<MapGridComponent>(map), new Vector2i(x, 0), tile);
}
