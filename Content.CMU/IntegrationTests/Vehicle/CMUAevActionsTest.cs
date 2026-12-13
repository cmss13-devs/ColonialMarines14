using System.Reflection;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Stunnable;
using Content.Shared.CMU14.Vehicle;
using Content.Shared.CMU14.Vehicle.Aev;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Fluids.Components;
using Content.Shared.Vehicle.Components;
using Content.Shared.Vehicle.Systems;

namespace Content.IntegrationTests.CMU14.Vehicle;

[TestFixture]
public sealed class CMUAevActionsTest : GameTest
{
    [Test]
    public async Task DriverGetsAndLosesEveryAevAction()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var aev = SEntMan.SpawnEntity("VehicleAev", map.GridCoords);
            var driver = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var vehicle = SEntMan.GetComponent<VehicleComponent>(aev);
            var driving = Server.System<VehicleSystem>();

            Assert.That(driving.TrySetOperator((aev, vehicle), driver), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.GetComponent<CMUAevBermComponent>(aev).DriverAction, Is.Not.Null, "berm");
                Assert.That(SEntMan.GetComponent<CMUAevBladeComponent>(aev).DriverAction, Is.Not.Null, "blade");
                Assert.That(SEntMan.GetComponent<CMUAevSmokeComponent>(aev).DriverAction, Is.Not.Null, "smoke");
                Assert.That(SEntMan.GetComponent<CMUAevBridgeComponent>(aev).DriverAction, Is.Not.Null, "bridge");
            });

            Assert.That(driving.TryRemoveOperator((aev, vehicle)), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.GetComponent<CMUAevBermComponent>(aev).DriverAction, Is.Null, "berm");
                Assert.That(SEntMan.GetComponent<CMUAevBladeComponent>(aev).DriverAction, Is.Null, "blade");
                Assert.That(SEntMan.GetComponent<CMUAevSmokeComponent>(aev).DriverAction, Is.Null, "smoke");
                Assert.That(SEntMan.GetComponent<CMUAevBridgeComponent>(aev).DriverAction, Is.Null, "bridge");
            });
        });
    }

    [Test]
    public async Task AevCarriesAFullHoseReelAndItsNozzleOutreachesAnExtinguisher()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var aev = SEntMan.SpawnEntity("VehicleAev", map.GridCoords);
            var reel = SEntMan.GetComponent<CMUAevHoseReelComponent>(aev);

            var nozzle = SEntMan.SpawnEntity(reel.NozzlePrototype, map.GridCoords);
            var extinguisher = SEntMan.SpawnEntity("CMFireExtinguisher", map.GridCoords);
            var nozzleSpray = SEntMan.GetComponent<SprayComponent>(nozzle);
            var extinguisherSpray = SEntMan.GetComponent<SprayComponent>(extinguisher);

            Assert.Multiple(() =>
            {
                Assert.That(reel.Water, Is.EqualTo(reel.MaxWater), "the tank starts full");
                Assert.That(reel.Cables, Is.Empty, "the line starts on the reel");
                Assert.That(nozzleSpray.SprayDistance, Is.GreaterThan(extinguisherSpray.SprayDistance), "range");
                Assert.That(nozzleSpray.VaporSpread, Is.LessThan(extinguisherSpray.VaporSpread), "spread");
            });
        });
    }

    [Test]
    public async Task FireTruckIsDrivableAndCarriesAFullHoseReel()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var truck = SEntMan.SpawnEntity("CMUVehicleFireTruck", map.GridCoords);
            var driver = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var reel = SEntMan.GetComponent<CMUAevHoseReelComponent>(truck);

            Assert.Multiple(() =>
            {
                Assert.That(Server.System<VehicleSystem>().TrySetOperator(
                    (truck, SEntMan.GetComponent<VehicleComponent>(truck)), driver), Is.True, "drivable");
                Assert.That(reel.MaxWater, Is.EqualTo(6500f), "a big water tank");
                Assert.That(reel.Water, Is.EqualTo(reel.MaxWater), "the tank starts full");
                Assert.That(SEntMan.GetComponent<CMUEmergencyLightsComponent>(truck).DriverAction, Is.Not.Null,
                    "the driver gets the emergency lights");
            });

            Assert.That(Server.System<ItemSlotsSystem>().GetItemOrNull(truck, "wheel-1"), Is.Not.Null,
                "it rolls out with its wheels fitted");

            foreach (var id in SEntMan.GetComponent<CMUEmergencyLightsComponent>(truck).LightPrototypes)
                Assert.That(id.Id, Does.StartWith("CMUEmergencyLightbarRed"), "red-only lightbar");

            SEntMan.SpawnEntity("CMUPropVehicleFireAmbulance", map.GridCoords);
        });
    }

    [Test]
    public async Task FireTruckHasTwoHosesOnePerPerson()
    {
        var map = await Pair.CreateTestMap();
        var take = typeof(CMUAevSystem).GetMethod("TakeNozzle", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await Server.WaitAssertion(() =>
        {
            var truck = SEntMan.SpawnEntity("CMUVehicleFireTruck", map.GridCoords);
            var reel = SEntMan.GetComponent<CMUAevHoseReelComponent>(truck);
            var aev = Server.System<CMUAevSystem>();
            var first = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var second = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var third = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            void Take(EntityUid user) => take.Invoke(aev, [new Entity<CMUAevHoseReelComponent>(truck, reel), user]);

            Take(first);
            Take(first);
            Assert.That(reel.Cables, Has.Count.EqualTo(1), "one person takes only one hose");

            Take(second);
            Assert.That(reel.Cables, Has.Count.EqualTo(2), "a second person takes the other hose");

            Take(third);
            Assert.That(reel.Cables, Has.Count.EqualTo(2), "there are only two hoses");
        });
    }

    [Test]
    public async Task NozzleNarrowsToAJetThatKnocksPeopleDown()
    {
        var map = await Pair.CreateTestMap();
        EntityUid victim = default;
        var startX = 0f;
        await Server.WaitAssertion(() =>
        {
            var user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var nozzle = SEntMan.SpawnEntity("CMUAevHoseNozzle", map.GridCoords);
            Assert.That(SEntMan.HasComponent<ItemToggleComponent>(nozzle), Is.False, "no safety catch");
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(user, nozzle), Is.True);

            Server.System<SharedInteractionSystem>().UseInHandInteraction(user, nozzle);
            var spray = SEntMan.GetComponent<SprayComponent>(nozzle);
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.GetComponent<CMUAevHoseNozzleComponent>(nozzle).Narrow, Is.True, "Z narrows it");
                Assert.That(spray.VaporAmount, Is.EqualTo(1), "a single jet");
                Assert.That(spray.SprayedPrototype.Id, Is.EqualTo("CMUAevHoseJet"));
            });

            victim = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords.Offset(new System.Numerics.Vector2(3f, 0f)));
            startX = Server.System<SharedTransformSystem>().GetWorldPosition(victim).X;

            // A jet travelling east, fired from just west of them.
            var jet = SEntMan.SpawnEntity("CMUAevHoseJet", map.GridCoords.Offset(new System.Numerics.Vector2(2.2f, 0f)));
            Server.System<Robust.Shared.Physics.Systems.SharedPhysicsSystem>()
                .SetLinearVelocity(jet, new System.Numerics.Vector2(9f, 0f));
        });

        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(victim), Is.True, "the jet knocks them down");
            Assert.That(Server.System<SharedTransformSystem>().GetWorldPosition(victim).X, Is.GreaterThan(startX + 0.5f),
                "they are washed the way the water was going");
        });
    }

    [TestCase("VehicleBoxVan")]
    [TestCase("VehicleHumvee")]
    [TestCase("VehicleAPC")]
    public async Task WheeledVehiclesRunOnFuelCans(string vehicleId)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var vehicle = SEntMan.SpawnEntity(vehicleId, map.GridCoords);
            var fuel = Server.System<Content.Shared.CMU14.Vehicle.Open.CMUVehicleFuelSystem>();
            Assert.That(fuel.HasFuel(vehicle), Is.True, "it starts fuelled");

            var solutions = Server.System<Content.Shared.Chemistry.EntitySystems.SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(vehicle, "fuel", out var tank, out _), Is.True);
            solutions.RemoveAllSolution(tank!.Value);
            Assert.That(fuel.HasFuel(vehicle), Is.False, "an empty tank stops it");
        });
    }

    [TestCase("VehicleTank")]
    [TestCase("VehicleAev")]
    public async Task TrackedVehiclesFillFromFuelCans(string vehicleId)
    {
        var map = await Pair.CreateTestMap();
        var pour = typeof(VehiclePowerSourceSharedSystem).GetMethod("PourFuelCan", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await Server.WaitAssertion(() =>
        {
            var vehicle = SEntMan.SpawnEntity(vehicleId, map.GridCoords);
            var tank = SEntMan.GetComponent<VehiclePowerSourceTankComponent>(vehicle);
            Assert.That(tank.FuelCans, Is.True);
            #pragma warning disable RA0002
            tank.Fuel = 0f;
            #pragma warning restore RA0002

            var can = SEntMan.SpawnEntity("RMCFuelCan", map.GridCoords);
            pour.Invoke(Server.System<VehiclePowerSourceSharedSystem>(),
                [new Entity<VehiclePowerSourceTankComponent>(vehicle, tank), can]);
            Assert.That(tank.Fuel, Is.EqualTo(60f).Within(0.01f), "a full fuel can pours in 60 units");
        });
    }

    [TestCase("VehicleAev", true)]
    [TestCase("CMUVehicleJeepCargo", false)]
    public async Task InspectConditionShowsFuelLeft(string vehicleId, bool external)
    {
        var map = await Pair.CreateTestMap();
        var examine = typeof(Content.Shared._RMC14.Vehicle.HardpointSystem)
            .GetMethod("GetDamageExamine", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await Server.WaitAssertion(() =>
        {
            var vehicle = SEntMan.SpawnEntity(vehicleId, map.GridCoords);
            var integrity = SEntMan.GetComponent<Content.Shared._RMC14.Vehicle.HardpointIntegrityComponent>(vehicle);
            var text = ((Robust.Shared.Utility.FormattedMessage) examine.Invoke(
                Server.System<Content.Shared._RMC14.Vehicle.HardpointSystem>(),
                [new Entity<Content.Shared._RMC14.Vehicle.HardpointIntegrityComponent>(vehicle, integrity)])!).ToString();

            Assert.That(text, Does.Contain("Fuel:"), text);
            Assert.That(text.Contains("External fuel tank:"), Is.EqualTo(external), text);
        });
    }

    [TestCase("AU14VehicleCivEMSAmbulance")]
    [TestCase("AU14VehicleCivCopMonoSupron")]
    [TestCase("VehicleCMBPoliceVan")]
    public async Task EmergencyVansRollOutWithWheels(string vehicleId)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var van = SEntMan.SpawnEntity(vehicleId, map.GridCoords);
            Assert.That(Server.System<ItemSlotsSystem>().GetItemOrNull(van, "wheel-1"), Is.Not.Null);
        });
    }
}
