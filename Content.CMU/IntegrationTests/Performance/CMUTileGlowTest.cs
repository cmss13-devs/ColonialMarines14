#pragma warning disable RA0002 // Client-only test map for the light overlay.
using System.Numerics;
using Content.Client.Light;
using Content.Client.Light.EntitySystems;
using Content.IntegrationTests.Fixtures;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.Performance;

public sealed class CMUTileGlowTest : GameTest
{
    [Test]
    public async Task CameraMovementAndSameTickTileEditsKeepTheExactLightList()
    {
        await Client.WaitAssertion(() =>
        {
            var maps = Client.System<SharedMapSystem>();
            var lookup = Client.System<EntityLookupSystem>();
            var lighting = Client.System<PlanetLightSystem>();
            var definitions = Client.ResolveDependency<ITileDefinitionManager>();
            var map = maps.CreateMap(out var id, runMapInit: true);
            try
            {
                var grid = maps.CreateGridEntity(id);
                var floor = new Tile(definitions["Plating"].TileId);
                var lava = new Tile(definitions["CMUFloorCharonsCrucibleHotLava"].TileId);
                for (var x = -24; x < 24; x++)
                for (var y = -17; y < 17; y++)
                    maps.SetTile(grid, new Vector2i(x, y), floor);

                var glow = new CMUTileGlowWindow();
                var frame = new CMUAmbientLightFrame();
                var view = new Box2(-24, -17, 24, 17);
                void Draw(Box2 bounds, Matrix3x2 matrix)
                {
                    frame.Begin(new(id, new Vector2i(640, 480), Vector2.One, Vector2.One, 1, Color.Black), false);
                    glow.Collect(grid, bounds, matrix, frame, definitions, maps, lookup, lighting.CMUTileRevision);
                }

                Draw(view, Matrix3x2.Identity);
                Assert.That(glow.TilesExamined, Is.EqualTo(48 * 34));
                Assert.That(frame.Rectangles, Is.Empty);
                for (var i = 0; i < 100; i++)
                {
                    Draw(view.Translated(new Vector2(i * 0.01f, 0)), Matrix3x2.Identity);
                    Assert.That(glow.TilesExamined, Is.Zero);
                    Assert.That(frame.Rectangles, Is.Empty);
                }

                var tile = new Vector2i(-1, -1);
                maps.SetTile(grid, tile, lava);
                Draw(view, Matrix3x2.Identity);
                Assert.That(frame.Rectangles, Has.Count.EqualTo(1));
                var glowColor = frame.Rectangles[0].Color;
                var shifted = Matrix3x2.CreateTranslation(0.25f, -0.5f);
                Draw(new Box2(-1f, -1f, 0f, 0f), shifted);
                Assert.That(glow.TilesExamined, Is.Zero);
                Assert.That(frame.Rectangles[0].Matrix, Is.EqualTo(shifted));
                Assert.That(frame.Rectangles[0].Color, Is.EqualTo(glowColor));
                Draw(new Box2(-2f, -2f, -1f, 0f), shifted);
                Assert.That(frame.Rectangles, Is.Empty, "Right edge is exclusive.");
                Draw(new Box2(-2f, -2f, -0.99f, 0f), shifted);
                Assert.That(frame.Rectangles, Has.Count.EqualTo(1));
                maps.SetTile(grid, tile, floor);
                Draw(view, Matrix3x2.Identity);
                Assert.That(frame.Rectangles, Is.Empty, "Removing the glow in the same tick must invalidate it.");
                Draw(view.Translated(new Vector2(12f, 0)), shifted);
                Assert.That(glow.TilesExamined, Is.Positive);
            }
            finally
            {
                CEntMan.DeleteEntity(map);
            }
        });
    }
}
