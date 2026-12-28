using Content.Client.Verbs;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.EntitySystems;
using Content.Server.CMU14.Climbing;
using Content.Server.CMU14.ZLevels.Core;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared.Atmos;
using Content.Shared.CMU14.Falling;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Stunnable;
using Content.Shared.Verbs;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.CMU14.Climbing;

public sealed class CMULedgeDescentTest : GameTest
{
    private EntityUid _user;
    private EntityUid _network;
    private EntityUid _upper;
    private EntityUid _lower;
    private Tile _floor;

    public enum Interruption
    {
        LedgeRemoved,
        HandOccupied,
        Movement,
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task HangingIsVisibleBelowAndOnlyFinishingAvoidsDamage(bool letGo)
    {
        var client = ToClientUid(_user);
        await Client.WaitPost(() =>
        {
            var verbs = Client.System<VerbSystem>();
            var climb = new Verb { Text = East("cmu-ledge-climb") };
            verbs.ExecuteVerb(client, climb);
            verbs.ExecuteVerb(client, climb);
        });
        await RunTicksSync(10);
        await RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<TransformComponent>(client).MapUid, Is.EqualTo(ToClientUid(_lower)));
            Assert.That(CComp<CMUZPhysicsComponent>(client).LocalPosition, Is.Positive);
        });

        TimeSpan delay = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(_user).MapUid, Is.EqualTo(_lower));
            var grip = SComp<DoAfterComponent>(_user).DoAfters.Values.Single(d => !d.Cancelled);
            delay = grip.Args.Delay;
            Assert.That(Damage(), Is.EqualTo(FixedPoint2.Zero));
            if (letGo)
                Execute(Loc.GetString("cmu-ledge-release"));
        });
        await RunSeconds((float) delay.TotalSeconds + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<CMULedgeDescentComponent>(_user), Is.False);
            Assert.That(SComp<TransformComponent>(_user).MapUid, Is.EqualTo(_lower));
            Assert.That(SComp<CMUZPhysicsComponent>(_user).LocalPosition, Is.Zero.Within(0.01f));
            Assert.That(Damage() > 0, Is.EqualTo(letGo));
        });
    }

    [Test]
    public async Task EligibilityAndDestinationAreCheckedAgainBeforeLeaving()
    {
        await Server.WaitAssertion(() =>
        {
            var roll = East("cmu-ledge-roll");
            var climb = East("cmu-ledge-climb");
            var skills = Server.System<SkillsSystem>();
            skills.SetSkill(_user, "RMCSkillEndurance", 1);
            Assert.That(Find(roll), Is.Null);
            Assert.That(Find(climb), Is.Not.Null);
            skills.SetSkill(_user, "RMCSkillEndurance", 2);
            var stale = Find(roll);
            Assert.That(stale, Is.Not.Null);
            Equip("CMArmorM3Heavy", "outerClothing");
            Assert.That(Find(roll), Is.Null);
            Assert.That(Find(climb), Is.Not.Null);
            stale!.Act!();
            Assert.That(SComp<TransformComponent>(_user).MapUid, Is.EqualTo(_upper));

            var maps = Server.System<SharedMapSystem>();
            var tile = new Vector2i(1, 0);
            stale = Find(climb);
            maps.SetTile(_lower, SComp<MapGridComponent>(_lower), tile, Tile.Empty);
            Assert.That(Find(climb), Is.Null, "A shaft is not a one-level landing.");
            maps.SetTile(_lower, SComp<MapGridComponent>(_lower), tile, _floor);
            maps.SetTile(_upper, SComp<MapGridComponent>(_upper), tile, _floor);
            Assert.That(Find(climb), Is.Null, "An intact floor is not an edge.");
            maps.SetTile(_upper, SComp<MapGridComponent>(_upper), tile, Tile.Empty);
            SSpawnAtPosition("WallSolid", new EntityCoordinates(_lower, new Vector2(1.5f, 0.5f)));
            Assert.That(Find(climb), Is.Null);
            stale!.Act!();
            Assert.That(SComp<TransformComponent>(_user).MapUid, Is.EqualTo(_upper));
        });
    }

    [TestCase("CMArmorM3Medium", "outerClothing")]
    [TestCase("AU14IMPBackpackMarine", "back")]
    public async Task GearSlowsRecoveryWithoutCausingInjury(string gear, string slot)
    {
        await Server.WaitPost(() =>
        {
            Server.System<SkillsSystem>().SetSkill(_user, "RMCSkillEndurance", 2);
            Equip("CMArmorM3Light", "outerClothing");
        });
        var light = await Roll();
        await Server.WaitAssertion(() =>
        {
            Server.System<SharedTransformSystem>().SetCoordinates(_user, Takeoff());
            if (slot == "outerClothing")
                Assert.That(Server.System<InventorySystem>().TryUnequip(_user, slot, force: true), Is.True);
            Equip(gear, slot);
        });
        await RunTicksSync(3);
        var loaded = await Roll();
        Assert.That(loaded, Is.GreaterThan(light));
    }

    [Test]
    public async Task AFullHandPreventsGrippingButStillAllowsARoll()
    {
        await Server.WaitAssertion(() =>
        {
            Server.System<SkillsSystem>().SetSkill(_user, "RMCSkillEndurance", 2);
            var climb = East("cmu-ledge-climb");
            var stale = Find(climb);
            Assert.That(stale, Is.Not.Null);
            FillHand();
            Assert.That(Find(climb)?.Disabled, Is.True);
            stale!.Act!();
            Assert.That(SComp<TransformComponent>(_user).MapUid, Is.EqualTo(_upper));
            Assert.That(Find(East("cmu-ledge-roll")), Is.Not.Null);
        });
    }

    [TestCase(Interruption.LedgeRemoved)]
    [TestCase(Interruption.HandOccupied)]
    [TestCase(Interruption.Movement)]
    public async Task LosingTheGripResumesTheFall(Interruption interruption)
    {
        await Server.WaitAssertion(() =>
        {
            Execute(East("cmu-ledge-climb"));
            switch (interruption)
            {
                case Interruption.LedgeRemoved:
                    var maps = Server.System<SharedMapSystem>();
                    maps.SetTile(_upper, SComp<MapGridComponent>(_upper), Vector2i.Zero, Tile.Empty);
                    break;
                case Interruption.HandOccupied:
                    FillHand();
                    break;
                case Interruption.Movement:
                    var mover = SComp<InputMoverComponent>(_user);
                    mover.HeldMoveButtons = MoveButtons.Right;
                    var input = new MoveInputEvent((_user, mover), MoveButtons.None);
                    SEntMan.EventBus.RaiseLocalEvent(_user, ref input);
                    mover.HeldMoveButtons = MoveButtons.None;
                    break;
            }
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<CMULedgeDescentComponent>(_user), Is.False);
            Assert.That(Damage(), Is.GreaterThan(FixedPoint2.Zero));
        });
    }

    [Test]
    public async Task RollDoesNotHitSomeoneWhoMovesUnderTheClimber()
    {
        EntityUid bystander = default;
        await Server.WaitAssertion(() =>
        {
            Server.System<SkillsSystem>().SetSkill(_user, "RMCSkillEndurance", 2);
            Execute(East("cmu-ledge-roll"));
            bystander = SSpawnAtPosition("CMMobHuman", SComp<TransformComponent>(_user).Coordinates);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(bystander), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(bystander), Is.False);
        });
    }

    [Test]
    public async Task AnExistingSoftLandingDoesNotRequireEitherAction()
    {
        await Server.WaitAssertion(() =>
        {
            Server.System<SkillsSystem>().SetSkill(_user, "RMCSkillEndurance", 2);
            SEntMan.EnsureComponent<CMUSoftLandingComponent>(_user);
            Assert.That(Find(East("cmu-ledge-roll")), Is.Null);
            Assert.That(Find(East("cmu-ledge-climb")), Is.Null);
            Server.System<SharedTransformSystem>().SetCoordinates(_user, Takeoff().Offset(Vector2.UnitX));
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(_user).MapUid, Is.EqualTo(_lower));
            Assert.That(Damage(), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(_user), Is.False);
        });
    }

    [Test]
    public async Task RollRequiresTrainingAtImpact()
    {
        await Server.WaitAssertion(() =>
        {
            var skills = Server.System<SkillsSystem>();
            skills.SetSkill(_user, "RMCSkillEndurance", 2);
            Execute(East("cmu-ledge-roll"));
            skills.SetSkill(_user, "RMCSkillEndurance", 0);
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(_user).MapUid, Is.EqualTo(_lower));
            Assert.That(Damage(), Is.GreaterThan(FixedPoint2.Zero));
        });
    }

    [Test]
    public async Task SteppingOffWithoutChoosingRollStillHurts()
    {
        await Server.WaitAssertion(() =>
        {
            Server.System<SkillsSystem>().SetSkill(_user, "RMCSkillEndurance", 2);
            Assert.That(Find(East("cmu-ledge-roll")), Is.Not.Null);
            Server.System<SharedTransformSystem>().SetCoordinates(_user, Takeoff().Offset(Vector2.UnitX));
        });
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(_user).MapUid, Is.EqualTo(_lower));
            Assert.That(Damage(), Is.GreaterThan(FixedPoint2.Zero));
        });
    }

    private async Task<TimeSpan> Roll()
    {
        TimeSpan start = default;
        TimeSpan recovery = default;
        await Server.WaitAssertion(() =>
        {
            start = SGameTiming.CurTime;
            Execute(East("cmu-ledge-roll"));
        });
        await RunSeconds(0.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(_user).MapUid, Is.EqualTo(_lower));
            Assert.That(SEntMan.HasComponent<CMULedgeDescentComponent>(_user), Is.False);
            Assert.That(Damage(), Is.EqualTo(FixedPoint2.Zero));
            var down = SComp<KnockedDownComponent>(_user);
            Assert.That(down.AutoStand, Is.True);
            recovery = down.NextUpdate - start;
        });
        await RunSeconds((float) recovery.TotalSeconds + 2);
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<KnockedDownComponent>(_user), Is.False));
        return recovery;
    }

    private void FillHand()
    {
        var item = SSpawnAtPosition("CMWelder", SComp<TransformComponent>(_user).Coordinates);
        Assert.That(Server.System<SharedHandsSystem>().TryPickup(_user, item), Is.True);
    }

    private void Equip(string item, string slot)
    {
        var gear = SSpawnAtPosition(item, Takeoff());
        Assert.That(Server.System<InventorySystem>().TryEquip(_user, gear, slot, force: true), Is.True);
    }

    private FixedPoint2 Damage()
        => Server.System<DamageableSystem>().GetTotalDamage(_user);

    private static string East(string key)
        => Loc.GetString(key, ("direction", Loc.GetString("cmu-ledge-east")));

    private Verb? Find(string text)
        => Server.System<SharedVerbSystem>().GetLocalVerbs(_user, _user, typeof(Verb))
            .SingleOrDefault(v => v.Text == text);

    private void Execute(string text)
    {
        var verb = Find(text);
        Assert.That(verb, Is.Not.Null, text);
        Server.System<SharedVerbSystem>().ExecuteVerb(verb!, _user, _user);
    }

    private EntityCoordinates Takeoff()
        => new(_upper, new Vector2(0.5f));

    [SetUp]
    public async Task CreateLedge()
    {
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var levels = Server.System<CMUZLevelsSystem>();
            _floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            _lower = maps.CreateMap(runMapInit: true);
            _upper = maps.CreateMap(runMapInit: true);
            foreach (var map in new[] { _lower, _upper })
            {
                // Map grids use the ordinary Z physics path.
                var grid = SEntMan.EnsureComponent<MapGridComponent>(map);
                maps.SetTile(map, grid, Vector2i.Zero, _floor);
                // Vacuum damage would interrupt the grip independently of the fall.
                var air = new float[Atmospherics.AdjustedNumberOfGases];
                air[(int) Gas.Oxygen] = 21.824779f;
                air[(int) Gas.Nitrogen] = 82.10312f;
                Server.System<AtmosphereSystem>().SetMapAtmosphere(map, false,
                    new GasMixture(air, Atmospherics.T20C));
            }

            maps.SetTile(_lower, SComp<MapGridComponent>(_lower), new Vector2i(1, 0), _floor);
            var network = levels.CreateZNetwork();
            _network = network;
            Assert.That(levels.TryAddMapsIntoZNetwork(network, new() { [_lower] = 0, [_upper] = 1 }), Is.True);
            _user = SSpawnAtPosition("CMMobHuman", Takeoff());
            Server.PlayerMan.SetAttachedEntity(ServerSession!, _user);
        });
        await RunUntilSynced();
    }

    [TearDown]
    public async Task DeleteLedge()
    {
        await Server.WaitPost(() =>
        {
            SEntMan.DeleteEntity(_upper);
            SEntMan.DeleteEntity(_lower);
            SEntMan.DeleteEntity(_network);
        });
    }
}
