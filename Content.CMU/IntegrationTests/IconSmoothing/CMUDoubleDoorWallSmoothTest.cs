using System.Linq;
using Content.Client.IconSmoothing;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.CMU14.IconSmoothing;

/// <summary>
///     A one-piece double door covers two tiles. Walls beside either half join up with it, the same
///     way a wall joins an ordinary airlock.
/// </summary>
[TestFixture]
public sealed class CMUDoubleDoorWallSmoothTest : GameTest
{
    [Test]
    public async Task WallsJoinBothHalvesOfAOnePieceDoubleDoor()
    {
        var map = await Pair.CreateTestMap();
        NetEntity beside = default, besideSecondHalf = default;

        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = -6; x <= 6; x++)
            for (var y = -6; y <= 6; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), plating);

            EntityCoordinates At(int x, int y) => maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));

            // A wall beside two stacked airlocks, one beside it and one diagonally below: what a wall
            // beside the second half of a joined double door should look like.
            SEntMan.SpawnEntity("CMAirlock", At(-4, 0));
            SEntMan.SpawnEntity("CMAirlock", At(-4, -1));
            beside = SEntMan.GetNetEntity(SEntMan.SpawnEntity("CMWallMetalAlmayer", At(-3, 0)));

            // A double door anchored on (2, 0) also covers (2, 1); the wall is beside that second half.
            SEntMan.SpawnEntity("RMCDoubleDoorGenericGlass", At(2, 0));
            besideSecondHalf = SEntMan.GetNetEntity(SEntMan.SpawnEntity("CMWallMetalAlmayer", At(3, 1)));
        });

        await RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            CEntMan.System<IconSmoothSystem>().FrameUpdate(0);
            var sprites = CEntMan.System<SpriteSystem>();
            string Look(NetEntity wall)
            {
                var uid = CEntMan.GetEntity(wall);
                var sprite = CEntMan.GetComponent<SpriteComponent>(uid);
                return string.Join(",", Enumerable.Range(0, sprite.AllLayers.Count())
                    .Select(i => sprites.LayerGetRsiState((uid, sprite), i).ToString()));
            }

            Assert.That(Look(besideSecondHalf), Is.EqualTo(Look(beside)),
                "A wall beside the second half of a double door didn't join it like a wall beside two airlocks.");
        });
    }
}
