using System.Collections.Generic;
using System.Numerics;
using Content.Client.CMU14.Camera;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.Camera;

/// <summary>
///     An RMC wall camera's sprite sits on the face of its wall however it was mapped: on the floor in
///     front of the wall, on the wall tile itself, or nudged by hand, and whichever way it faces.
/// </summary>
[TestFixture]
public sealed class CMUWallMountedCameraTest : GameTest
{
    [Test]
    public async Task CameraSpritesSitOnTheirWall()
    {
        var map = await Pair.CreateTestMap();
        // Camera, the way back to its wall, and a point on the wall's face (in grid coordinates).
        var cameras = new List<(NetEntity Camera, Vector2 Back, Vector2 Face)>();

        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var xforms = SEntMan.System<SharedTransformSystem>();
            var plating = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            for (var x = -6; x <= 8; x++)
            for (var y = -6; y <= 6; y++)
                maps.SetTile(map.Grid, map.Grid.Comp, new Vector2i(x, y), plating);

            void Wall(int x, int y) => SEntMan.SpawnEntity("CMWallMetalAlmayer", maps.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y)));

            void Camera(float x, float y, Angle rotation, Vector2 back, Vector2 face)
            {
                var uid = SEntMan.SpawnEntity("RMCSurveillanceCameraAlmayer", new EntityCoordinates(map.Grid, x, y));
                xforms.SetLocalRotation(uid, rotation);
                cameras.Add((SEntMan.GetNetEntity(uid), back, face));
            }

            // A wall along y = 2 (its south face at y = 2), cameras facing south.
            Wall(0, 2);
            Wall(1, 2);
            Wall(2, 2);
            Camera(0.5f, 1.5f, Angle.Zero, new Vector2(0, 1), new Vector2(0, 2)); // on the floor in front of it
            Camera(1.5f, 2.5f, Angle.Zero, new Vector2(0, 1), new Vector2(0, 2)); // on the wall tile
            Camera(2.5f, 1.9f, Angle.Zero, new Vector2(0, 1), new Vector2(0, 2)); // nudged toward it by hand

            // A wall at x = 4 (its east face at x = 5), a camera turned to face east.
            Wall(4, -2);
            Camera(5.5f, -1.5f, Angle.FromDegrees(90), new Vector2(-1, 0), new Vector2(5, 0));
        });

        await RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            CEntMan.System<CMUWallMountedCameraSystem>().FrameUpdate(1f);
            Assert.Multiple(() =>
            {
                foreach (var (net, back, face) in cameras)
                {
                    var uid = CEntMan.GetEntity(net);
                    var xform = CEntMan.GetComponent<TransformComponent>(uid);
                    var sprite = CEntMan.GetComponent<SpriteComponent>(uid);
                    var drawn = xform.LocalPosition + xform.LocalRotation.RotateVec(sprite.Offset);
                    Assert.That(Vector2.Dot(drawn, back), Is.EqualTo(Vector2.Dot(face, back)).Within(0.01f),
                        $"The camera at {xform.LocalPosition} facing {xform.LocalRotation.Degrees} isn't drawn on its wall.");
                }
            });
        });
    }
}
