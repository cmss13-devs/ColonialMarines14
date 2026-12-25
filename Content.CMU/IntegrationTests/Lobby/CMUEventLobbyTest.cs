using System.Linq;
using Content.Client.Lobby.UI;
using Content.Client.Players.PlayTimeTracking;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using OperationWindow = Content.Client.CMU14.Lobby.CMUOperationWindow;
using SquadWindow = Content.Client.CMU14.Expeditions.CMUSquadPanelWindow;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Server.CMU14.Lobby;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Lobby;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Console;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using ClientAccess = Content.Client.CMU14.Lobby.CMUEventAccessSystem;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CMUEventLobbyTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    private const string GovforJob = "CMUEventTestGovfor";
    private const string OpforJob = "CMUEventTestOpfor";
    private const string OfficerJob = "CMUEventTestOfficer";
    private static readonly ProtoId<GameMapPrototype> StationMap = "CMUEventTestStation";

    [TestPrototypes]
    private const string Prototypes = """
- type: playTimeTracker
  id: CMUEventTestPlaytime

- type: job
  id: CMUEventTestGovfor
  name: cmu-event-code-title
  playTimeTracker: CMUEventTestPlaytime
  roundSide: Govfor
  roundRole: CMUEventTestRifleman

- type: job
  id: CMUEventTestOpfor
  name: cmu-event-code-title
  playTimeTracker: CMUEventTestPlaytime
  roundSide: Opfor
  roundRole: CMUEventTestRifleman

- type: job
  id: CMUEventTestOfficer
  name: cmu-event-code-title
  playTimeTracker: CMUEventTestPlaytime
  roundSide: Opfor
  roundRole: CMUEventTestCommander

- type: gameMap
  id: CMUEventTestStation
  minPlayers: 0
  mapName: Event test
  mapPath: /Maps/Test/empty.yml
  stations:
    Empty:
      mapNameTemplate: Event test
      stationProto: StandardNanotrasenStation
      components:
      - type: StationJobs
        availableJobs:
          CMUEventTestGovfor: [2, 2]
          CMUEventTestOpfor: [2, 2]
          CMUEventTestOfficer: [1, 1]
""";

    private EntityUid CreateStation()
    {
        var map = SProtoMan.Index(StationMap);
        return SEntMan.System<StationSystem>().InitializeNewStation(map.Stations["Empty"], null, "Event test", map);
    }

    [Test]
    public async Task PveLobbyStartsWithMarinesAndReplacesOnlyPublishedRoles()
    {
        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var access = SEntMan.System<CMUEventAccessSystem>();
            Assert.That(access.OperationRoles, Is.EqualTo(CMUOperationDefaults.MarineSquad()));
            Assert.That(access.Exclusive, Is.True);
            Assert.That(access.TryPublish(new CMUOperationMessage(CMUOperationAction.Publish)
            {
                Revision = access.Revision, Exclusive = true, Roles = access.OperationRoles.ToList(),
            }, out var message), Is.True, message);
            var euis = Server.ResolveDependency<EuiManager>();
            euis.OpenEui(new CMUOperationEui(), ServerSession!);
            euis.OpenEui(new Content.Server.CMU14.Expeditions.CMUSquadPanelEui(), ServerSession!);
        });
        await Pair.RunTicksSync(10);
        BoxContainer jobs = null!;
        await Client.WaitAssertion(() =>
        {
            var access = CEntMan.System<ClientAccess>();
            Assert.That(access.Board?.Pve, Is.True);
            Assert.That(access.Board!.Roles.Sum(role => role.Slots), Is.EqualTo(8));
            Assert.That(access.Board.Roles.All(role => role.PersonalGear && !role.Locked), Is.True);
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var lobby = (LobbyGui) ui.ActiveScreen!;
            lobby.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup);
            var setup = lobby.CharacterSetupState.Children.OfType<CharacterSetupGui>().Single();
            var editor = setup.FindControl<BoxContainer>("CharEditor").Children.OfType<HumanoidProfileEditor>().Single();
            var tabs = editor.FindControl<TabContainer>("TabContainer");
            var pve = editor.FindControl<BoxContainer>("PveTab").GetPositionInParent();
            Assert.That(tabs.GetTabVisible(pve), Is.True);
            foreach (var name in new[] { "ColonyFallTabs", "ForceOnForceTabs", "InsurgencyTabs", "DistressSignalTabs" })
                Assert.That(TabContainer.GetTabVisible(editor.FindControl<TabContainer>(name).Parent!), Is.False, name);
            tabs.CurrentTab = pve;
            jobs = editor.FindControl<BoxContainer>("PveJobs");
            Assert.That(jobs.ChildCount, Is.EqualTo(4));
            var windows = ui.WindowRoot.Children;
            var op = windows.OfType<OperationWindow>().Single();
            Assert.That(op.Pages.ChildCount, Is.EqualTo(5));
            op.Pages.CurrentTab = 4;
            Assert.That(op.EventsPage.Children.Single(), Is.TypeOf<Content.Client.CMU14.Lobby.CMUEventSetupWindow>());
            Assert.That(op.LiveControls.Visible, Is.False);
            Assert.That(op.SpawnTool.Disabled, Is.True);
            Assert.That(op.Jobs.Count, Is.GreaterThan(4));
            var preferences = jobs.Children.Last().Children.Single().Children.OfType<BoxContainer>().First().Children.OfType<BoxContainer>().Single();
            Assert.That(preferences.Children.OfType<Button>().Count(), Is.EqualTo(4));
            op.Pages.CurrentTab = 2;
            Assert.That(op.Countdown.Disabled, Is.False);
            Assert.That(op.Publish.Disabled, Is.True);
            var squad = windows.OfType<SquadWindow>().Single();
            Assert.That(squad.Role.ItemCount, Is.GreaterThan(10));
            Assert.That(squad.Location.ItemCount, Is.EqualTo(3));
            Assert.That(squad.CommandTabs.CurrentTab, Is.EqualTo(1));
            op.Close();
            squad.Close();
            access.ChooseOperationRole("AU14JobGOVFORSquadSergeant");
            access.ChooseOperationRole("AU14JobGOVFORPlatoonCorpsman", JobPriority.Low);
            access.ChooseOperationRole("AU14JobGOVFORSquadAutomaticRifleman", JobPriority.Medium);
            access.ChooseOperationRole("AU14JobGOVFORSquadAutomaticRifleman", JobPriority.Never);
            access.ChooseOperationRole("AU14JobGOVFORSquadRifleman");
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            var access = SEntMan.System<CMUEventAccessSystem>();
            var id = ServerSession!.UserId;
            Assert.That(access.GetOperationChoice(id), Is.EqualTo("AU14JobGOVFORSquadRifleman"));
            var original = HumanoidCharacterProfile.DefaultWithSpecies();
            var assignments = new Dictionary<NetUserId, HumanoidCharacterProfile> { [id] = original };
            access.ApplyOperationChoices(assignments);
            var applied = assignments[id].JobPriorities;
            Assert.That(applied["AU14JobGOVFORSquadRifleman"], Is.EqualTo(JobPriority.High));
            Assert.That(applied["AU14JobGOVFORSquadSergeant"], Is.EqualTo(JobPriority.Medium));
            Assert.That(applied["AU14JobGOVFORPlatoonCorpsman"], Is.EqualTo(JobPriority.Low));
            Assert.That(applied.ContainsKey("AU14JobGOVFORSquadAutomaticRifleman"), Is.False);
            Assert.That(original.JobPriorities, Is.Not.EqualTo(applied));
            Assert.That(SEntMan.System<Content.Server.CMU14.Round.AuRoundSystem>().ManualOperationSpawns, Is.True);
            var plan = new CMUOperationMessage(CMUOperationAction.Publish) { Revision = access.Revision };
            Assert.That(access.TryPublish(plan, out _), Is.False);
            plan.Roles = [new CMUOperationRole(OfficerJob, -1, "", 0, 0, "", "", CMUDeployment.Planet, 1, 2, "hand=Paper")];
            plan.Exclusive = true;
            Assert.That(access.TryPublish(plan, out _), Is.True);
            Assert.That(access.GetOperationChoice(id), Is.Null);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var board = CEntMan.System<ClientAccess>().Board!;
            Assert.That(board.Selected, Is.Null);
            Assert.That(board.Roles.Single().Job, Is.EqualTo(OfficerJob));
            Assert.That(board.Roles.Single().PersonalGear, Is.False);
            Assert.That(board.Roles.Single().Destination, Is.EqualTo(CMUDeployment.Planet));
            Assert.That(jobs.ChildCount, Is.EqualTo(1));
            Assert.That(board.Roles.Single().Slots, Is.EqualTo(-1));
            Assert.That(board.Roles.Single().GearIcons, Is.EqualTo(new[] { "Paper" }));
            var row = jobs.Children.Single().Children.Single().Children.OfType<BoxContainer>().ToArray();
            Assert.That(row.Last().Children.OfType<TextureRect>().Single().Texture, Is.Not.Null);
            Assert.That(row.First().Children.OfType<Button>().Reverse().Skip(1).First().Disabled, Is.True,
                "The replacement role has a GM kit.");
            var lobby = (LobbyGui) Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
            lobby.SwitchState(LobbyGui.LobbyGuiState.Default);
        });
        await Server.WaitAssertion(() =>
        {
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(SEntMan.System<CMUEventAccessSystem>().OperationRoles, Is.EqualTo(CMUOperationDefaults.MarineSquad()));
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, false);
        });
    }

    [Test]
    public async Task OperationUsesUnitProfileAndKitWithoutStartingVotes()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var round = SEntMan.System<Content.Server.CMU14.Round.AuRoundSystem>();
            round.StartVoteSequence();
            Assert.That(round.IsVoteSequenceRunning(), Is.False);
            Assert.That(round.SelectedPreset?.ID, Is.EqualTo("CMUPveOperation"));
            Assert.That(round.GetSelectedPlanetId(), Is.EqualTo("AUPlanetShepherdsPride"));
            var votes = Server.ResolveDependency<Content.Server.Voting.Managers.IVoteManager>();
            votes.CreateStandardVote(null, Content.Shared.Voting.StandardVoteType.Preset);
            votes.CreateStandardVote(null, Content.Shared.Voting.StandardVoteType.Map);
            Assert.That(votes.ActiveVotes, Is.Empty);

            var access = SEntMan.System<CMUEventAccessSystem>();
            const string rifle = "AU14JobGOVFORSquadRifleman";
            var job = SProtoMan.Index<JobPrototype>(rifle);
            var role = access.GetOperationRole(rifle)!;
            var plan = new CMUOperationMessage(CMUOperationAction.Publish)
            {
                Revision = access.Revision,
                Roles = [role with { Platoon = "BadPlatoon" }],
                Exclusive = true,
            };
            Assert.That(access.TryPublish(plan, out _), Is.False);
            plan.Roles = [role with { Platoon = "UPP", Items = "pocket1=Pen" }];
            Assert.That(access.TryPublish(plan, out var feedback), Is.True, feedback);
            Assert.That(CMUOperationUnits.Variant(SProtoMan, job, "UPP").ID, Is.EqualTo(rifle + "UPP"));
            Assert.That(CMUOperationUnits.Variant(SProtoMan, job, "WEYU").ID, Is.EqualTo(rifle + "WYPMC"));
            var tech = SProtoMan.Index<JobPrototype>("AU14JobGOVFOREngineeringTech");
            var unit = SProtoMan.Index<Content.Shared.CMU14.util.PlatoonPrototype>("LACN");
            var kit = CMUOperationUnits.Basis(SProtoMan, tech, unit, "");
            Assert.That(kit?.ID, Is.EqualTo("CMUGearLACNGOVFOREngineeringTech"));
            var basic = CMUOperationUnits.Basis(SProtoMan, job, null, "")!;
            var edited = CMUOperationKit.Apply(basic, "ears=-,hand=Pen,hand=-,pack=Pen,pack=-");
            Assert.That(edited.Equipment.ContainsKey("ears"), Is.False);
            Assert.That(edited.Equipment.ContainsKey("id"), Is.True);
            Assert.That(edited.Inhand, Is.Empty);
            Assert.That(edited.Storage.ContainsKey("back"), Is.False);
            Assert.That(basic.Equipment.ContainsKey("ears"), Is.True);

            var station = CreateStation();
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var spawn = SEntMan.AddComponent<SpawnPointComponent>(SEntMan.SpawnEntity(null, map.GridCoords));
            spawn.Job = rifle;
            spawn.SpawnType = SpawnPointType.Job;
            var mob = SEntMan.System<StationSpawningSystem>().SpawnPlayerCharacterOnStation(station, rifle,
                HumanoidCharacterProfile.DefaultWithSpecies(), player: ServerSession);
            Assert.That(mob, Is.Not.Null);
            Assert.That(SEntMan.GetComponent<CMUOperationUnitComponent>(mob!.Value).Platoon.ID, Is.EqualTo("UPP"));
            var inventory = SEntMan.System<Content.Shared.Inventory.InventorySystem>();
            Assert.That(inventory.TryGetSlotEntity(mob.Value, "pocket1", out var pen), Is.True);
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(pen!.Value).EntityPrototype?.ID, Is.EqualTo("Pen"));
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var role = CEntMan.System<ClientAccess>().Board!.Roles.Single();
            Assert.That(role.Platoon, Is.EqualTo("UPP"));
            Assert.That(role.GearIcons.First(), Is.EqualTo("Pen"));
            var window = new Content.Client.CMU14.Lobby.CMUOperationKitWindow();
            window.Setup(role.Job, null, "pocket1=Pen", ["Pen", "Paper"],
                CEntMan.System<Robust.Client.GameObjects.SpriteSystem>(), CProtoMan,
                CEntMan.ComponentFactory, _ => { });
            Assert.That(window.Worn.Count, Is.GreaterThan(10));
            Assert.That(window.Tiles.ChildCount, Is.EqualTo(2));
            window.Query.SetText("Paper", invokeEvent: true);
            Assert.That(window.Tiles.ChildCount, Is.EqualTo(1));
            Assert.That(window.Tiles.Children.Single().Children.OfType<BoxContainer>().Single()
                .Children.OfType<TextureRect>().Single().Texture, Is.Not.Null);
            window.Dispose();
        });
    }

    [Test]
    public async Task GameMasterAppointmentsExpireWithoutHostOrPermissionManagement()
    {
        await Server.WaitPost(() => Server.CfgMan.SetCVar(CCVars.ConsoleLoginLocal, false));
        var players = await Server.AddDummySessions(2);
        await Pair.RunTicksSync(30);
        await Server.WaitAssertion(() =>
        {
            var manager = (AdminManager) Server.ResolveDependency<IAdminManager>();
            var gm = players[0];
            Assert.That(manager.GetAdminData(gm), Is.Null);
            Assert.That(manager.SetGameMaster(gm, players[1], true), Is.False);
            Assert.That(manager.SetGameMaster(ServerSession!, gm, true), Is.True);
            var data = manager.GetAdminData(gm)!;
            Assert.That(data.HasFlag(AdminFlags.Spawn | AdminFlags.Round | AdminFlags.Admin), Is.True);
            Assert.That(data.Flags & (AdminFlags.Host | AdminFlags.Permissions | AdminFlags.Ban), Is.EqualTo(AdminFlags.None));
            Assert.That(manager.SetGameMaster(gm, players[1], true), Is.False);
            Assert.That(manager.SetGameMaster(ServerSession!, gm, false), Is.True);
            Assert.That(manager.GetAdminData(gm, true), Is.Null);
            Assert.That(manager.SetGameMaster(ServerSession!, gm, true), Is.True);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(manager.GetAdminData(gm, true), Is.Null);
            Assert.That(manager.CanAppoint(ServerSession!), Is.True);
        });
    }

    [Test]
    public async Task OperationRosterIsAtomicAndEnforcedAcrossTheLobby()
    {
        var map = await Pair.CreateTestMap();
        var outsider = new NetUserId(Guid.NewGuid());
        await Server.WaitAssertion(() =>
        {
            var access = SEntMan.System<CMUEventAccessSystem>();
            var session = ServerSession!;
            var panel = new CMUOperationEui();
            Server.ResolveDependency<EuiManager>().OpenEui(panel, session);
            var role = new CMUOperationRole(OfficerJob, 3, session.Name, 0, 0, "RMCRankPrivate",
                "", CMUDeployment.Default, 0, 0, "pocket1=Pen,hand=Paper,pack=Paper");
            var plan = new CMUOperationMessage(CMUOperationAction.Publish)
            {
                Revision = access.Revision,
                Roles = [role],
                Exclusive = true,
                Briefing = "Recover the recorder",
            };
            panel.HandleMessage(plan);
            Assert.That(access.Briefing, Is.EqualTo(plan.Briefing));
            var basis = new StartingGearPrototype
            {
                Equipment = { ["pocket1"] = "Paper" },
                Storage = { ["back"] = ["Pen"] },
            };
            var gear = CMUOperationKit.Apply(basis, access.GetOperationRole(OfficerJob)!.Items);
            Assert.That(gear.Equipment["pocket1"].Id, Is.EqualTo("Pen"));
            Assert.That(gear.Inhand.Single().Id, Is.EqualTo("Paper"));
            Assert.That(gear.Storage["back"].Select(p => p.Id), Is.EqualTo(new[] { "Pen", "Paper" }));
            Assert.That(basis.Equipment["pocket1"].Id, Is.EqualTo("Paper"));
            Assert.That(basis.Inhand, Is.Empty);
            Assert.That(basis.Storage["back"], Has.Count.EqualTo(1));
            Assert.That(access.CanAccessJob(session.UserId, OfficerJob), Is.True);
            Assert.That(access.CanAccessJob(outsider, OfficerJob), Is.False);
            Assert.That(access.CanAccessJob(session.UserId, GovforJob), Is.False);
            Assert.That(access.GetLockedJobs(outsider), Does.Contain(new ProtoId<JobPrototype>(OfficerJob)));
            Assert.That(access.TryPublish(plan, out _), Is.False, "Stale revisions must be rejected.");
            plan.Revision = access.Revision;
            plan.Roles = [role with { Job = GovforJob }, role with { Gear = "CMUInvalidPreset" }];
            Assert.That(access.TryPublish(plan, out _), Is.False);
            Assert.That(access.OperationRoles.Single().Job, Is.EqualTo(OfficerJob));
            foreach (var edits in new[] { "id=Pen", "hat=Pen", "pack=MissingItem", "pocket1=Pen,pocket1=Paper" })
            {
                plan.Roles = [role with { Items = edits }];
                Assert.That(access.TryPublish(plan, out _), Is.False, edits);
            }
            plan.Roles = [role with { Roster = "no-such-account" }];
            Assert.That(access.TryPublish(plan, out _), Is.False);
            Assert.That(access.Revision, Is.EqualTo(plan.Revision));

            var station = CreateStation();
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMURoundJobsReadyEvent());
            var jobs = SEntMan.System<StationJobsSystem>();
            Assert.That(jobs.GetJobs(station)[OfficerJob], Is.EqualTo(3));
            Assert.That(jobs.GetRoundStartJobs(station)[OfficerJob], Is.EqualTo(3));
            var profile = HumanoidCharacterProfile.DefaultWithSpecies();
            Assert.That(SEntMan.System<GameTicker>().DoSpawn(session, profile, station, GovforJob, true,
                out _, out _, out _), Is.False);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var access = CEntMan.System<ClientAccess>();
            Assert.That(access.HasOperation, Is.True);
            Assert.That(access.IsLocked(GovforJob), Is.True);
            Assert.That(access.IsLocked(OfficerJob), Is.False);
            access.OpenBriefing();
            access.ChooseOperationRole(OfficerJob);
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            var access = SEntMan.System<CMUEventAccessSystem>();
            var profiles = new Dictionary<NetUserId, HumanoidCharacterProfile>
            {
                [ServerSession!.UserId] = HumanoidCharacterProfile.DefaultWithSpecies(),
            };
            access.ApplyOperationChoices(profiles);
            Assert.That(profiles.Single().Value.JobPriorities[OfficerJob], Is.EqualTo(JobPriority.High));
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(access.CanAccessJob(outsider, OfficerJob), Is.True);
            Assert.That(access.HasOperation, Is.False);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<ClientAccess>().HasOperation, Is.False));
    }

    [Test]
    public async Task CodesGateAssignmentDirectSpawnsAndClientRequirements()
    {
        var map = await Pair.CreateTestMap();
        EntityUid station = default;
        HumanoidCharacterProfile profile = default!;

        void AssertAssigned(string expected)
        {
            var profiles = new Dictionary<NetUserId, HumanoidCharacterProfile> { [ServerSession!.UserId] = profile };
            var assignments = SEntMan.System<StationJobsSystem>().AssignJobs(profiles, new[] { station });
            Assert.That(assignments[ServerSession.UserId].Item1?.Id, Is.EqualTo(expected));
        }

        await Server.WaitAssertion(() =>
        {
            profile = HumanoidCharacterProfile.DefaultWithSpecies()
                .WithJobPriorities(new Dictionary<ProtoId<JobPrototype>, JobPriority>
                {
                    [GovforJob] = JobPriority.Low,
                    [OpforJob] = JobPriority.Medium,
                    [OfficerJob] = JobPriority.High,
                });
            station = CreateStation();
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var spawnPoint = SEntMan.SpawnEntity(null, map.GridCoords);
            var spawn = SEntMan.AddComponent<SpawnPointComponent>(spawnPoint);
            spawn.Job = OfficerJob;
            spawn.SpawnType = SpawnPointType.Job;
            SEntMan.System<GameTicker>().SetGamePreset("Insurgency");
            var console = Server.ResolveDependency<IConsoleHost>();
            console.ExecuteCommand("eventaccess enable");
            console.ExecuteCommand("eventaccess set opfor side-code opfor CMUEventTestRifleman CMUEventTestCommander");
            console.ExecuteCommand("eventaccess set command command-code opfor CMUEventTestCommander");
            AssertAssigned(GovforJob);
            Assert.That(SEntMan.System<GameTicker>().DoSpawn(ServerSession!, profile, station, OfficerJob, true,
                out _, out _, out _), Is.False, "A direct join must not bypass an invitation or leave the lobby.");
            Assert.That(SEntMan.System<GameTicker>().PlayerGameStatuses[ServerSession!.UserId],
                Is.Not.EqualTo(PlayerGameStatus.JoinedGame));
        });

        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var requirements = Client.ResolveDependency<JobRequirementsManager>();
            Assert.That(requirements.IsAllowed(CProtoMan.Index<JobPrototype>(OpforJob), profile, out _), Is.False);
            CEntMan.System<ClientAccess>().OpenCodeWindow();
            CEntMan.System<ClientAccess>().RequestCode("side-code");
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => AssertAssigned(OpforJob));
        await Client.WaitAssertion(() =>
        {
            var requirements = Client.ResolveDependency<JobRequirementsManager>();
            Assert.That(requirements.IsAllowed(CProtoMan.Index<JobPrototype>(OpforJob), profile, out _), Is.True);
            Assert.That(requirements.IsAllowed(CProtoMan.Index<JobPrototype>(OfficerJob), profile, out _), Is.False,
                "The side code does not unlock a separately protected command role.");
        });

        await Task.Delay(2100); // The invitation cooldown uses real time, including while the lobby is paused.
        await Client.WaitPost(() => Client.ResolveDependency<IConsoleHost>().ExecuteCommand("eventcode command-code"));
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => AssertAssigned(OfficerJob));
        await Client.WaitAssertion(() => Assert.That(
            Client.ResolveDependency<JobRequirementsManager>()
                .IsAllowed(CProtoMan.Index<JobPrototype>(OfficerJob), profile, out _), Is.True));

        await Server.WaitAssertion(() =>
        {
            var access = SEntMan.System<CMUEventAccessSystem>();
            access.SetGroup("command", "replacement-code", new() { OfficerJob });
            AssertAssigned(OpforJob);
            access.RemoveGroup("command");
            AssertAssigned(OfficerJob);
            access.SetGroup("command", "replacement-code", new() { OfficerJob });
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<ClientAccess>().IsLocked(OfficerJob), Is.True,
            "Code rotation must revoke the client's earlier unlock as well as server assignment eligibility."));
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<CMUEventAccessSystem>().RemoveGroup("command");
            Assert.That(SEntMan.System<GameTicker>().DoSpawn(ServerSession!, profile, station, OfficerJob, true,
                out _, out _, out _), Is.True,
                "The same station and spawn point must allow the job once its invitation gate is open.");
        });
    }

    [Test]
    public async Task LobbyAndLiveSlotChangesRespectRoundLifecycle()
    {
        await Server.WaitAssertion(() =>
        {
            var slots = SEntMan.System<CMUEventSlotsSystem>();
            var access = SEntMan.System<CMUEventAccessSystem>();
            access.SetEnabled(true);
            access.SetGroup("opfor", "old-code", new() { OpforJob });
            Assert.That(access.TryRedeem(ServerSession!, "old-code", out var message), Is.True, message);
            slots.TryChange("opfor", OpforJob, 9, false, out _);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(access.TryRedeem(ServerSession!, "old-code", out _), Is.False,
                "The next round cannot accept old codes.");

            Server.ResolveDependency<IConsoleHost>().ExecuteCommand("eventaccess enable");
            Server.ResolveDependency<IConsoleHost>().ExecuteCommand("eventslots add opfor CMUEventTestRifleman 3");
            Assert.That(slots.TryChange("opfor", OfficerJob, 0, true, out message), Is.True, message);
            Assert.That(slots.TryChange("govfor", GovforJob, -1, true, out message), Is.True, message);
            Server.CfgMan.SetCVar(CCVars.GameMap, StationMap.Id);
            SEntMan.System<GameTicker>().SetGamePreset((GamePresetPrototype) null!);
        });

        // Exercise the actual lobby -> map setup -> event slots -> job assignment ordering.
        await Server.WaitPost(() => SEntMan.System<GameTicker>().StartRound());
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.InRound));
            var jobs = SEntMan.System<StationJobsSystem>();
            var slots = SEntMan.System<CMUEventSlotsSystem>();
            var station = SEntMan.System<StationSystem>().GetStations()
                .Single(uid => jobs.TryGetJobSlot(uid, OpforJob, out _));

            Assert.That(jobs.GetJobs(station)[OpforJob], Is.EqualTo(5),
                "Only this round's queued addition applies, after the map's two normal slots exist.");
            Assert.That(jobs.GetRoundStartJobs(station)[OpforJob], Is.EqualTo(5), "Ready players must see the additional slots.");
            Assert.That(jobs.GetJobs(station)[OfficerJob], Is.Zero);
            Assert.That(jobs.GetJobs(station)[GovforJob], Is.Null);
            Assert.That(jobs.GetOverflowJobs(station), Does.Contain(new ProtoId<JobPrototype>(GovforJob)));

            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMURoundJobsReadyEvent());
            Assert.That(jobs.GetJobs(station)[OpforJob], Is.EqualTo(5), "A queued change may only apply once.");

            Assert.That(slots.TryChange("opfor", OpforJob, -1, false, out var message), Is.True, message);
            Assert.That(jobs.GetJobs(station)[OpforJob], Is.EqualTo(4), "Live commands must take effect immediately.");
            Assert.That(slots.TryChange("opfor", OpforJob, -100, false, out _), Is.False);
            Assert.That(jobs.GetJobs(station)[OpforJob], Is.EqualTo(4), "A rejected removal must leave capacity intact.");
            Assert.That(slots.TryChange("govfor", GovforJob, 1, true, out message), Is.True, message);
            Assert.That(jobs.GetOverflowJobs(station), Does.Not.Contain(new ProtoId<JobPrototype>(GovforJob)),
                "Making a role finite must remove the old overflow path.");
        });
    }

    [Test]
    public async Task AdminPanelToggleSuspendsGatesAndRejectsChangesAfterDeadminning()
    {
        CMUEventSetupEui panel = default!;
        EntityUid station = default;
        await Server.WaitAssertion(() =>
        {
            station = CreateStation();
            var access = SEntMan.System<CMUEventAccessSystem>();
            access.SetGroup("opfor", "test-code", new() { OpforJob });
            Assert.That(access.CanAccessJob(ServerSession!.UserId, OpforJob), Is.True,
                "Configured codes must not restrict ordinary rounds until event mode is enabled.");
            Assert.That(SEntMan.System<CMUEventSlotsSystem>().TryChange("opfor", OpforJob, 3, false, out _), Is.False);
            panel = new CMUEventSetupEui();
            Server.ResolveDependency<EuiManager>().OpenEui(panel, ServerSession!);
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.Enable));
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.SaveGroup,
                group: "command", code: "officer-code", side: "opfor", roles: [OfficerJob]));
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.AddSlots,
                side: "opfor", roles: [OpforJob], amount: 3));
            Assert.That(SEntMan.System<CMUEventAccessSystem>().CanAccessJob(ServerSession!.UserId, OfficerJob), Is.False);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.System<ClientAccess>().Enabled, Is.True);
            Assert.That(CEntMan.System<ClientAccess>().IsLocked(OfficerJob), Is.True);
        });

        await Server.WaitAssertion(() =>
        {
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.Disable));
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMURoundJobsReadyEvent());
            Assert.That(SEntMan.System<StationJobsSystem>().GetJobs(station)[OpforJob], Is.EqualTo(2),
                "Disabling event mode before setup finishes must stop its queued slot changes.");
            Assert.That(SEntMan.System<CMUEventAccessSystem>().CanAccessJob(ServerSession!.UserId, OfficerJob), Is.True);

            Server.ResolveDependency<IAdminManager>().DeAdmin(ServerSession!);
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.Enable));
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.RemoveGroup, group: "command"));
            Assert.That(SEntMan.System<CMUEventAccessSystem>().Enabled, Is.False);
            Assert.That(SEntMan.System<CMUEventAccessSystem>().GroupNames, Does.Contain("command"),
                "A stale admin window must not mutate settings after permission loss.");
            Assert.That(((CMUEventSetupState) panel.GetNewState()).Groups, Is.Empty);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.System<ClientAccess>().Enabled, Is.False);
            Assert.That(CEntMan.System<ClientAccess>().IsLocked(OfficerJob), Is.False);
        });
    }
}
