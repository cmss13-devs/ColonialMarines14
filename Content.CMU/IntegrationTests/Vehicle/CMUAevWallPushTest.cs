using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Damage.Systems;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.Vehicle;

/// <summary>
/// An AEV held against a row of walls, nose first, wears them down and breaks them in a few seconds, with or
/// without a plow fitted.
/// </summary>
[TestFixture]
public sealed class CMUAevWallPushTest : GameTest
{
    [Test]
    public async Task FrontPushBreaksWalls()
    {
        var map = await Pair.CreateTestMap();
        var contacts = typeof(GridVehicleMoverSystem).GetMethod("CanOccupyTransform", BindingFlags.Instance | BindingFlags.NonPublic)!;
        EntityUid aev = default;
        var walls = new List<EntityUid>();
        var push = Vector2.Zero;

        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var tiles = Server.ResolveDependency<ITileDefinitionManager>();
            for (var x = -6; x <= 6; x++)
            for (var y = -8; y <= 6; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), new Tile(tiles["Plating"].TileId));

            aev = SEntMan.SpawnEntity("VehicleAev", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            Server.System<SharedTransformSystem>().SetLocalRotation(aev, Angle.Zero);

            // Zero rotation faces south, so the front is the bottom of the hull.
            var hull = Server.System<EntityLookupSystem>().GetWorldAABB(aev);
            var wallTop = MathF.Floor(hull.Bottom - 0.001f);
            for (var x = (int) MathF.Floor(hull.Left); x < (int) MathF.Ceiling(hull.Right); x++)
            {
                walls.Add(SEntMan.SpawnEntity("CMWallMetal", map.GridCoords.Offset(new Vector2(x + 0.5f, wallTop - 0.5f))));
            }

            push = new Vector2(0f, -(hull.Bottom - wallTop + 0.05f));
        });

        bool Push()
        {
            var mover = SEntMan.GetComponent<GridVehicleMoverComponent>(aev);
            #pragma warning disable RA0002
            mover.CurrentSpeed = 1.5f;
            #pragma warning restore RA0002
            var position = SEntMan.GetComponent<TransformComponent>(aev).LocalPosition + push;
            return (bool) contacts.Invoke(Server.System<GridVehicleMoverSystem>(),
                [aev, mover, map.Grid.Owner, position, Angle.Zero, 0.01f, true, false, null, null, null, null])!;
        }

        var log = new List<string>();
        for (var i = 0; i < 24; i++)
        {
            await Server.WaitAssertion(() =>
            {
                Push();
                var damage = Server.System<DamageableSystem>();
                var states = new List<string>();
                foreach (var wall in walls)
                {
                    states.Add(SEntMan.Deleted(wall) ? "gone" : damage.GetTotalDamage(wall).Float().ToString("0"));
                }

                log.Add($"{i}: {string.Join(", ", states)}");
            });
            await Server.WaitRunTicks(16);
        }

        TestContext.Out.WriteLine(string.Join("\n", log));
        await Server.WaitAssertion(() =>
        {
            var damage = Server.System<DamageableSystem>();
            var worked = false;
            foreach (var wall in walls)
            {
                worked |= SEntMan.Deleted(wall) || damage.GetTotalDamage(wall).Float() > 0f;
            }

            Assert.That(worked, Is.True, "Pushing nose-first into the walls must wear them down.");
        });
    }

    [TestCase("VehicleAev", true)]
    [TestCase("VehicleTank", false)]
    public async Task OnlyTheAevPlowsThroughGirders(string vehicleId, bool smashes)
    {
        var map = await Pair.CreateTestMap();
        var contacts = typeof(GridVehicleMoverSystem).GetMethod("CanOccupyTransform", BindingFlags.Instance | BindingFlags.NonPublic)!;
        EntityUid vehicle = default;
        var girders = new List<EntityUid>();
        var push = Vector2.Zero;

        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var tiles = Server.ResolveDependency<ITileDefinitionManager>();
            for (var x = -6; x <= 6; x++)
            for (var y = -8; y <= 6; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), new Tile(tiles["Plating"].TileId));

            vehicle = SEntMan.SpawnEntity(vehicleId, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            Server.System<SharedTransformSystem>().SetLocalRotation(vehicle, Angle.Zero);

            var hull = Server.System<EntityLookupSystem>().GetWorldAABB(vehicle);
            var top = MathF.Floor(hull.Bottom - 0.001f);
            for (var x = (int) MathF.Floor(hull.Left); x < (int) MathF.Ceiling(hull.Right); x++)
            {
                girders.Add(SEntMan.SpawnEntity("CMGirder", map.GridCoords.Offset(new Vector2(x + 0.5f, top - 0.5f))));
            }

            push = new Vector2(0f, -(hull.Bottom - top + 0.05f));
        });

        for (var i = 0; i < 4; i++)
        {
            await Server.WaitAssertion(() =>
            {
                var mover = SEntMan.GetComponent<GridVehicleMoverComponent>(vehicle);
                #pragma warning disable RA0002
                mover.CurrentSpeed = 3f;
                #pragma warning restore RA0002
                var position = SEntMan.GetComponent<TransformComponent>(vehicle).LocalPosition + push;
                contacts.Invoke(Server.System<GridVehicleMoverSystem>(),
                    [vehicle, mover, map.Grid.Owner, position, Angle.Zero, 0.01f, true, false, null, null, null, null]);
            });
            await Server.WaitRunTicks(16);
        }

        await Server.WaitAssertion(() =>
        {
            var gone = girders.Count(SEntMan.Deleted);
            if (smashes)
                Assert.That(gone, Is.GreaterThan(0), "The AEV must plow through girders.");
            else
                Assert.That(gone, Is.EqualTo(0), "Other vehicles must still be stopped by girders.");
        });
    }
}
