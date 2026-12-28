using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.CorporateWork;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Rules;
using Content.Shared.CCVar;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Roles;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.ThirdParty;

public sealed class CMULasalleExtractionTest : GameTest
{
    public override PoolSettings PoolSettings
        => new() { InLobby = true, Dirty = true };

    [TestCase("AU14JobWYGuard", false, true)]
    [TestCase("AU14JobWYGuard", true, false)]
    [TestCase("CMUJobLasalleStrikeTeamOperator", false, false)]
    public async Task OnlySurvivingWyPassengersReturnToLobby(string job, bool dead, bool expectLobby)
    {
        var map = await Pair.CreateTestMap();
        var player = ServerSession!;
        var ticker = Server.System<GameTicker>();
        var minds = Server.System<SharedMindSystem>();
        var verbs = Server.System<SharedVerbSystem>();
        EntityUid leader = default, operatorBody = default, zone = default, ship = default;
        EntityUid passenger = default, ashore = default;
        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(CCVars.FTLCooldown, 1f);
            SEntMan.EnsureComponent<RMCPlanetComponent>(map.MapUid);
            leader = SSpawnAtPosition("CMUJobLasalleStrikeTeamLeader", map.GridCoords);
            operatorBody = SSpawnAtPosition("CMUJobLasalleStrikeTeamOperator", map.GridCoords);
            var request = Loc.GetString("cmu-recovery-strike-request");
            var call = verbs.GetLocalVerbs(leader, leader, typeof(Verb)).Single(v => v.Text == request);
            Assert.That(verbs.GetLocalVerbs(operatorBody, operatorBody, typeof(Verb)).Any(v => v.Text == request),
                Is.False);
            Assert.That(verbs.GetLocalVerbs(leader, operatorBody, typeof(Verb)).Any(v => v.Text == request), Is.False);
            verbs.ExecuteVerb(call, leader, leader);
            Assert.That(verbs.GetLocalVerbs(leader, leader, typeof(Verb)).Any(v => v.Text == request), Is.True,
                "A failed dispatch must leave the call available.");

            var restricted = SSpawnAtPosition("CMDropshipDestinationGovforWhitelist",
                map.GridCoords.Offset(new Vector2(20, 0)));
            var far = SSpawnAtPosition("CMDropshipDestination", map.GridCoords.Offset(new Vector2(100, 0)));
            zone = SSpawnAtPosition("CMDropshipDestinationThirdPartyWhitelist",
                map.GridCoords.Offset(new Vector2(40, 0)));
            verbs.ExecuteVerb(call, leader, leader);
            verbs.ExecuteVerb(call, leader, leader);
            Assert.That(SComp<DropshipDestinationComponent>(restricted).Ship, Is.Null);
            Assert.That(SComp<DropshipDestinationComponent>(far).Ship, Is.Null,
                "Only the nearest free pad is reserved.");
            Assert.That(SComp<DropshipDestinationComponent>(zone).Ship, Is.Not.Null);
            ship = SComp<DropshipDestinationComponent>(zone).Ship!.Value;
            Assert.That(verbs.GetLocalVerbs(leader, leader, typeof(Verb)).Any(v => v.Text == request), Is.False);
        });

        await Pair.RunTicksSync(Pair.SecondsToTicks(22));
        await Server.WaitAssertion(() =>
        {
            var pickup = SComp<CMURecoveryShuttleComponent>(ship);
            Assert.That(pickup.Phase, Is.EqualTo(RecoveryPhase.Boarding));
            Assert.That(pickup.Departure, Is.GreaterThan(SGameTiming.CurTime));
            var children = SComp<TransformComponent>(ship).ChildEnumerator;
            var canBoard = false;
            while (children.MoveNext(out var child))
            {
                Assert.That(SEntMan.HasComponent<MobStateComponent>(child), Is.False,
                    "Extraction brought reinforcements.");
                if (!SEntMan.HasComponent<DoorComponent>(child))
                    continue;

                canBoard |= Server.System<SharedDoorSystem>().CanOpen(child, user: operatorBody);
            }
            Assert.That(canBoard, Is.True, "An operator must be able to open a hatch without the leader.");

            var deck = SComp<TransformComponent>(pickup.Seat).Coordinates;
            var transform = Server.System<SharedTransformSystem>();
            transform.SetCoordinates(leader, deck);
            transform.SetCoordinates(operatorBody, deck);
            passenger = SSpawnAtPosition("CMMobHuman", deck);
            ashore = SSpawnAtPosition("CMMobHuman", deck);
            transform.SetCoordinates(ashore, map.GridCoords);
            ticker.PlayerJoinGame(player, silent: true);
            var mind = minds.GetOrCreateMind(player.UserId);
            minds.TransferTo(mind, passenger);
            Server.System<SharedRoleSystem>().MindAddJobRole(mind, silent: true, jobPrototype: job);
            if (dead)
                Server.System<MobStateSystem>().ChangeMobState(passenger, MobState.Dead);
        });

        await Pair.RunTicksSync(Pair.SecondsToTicks(2));
        await Server.WaitAssertion(() =>
        {
            var pickup = SComp<CMURecoveryShuttleComponent>(ship);
            Assert.That(pickup.Phase, Is.EqualTo(RecoveryPhase.Boarding),
                "The first passenger must not trigger takeoff.");
            Assert.That(player.AttachedEntity, Is.EqualTo(passenger));
            pickup.Departure = SGameTiming.CurTime;
        });

        await Pair.RunTicksSync(Pair.SecondsToTicks(8));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<CMURecoveryShuttleComponent>(ship).Phase, Is.EqualTo(RecoveryPhase.Returning));
            Assert.That(SComp<TransformComponent>(operatorBody).GridUid, Is.EqualTo(ship));
            Assert.That(player.AttachedEntity, Is.EqualTo(passenger), "The passenger is still in transit.");
        });

        await Pair.RunTicksSync(Pair.SecondsToTicks(14));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<DropshipDestinationComponent>(zone).Ship, Is.Null);
            Assert.That(SEntMan.EntityExists(leader), Is.False);
            Assert.That(SEntMan.EntityExists(operatorBody), Is.False);
            Assert.That(SEntMan.EntityExists(passenger), Is.False);
            Assert.That(SEntMan.EntityExists(ashore), Is.True);
            if (!expectLobby)
            {
                Assert.That(ticker.PlayerGameStatuses[player.UserId], Is.EqualTo(PlayerGameStatus.JoinedGame));
                return;
            }

            Assert.That(ticker.PlayerGameStatuses[player.UserId], Is.EqualTo(PlayerGameStatus.NotReadyToPlay));
            Assert.That(minds.TryGetMind(player.UserId, out _, out _), Is.False);
            var markets = Server.System<CMUMarketsSystem>();
            markets.GetPrice("CMUStockWeylandYutani");
            Assert.That(markets.CountCasualties("CMUStockWeylandYutani"), Is.EqualTo((1, 0, 0)));
        });
    }
}
