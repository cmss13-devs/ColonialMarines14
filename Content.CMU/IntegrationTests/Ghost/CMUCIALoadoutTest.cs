using Content.Server.CMU14.CIA;
using Content.Shared._RMC14.Synth;
using Content.Shared.Bed.Sleep;
using Content.Shared.Projectiles;
using Robust.Shared.Physics.Components;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.CMU14.Chat;
using Content.Server.Chat.Systems;
using Content.Shared.Chat;
using Content.Shared.Actions.Components;
using Content.Shared._RMC14.Radio;
using Content.Shared._RMC14.Webbing;
using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Server.Humanoid.Systems;
using Content.Server.Station.Systems;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared._RMC14.NightVision;
using Content.Shared._RMC14.Power;
using Content.Shared.Chemistry.Components;
using Content.Shared.Verbs;
using Content.Shared._RMC14.Weapons.Ranged.Whitelist;
using Content.Shared.CMU14.CIA;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Radio.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Paper;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Client.GameObjects;

namespace Content.IntegrationTests.CMU14.Ghost;

[TestFixture]
public sealed class CMUCIALoadoutTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true, Connected = true };

    [TestCase("Member")]
    [TestCase("Officer")]
    public async Task ExistingIntelligenceRolesKeepTheirEquipment(string rank)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var job = SProtoMan.Index<JobPrototype>("CMUJobIntelCIASAD" + rank);
            Assert.That(job.StartingGear?.Id, Is.EqualTo("CMUGearIntelCIASAD" + rank));
            var gear = SProtoMan.Index<StartingGearPrototype>(job.StartingGear!.Value);
            var inventory = Server.System<InventorySystem>();
            var mob = Server.System<StationSpawningSystem>().SpawnPlayerMob(
                map.GridCoords, job.ID, new HumanoidCharacterProfile(), station: null);
            foreach (var (slot, expected) in gear.Equipment)
            {
                Assert.That(inventory.TryGetSlotEntity(mob, slot, out var item), Is.True, slot);
                Assert.That(SComp<MetaDataComponent>(item!.Value).EntityPrototype!.ID, Is.EqualTo(expected.Id), slot);
                Assert.That(expected.Id.StartsWith("CMUCIA", StringComparison.Ordinal), Is.False, slot);
            }
            var credentials = SSpawnAtPosition("CMUIDCardIntelCIASAD" + rank, map.GridCoords);
            Assert.That(SComp<Content.Server.Access.Components.PresetIdCardComponent>(credentials).JobName?.Id, Is.EqualTo(job.ID));
        });
    }

    [Test]
    public async Task DartInducesTemporarySleep()
    {
        var map = await Pair.CreateTestMap();
        EntityUid patient = default;
        EntityUid sleeper = default;
        float seconds = 0;
        await Server.WaitAssertion(() =>
        {
            var projectiles = Server.System<SharedProjectileSystem>();
            var sleep = Server.System<SleepingSystem>();
            var shooter = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            void Hit(EntityUid target)
            {
                var dart = SSpawnAtPosition("CMUCIADart", map.GridCoords);
                seconds = (float) SComp<CMUCIATranquilizerComponent>(dart).Duration.TotalSeconds;
                var projectile = SComp<ProjectileComponent>(dart);
                projectiles.SetShooter(dart, projectile, shooter);
                projectiles.ProjectileCollide((dart, projectile, SComp<PhysicsComponent>(dart)), target);
            }

            patient = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            Hit(patient);
            Assert.That(SEntMan.HasComponent<SleepingComponent>(patient), Is.True);
            Assert.That(sleep.TryWaking(patient), Is.False);
            sleeper = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            Assert.That(sleep.TrySleeping(sleeper), Is.True);
            Hit(sleeper);
            var synth = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            SEntMan.EnsureComponent<SynthComponent>(synth);
            Hit(synth);
            Assert.That(SEntMan.HasComponent<SleepingComponent>(synth), Is.False);
        });
        await Pair.RunSeconds(seconds + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<SleepingComponent>(patient), Is.False);
            Assert.That(SEntMan.HasComponent<SleepingComponent>(sleeper), Is.True);
        });
    }

    [Test]
    public async Task KitsAndEquipment()
    {
        var map = await Pair.CreateTestMap();
        var exchangeMap = await Pair.CreateTestMap();
        var clothMap = await Pair.CreateTestMap();
        EntityUid cloth = default;
        EntityUid subject = default;
        EntityUid removedGoggles = default;
        var webbing = new Dictionary<EntityUid, (string Id, int Count)>();
        NetEntity wearer = default;
        NetEntity terminal = default;
        NetEntity covertTerminal = default;
        EntityUid goggles = default;
        EntityUid exchangeUser = default;
        EntityUid originalMag = default;
        var failures = new List<string>();
        await Server.WaitAssertion(() =>
        {
            var inventory = Server.System<InventorySystem>();
            var random = Server.System<RandomHumanoidSystem>();
            var skills = Server.System<SkillsSystem>();
            var spawning = Server.System<StationSpawningSystem>();
            var containers = Server.System<SharedContainerSystem>();
            var hands = Server.System<SharedHandsSystem>();
            var guns = Server.System<SharedGunSystem>();
            var toggle = Server.System<ItemToggleSystem>();
            var ui = Server.System<SharedUserInterfaceSystem>();
            EntityUid Spawn(string id) => SEntMan.SpawnAtPosition(id, map.GridCoords);
            string Id(EntityUid item) => SEntMan.GetComponent<MetaDataComponent>(item).EntityPrototype!.ID;
            EntityUid Worn(EntityUid mob, string slot)
            {
                Assert.That(inventory.TryGetSlotEntity(mob, slot, out var uid), Is.True, slot);
                return uid!.Value;
            }
            IReadOnlyList<EntityUid> Stored(EntityUid holder) => SEntMan.GetComponent<StorageComponent>(holder).Container.ContainedEntities;
            var bug = Spawn("CMUCIABug");
            _ = Server.System<CMURadioEmoteProbeSystem>();
            var chat = Server.System<ChatSystem>();
            var recorder = SComp<CMUCIABugComponent>(bug);
            var received = SEntMan.EnsureComponent<CMURadioEmoteProbeComponent>(WornReceiver());
            EntityUid WornReceiver()
            {
                var intel = random.SpawnRandomHumanoid("CMUCIAGhostSADMember", exchangeMap.GridCoords.Offset(new Vector2(7, 7)), "Listener");
                return Worn(intel, "ears");
            }
            var inspectors = new List<(EntityUid Mob, string Pin)>();
            foreach (var id in SProtoMan.EnumeratePrototypes<Robust.Shared.Prototypes.EntityPrototype>())
            {
                if (!id.ID.StartsWith("CMUCIA", StringComparison.Ordinal) || id.Abstract ||
                    !(id.ID.EndsWith("Hat") || id.ID.EndsWith("Suit") || id.ID.EndsWith("Coat")))
                    continue;
                // The ghost spawner collects loose items on its tile, including unrelated test fixtures.
                var outfit = SSpawnAtPosition(id.ID, exchangeMap.GridCoords.Offset(new Vector2(-5, -5)));
                if (id.ID is "CMUCIADLSuit" or "CMUCIADCSuit" or "CMUCIAFLSuit")
                {
                    var holster = SComp<WebbingClothingComponent>(outfit).Webbing;
                    if (holster == null || Id(holster.Value) != "RMCWebbingHolsterBlack") failures.Add(id.ID + ": missing holster");
                }
            }
            var access = Server.System<AccessReaderSystem>();
            var agent = random.SpawnRandomHumanoid("CMUCIAGhostLieutenant", clothMap.GridCoords, "Officer");
            subject = SSpawnAtPosition("CMMobHuman", clothMap.GridCoords.Offset(new Vector2(0, -1)));
            cloth = SSpawnAtPosition("CMUCIACloth", clothMap.GridCoords);
            var transform = Server.System<SharedTransformSystem>();
            transform.SetWorldRotation(agent, Angle.Zero);
            transform.SetWorldRotation(subject, Angle.Zero);
            if (!hands.TryPickupAnyHand(agent, cloth)) failures.Add("Cloth pickup");
            SEntMan.EventBus.RaiseLocalEvent(cloth, new AfterInteractEvent(agent, cloth, subject, clothMap.GridCoords, true));
            if (!SEntMan.HasComponent<CMUCIARestrainedComponent>(subject) || Server.System<ActionBlockerSystem>().CanSpeak(subject))
                failures.Add("Cloth failed to restrain target");
            var ordinary = new Dictionary<string, int>
            {
                ["Cqc"] = 5, ["MeleeWeapons"] = 2, ["Firearms"] = 3, ["SpecialistWeapons"] = 0,
                ["Endurance"] = 2, ["Engineer"] = 2, ["Construction"] = 2, ["Leadership"] = 2,
                ["Overwatch"] = 0, ["Medical"] = 2, ["Surgery"] = 0, ["Research"] = 0, ["Antagonist"] = 1,
                ["Pilot"] = 0, ["Navigations"] = 0, ["Police"] = 2, ["PowerLoader"] = 0, ["Vehicles"] = 0,
                ["Jtac"] = 3, ["Execution"] = 0, ["Intel"] = 2, ["Domestics"] = 0, ["Fireman"] = 2, ["SmartGun"] = 0,
            };
            var advanced = new Dictionary<string, int>(ordinary)
            {
                ["SpecialistWeapons"] = 9, ["Endurance"] = 4, ["Leadership"] = 3, ["Overwatch"] = 1, ["Medical"] = 4, ["SmartGun"] = 1,
            };
            foreach (var role in new[] { "Civilian", "Lieutenant", "Captain", "CLFEngineer", "UPPSoldier", "UPPOfficer", "Administrator", "Commissioner", "Security", "SADOfficer", "SADMember", "SADMemberUrban", "SADMemberDesert" })
            {
                var ghost = random.SpawnRandomHumanoid("CMUCIAGhost" + role, map.GridCoords, role);
                var senior = role is "Captain" or "UPPOfficer" or "Commissioner" or "SADOfficer";
                foreach (var (skill, expected) in senior ? advanced : ordinary)
                {
                    var actual = skills.GetSkill(ghost, "RMCSkill" + skill);
                    if (actual != expected) failures.Add($"{role}: {skill} = {actual} instead of {expected}");
                }
                if (SEntMan.HasComponent<DemoSpecWhitelistComponent>(ghost) != senior ||
                    SEntMan.HasComponent<GrenadeSpecWhitelistComponent>(ghost) != senior ||
                    SEntMan.HasComponent<PyroWhitelistComponent>(ghost) != senior ||
                    SEntMan.HasComponent<SniperWhitelistComponent>(ghost) != senior ||
                    SEntMan.HasComponent<ScoutWhitelistComponent>(ghost) != senior)
                    failures.Add(role + ": wrong specialist permissions");
                if (!access.IsAllowed(ghost, bug)) failures.Add(role + ": no intelligence access");
                foreach (var slot in new[] { "jumpsuit", "outerClothing", "ears", "shoes", "id", "back", "belt" })
                {
                    if (!inventory.TryGetSlotEntity(ghost, slot, out _))
                        failures.Add($"{role}: missing {slot}");
                }
                var badge = Worn(ghost, "id");
                var card = SComp<IdCardComponent>(badge);
                var expectedIcon = role switch
                {
                    "Civilian" => "AU14JobIconColonyColonist",
                    "CLFEngineer" => "RMCJobIconCLFEngineer",
                    "UPPSoldier" => "RMCJobIconSPPRifleman",
                    "UPPOfficer" => "RMCJobIconSPPSO",
                    "SADMemberUrban" or "SADMemberDesert" => "CMUJobIconCIASADMember",
                    _ => "CMUJobIconCIA" + role,
                };
                if (card.JobIcon.Id != expectedIcon) failures.Add($"{role}: icon {card.JobIcon.Id}, expected {expectedIcon}");
                if (role is "Civilian" or "CLFEngineer" or "UPPSoldier" or "UPPOfficer")
                {
                    var display = SComp<MetaDataComponent>(badge).EntityName + " " + card.LocalizedJobTitle;
                    if (string.IsNullOrWhiteSpace(card.LocalizedJobTitle) || display.Contains("CIA") || display.Contains("undercover", StringComparison.OrdinalIgnoreCase))
                        failures.Add(role + ": " + display);
                }
                if (role is "Lieutenant" or "Captain")
                {
                    Assert.That(card.LocalizedJobTitle, Is.EqualTo("CIA Liaison Officer"), role);
                    Assert.That(SComp<MetaDataComponent>(badge).EntityName, Is.EqualTo($"{card.FullName} ({card.LocalizedJobTitle})"), role);
                    var prefix = role == "Captain" ? "CMUCIABC" : "CMUCIABL";
                    if (Id(Worn(ghost, "head")) != prefix + "Hat" || Id(Worn(ghost, "outerClothing")) != prefix + "Coat" || Id(Worn(ghost,"jumpsuit")) != "CMUCIADarkSuit")
                        failures.Add(role + ": not wearing B");
                    inspectors.Add((ghost, role == "Captain" ? "AU14ChevronCaptain" : "AU14ChevronFirstLT"));
                }
                if (role is "UPPSoldier" or "UPPOfficer")
                    inspectors.Add((ghost, role == "UPPSoldier" ? "AU14ChevronUPPNIPrivate" : "AU14ChevronUPPNISeniorLieutenant"));
                if (role is "Civilian" or "Commissioner" or "Administrator")
                    webbing.Add(Worn(ghost, "jumpsuit"), ("AU14WeaponPistolM48A4Tactical", 1));
                if (role == "Security")
                    webbing.Add(Worn(ghost, "jumpsuit"), ("CMUMagazineRifleM16AP", 3));
                if (role == "UPPOfficer")
                    webbing.Add(Worn(ghost, "jumpsuit"), ("RMCMagazineRifleType71AP", 3));
                if (string.IsNullOrEmpty(SEntMan.GetComponent<IdCardComponent>(badge).FullName))
                    failures.Add(role + ": empty ID");
                if (role is not ("UPPSoldier" or "UPPOfficer" or "CLFEngineer"))
                {
                    var radio = SEntMan.GetComponent<EncryptionKeyHolderComponent>(Worn(ghost, "ears"));
                    if (!radio.Channels.Contains("CMUIntelSection") || !radio.Channels.Contains("MarineCommand"))
                        failures.Add(role + ": radio " + string.Join(",", radio.Channels));
                }
                if (role == "Civilian")
                {
                    SEntMan.EventBus.RaiseLocalEvent(bug, new ActivateInWorldEvent(ghost, bug, true));
                    var mic = SEntMan.GetComponent<RadioMicrophoneComponent>(bug);
                    if (!mic.Enabled || mic.ListenRange != 2 || mic.BroadcastChannel.Id != "CMUIntelSection")
                        failures.Add("Wrong microphone state");
                    SEntMan.EventBus.RaiseLocalEvent(bug, new AfterInteractEvent(ghost, bug, Spawn("CMPaper"), map.GridCoords, true));
                    if (SEntMan.GetComponent<CMUCIABugComponent>(bug).Disguise?.Id != "CMPaper") failures.Add("Disguise failed");
                    var plate = containers.GetContainer(Worn(ghost, "jumpsuit"), "rmc_uniform_accessories").ContainedEntities.Single();
                    var durability = SEntMan.GetComponent<CMUCIAPlateComponent>(plate);
                    var bullet = Spawn("RMCBulletPistolNP92");
                    bool Hit(int damage, EntityUid? firer = null)
                    {
                        var ev = new BeforeDamageChangedEvent(new DamageSpecifier { DamageDict = { ["Piercing"] = damage } }, firer, bullet);
                        SEntMan.EventBus.RaiseLocalEvent(ghost, ref ev);
                        return ev.Cancelled;
                    }
                    Assert.That(Hit(20, ghost), Is.True);
                    Assert.That(durability.Durability, Is.EqualTo(94f));
                    Assert.That(Hit(95), Is.True);
                    Assert.That(Hit(10), Is.False);
                    SEntMan.DeleteEntity(bullet);
                    // A crowd of spawners on a single tile would physically push the user and cancel the action.
                    exchangeUser = spawning.SpawnPlayerMob(exchangeMap.GridCoords, null, new HumanoidCharacterProfile(), station: null);
                    var exchangeCase = SSpawnAtPosition("CMUCIACase", exchangeMap.GridCoords);
                    Assert.That(hands.TryPickupAnyHand(exchangeUser, exchangeCase), Is.True);
                    originalMag = SSpawnAtPosition("CMMagazinePistolM1984", exchangeMap.GridCoords);
                    var exchange = new AfterInteractEvent(exchangeUser, exchangeCase, originalMag, exchangeMap.GridCoords, true);
                    SEntMan.EventBus.RaiseLocalEvent(exchangeCase, exchange);
                    Assert.That(exchange.Handled, Is.True);
                }
                if (role is "CLFEngineer" or "UPPSoldier")
                {
                    var line = role == "CLFEngineer" ? "Field signal." : "Second signal.";
                    chat.TrySendInGameICMessage(ghost, line, InGameICChatType.Speak, ChatTransmitRange.Normal);
                    if (!recorder.Transcript.Any(l => l.Contains(line))) failures.Add(role + ": not recorded: " + string.Join("/", recorder.Transcript));
                    if (received.Wrapped.Count(m => m.Contains(line)) != 1) failures.Add(role + ": radio delivery: " + string.Join("/", received.Wrapped));
                }
                if (!role.StartsWith("SAD", StringComparison.Ordinal))
                    continue;
                var member = role.StartsWith("SADMember", StringComparison.Ordinal);
                var gear = SProtoMan.Index<StartingGearPrototype>("CMUCIAGear" + role);
                foreach (var (slot, proto) in gear.Equipment)
                {
                    if (!inventory.TryGetSlotEntity(ghost, slot, out var uid) || Id(uid.Value) != proto.Id)
                        failures.Add($"{role}: expected {proto.Id} in {slot}");
                }
                foreach (var (slot, contents) in gear.Storage)
                {
                    if (!Stored(Worn(ghost, slot)).Select(Id).Order().SequenceEqual(contents.Select(p => p.Id).Order()))
                        failures.Add($"{role}: {slot} contains {string.Join(",", Stored(Worn(ghost, slot)).Select(Id))}");
                }
                if (!member)
                    continue;
                var nvg = Stored(Worn(ghost, "head")).Single();
                Assert.That(toggle.IsActivated(nvg), Is.False);
                Assert.That(toggle.TryActivate((nvg, null), ghost), Is.True);
                var device = SComp<CMUCIABinocularComponent>(nvg);
                if (device.ActionEntity is not { } action || !SComp<ActionComponent>(action).Toggled || device.Wearer != ghost || device.LastCharge <= 0)
                    failures.Add(role + ": missing NVG action");
                var night = SEntMan.GetComponent<NightVisionComponent>(ghost);
                Assert.That(night.Green && night.State == NightVisionState.Full && night.Tint == Color.FromHex("#68F18A"), Is.True);
                var click = new CMUCIAToggleNVGEvent { Performer = ghost };
                SEntMan.EventBus.RaiseLocalEvent(nvg, ref click);
                if (!click.Handled || toggle.IsActivated(nvg)) failures.Add(role + ": NVG button did not turn off");
                Assert.That(SEntMan.GetComponent<NightVisionItemComponent>(nvg).User, Is.Null);
                if (role == "SADMemberDesert")
                {
                    removedGoggles = nvg;
                    Assert.That(toggle.TryActivate(nvg, ghost), Is.True);
                    Assert.That(containers.TryRemoveFromContainer(nvg, force: true), Is.True);
                }
            }
            foreach (var (mob, pin) in inspectors)
            {
                Server.PlayerMan.SetAttachedEntity(ServerSession!, mob);
                var worn = new[] { "jumpsuit", "outerClothing" }.Select(slot => Worn(mob, slot));
                if (worn.SelectMany(item => containers.TryGetContainer(item, "rmc_uniform_accessories", out var slot)
                        ? slot.ContainedEntities : Array.Empty<EntityUid>()).Count(i => Id(i) == pin) != 1)
                    failures.Add(pin + ": ghost takeover missing physical chevron");
            }
            var operatorMob = inspectors.Single(i => i.Pin == "AU14ChevronCaptain").Mob;
            Server.PlayerMan.SetAttachedEntity(ServerSession!, operatorMob);
            var outsider = Spawn("CMMobHuman");
            if (access.IsAllowed(outsider, bug)) failures.Add("Ordinary bystander has intelligence access");
            var before = received.Wrapped.Count;
            var filter = SEntMan.EnsureComponent<RMCRadioFilterComponent>(bug);
            filter.DisabledChannels.Add("CMUIntelSection");
            chat.TrySendInGameICMessage(outsider, "Offline speech.", InGameICChatType.Whisper, ChatTransmitRange.Normal);
            if (received.Wrapped.Count != before || !recorder.Transcript.Any(l => l.Contains("Offline speech."))) failures.Add("Offline recording failed");
            filter.DisabledChannels.Clear();
            var distant = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(3, 0)));
            chat.TrySendInGameICMessage(distant, "Outside.", InGameICChatType.Speak, ChatTransmitRange.Normal);
            if (recorder.Transcript.Any(l => l.Contains("Outside."))) failures.Add("Recorded outside radius");
            void SwitchBug() => SEntMan.EventBus.RaiseLocalEvent(bug, new ActivateInWorldEvent(operatorMob, bug, true));
            SwitchBug();
            // When hands are full the sheets are left at the operator's feet.
            var sheets = SEntMan.EntityQuery<PaperComponent>().Select(p => p.Content).Where(t => t.Contains("Field signal.")).ToArray();
            if (recorder.Transcript.Count != 0 || !sheets.Any(t => t.Contains("Second signal.") && t.Contains("Offline speech.")))
                failures.Add($"Transcript missing: {recorder.Transcript.Count} pending, {string.Join("/", sheets)}");
            recorder.Mode = CMUCIABugMode.Radio;
            SwitchBug();
            chat.TrySendInGameICMessage(outsider, "Only radio.", InGameICChatType.Speak, ChatTransmitRange.Normal);
            SwitchBug();
            if (recorder.Transcript.Count != 0 || received.Wrapped.Count(m => m.Contains("Only radio.")) != 1 ||
                SEntMan.EntityQuery<PaperComponent>().Any(p => p.Content.Contains("Only radio."))) failures.Add("Radio-only mode");
            recorder.Mode = CMUCIABugMode.Record;
            SwitchBug();
            var countBefore = received.Wrapped.Count;
            for (var n = 0; n < 30; n++)
                chat.TrySendInGameICMessage(outsider, $"Local line {n:00} {new string('x', 70)}.", InGameICChatType.Speak, ChatTransmitRange.Normal);
            var lines = recorder.Transcript.ToArray();
            SwitchBug();
            var pages = SEntMan.EntityQuery<PaperComponent>().Select(p => p.Content).Where(t => t.Contains("Local line")).ToArray();
            if (lines.Length != 30 || pages.Length < 2 || lines.Any(line => pages.Count(p => p.Contains(line)) != 1) || received.Wrapped.Count != countBefore)
                failures.Add($"Record-only mode: {lines.Length} lines on {pages.Length} pages; {received.Wrapped.Count - countBefore} transmissions");
            var user = spawning.SpawnPlayerMob(map.GridCoords, "CMUCIASADMember", new HumanoidCharacterProfile(), station: null);
            Assert.That(Id(Worn(user, "head")), Is.EqualTo("CMUCIAHelmet"));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
            wearer = SEntMan.GetNetEntity(user);
            goggles = Stored(Worn(user, "head")).Single();
            Assert.That(toggle.TryActivate(goggles, user), Is.True);
            var briefcase = Stored(Worn(user, "back")).Single(e => Id(e) == "CMUCIACase");
            Assert.That(containers.TryRemoveFromContainer(briefcase, force: true), Is.True);
            Assert.That(hands.TryPickupAnyHand(user, briefcase), Is.True);
            var balance = SEntMan.GetComponent<CMUCIACaseComponent>(briefcase);
            Assert.That(balance.Goods.Count, Is.EqualTo(28));
            Assert.That(balance.Points, Is.EqualTo(200));
            terminal = SEntMan.GetNetEntity(briefcase);
            void Order(string product) => ui.RaiseUiMessage(briefcase, CMUCIACaseUi.Key, new CMUCIAVendMessage(product) { Actor = user });
            Order("CMUCIADartGun");
            Assert.That(balance.Points, Is.EqualTo(200));
            Assert.That(ui.TryOpenUi(briefcase, CMUCIACaseUi.Key, user), Is.True);
            Order("CMUCIACase");
            Assert.That(balance.Points, Is.EqualTo(200));
            Order("CMUCIADartGun");
            Assert.That(balance.Points, Is.EqualTo(175));
            var gun = hands.EnumerateHeld(user).Single(e => Id(e) == "CMUCIADartGun");
            var mag = containers.GetContainer(gun, "gun_magazine").ContainedEntities.Single();
            Assert.That(Id(mag), Is.EqualTo("CMUCIADartMagazine"));
            Assert.That(guns.GetAmmoCapacity(mag), Is.EqualTo(5));
            Assert.That(hands.TryDrop(user, gun), Is.True);
            var other = Spawn("CMUCIACaseCovert");
            var second = SEntMan.GetComponent<CMUCIACaseComponent>(other);
            Assert.That(second.Covert && second.Points == 200 && second.Goods.Count == 28, Is.True);
            var token = Spawn("CMUCIAToken20");
            Assert.That(hands.TryPickupAnyHand(user, token), Is.True);
            second.Points = 295;
            SEntMan.EventBus.RaiseLocalEvent(other, new InteractUsingEvent(user, token, other, map.GridCoords));
            Assert.That(second.Points, Is.EqualTo(300));
            Assert.That(ui.TryOpenUi(other, CMUCIACaseUi.Key, user), Is.True);
            covertTerminal = SEntMan.GetNetEntity(other);
            Assert.That(SEntMan.GetComponent<CMUCIATokenComponent>(token).Points, Is.EqualTo(15));
            var book = SEntMan.GetComponent<PaperComponent>(Spawn("CMUCIABook")).Content;
            Assert.That(book.Split('\n'), Has.Length.EqualTo(11));
            Assert.That(SEntMan.GetComponent<PaperComponent>(Spawn("CMUCIABook")).Content, Is.EqualTo(book));
            var pen = SComp<SolutionComponent>(Spawn("CMUCIAPen")).Solution;
            Assert.That(pen.Volume.Float(), Is.EqualTo(15));
            Assert.That(pen.MaxVolume.Float(), Is.EqualTo(30));
            var writer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var sheet = Spawn("CMUCIACarbon");
            Server.System<PaperSystem>().SetContent(sheet, "CIA-42");
            var verbs = Server.System<SharedVerbSystem>();
            var copy = verbs.GetLocalVerbs(sheet, writer, typeof(AlternativeVerb)).Single(v => v.Text == Loc.GetString("cmu-cia-carbon"));
            verbs.ExecuteVerb(copy, writer, sheet);
            Assert.That(SComp<PaperComponent>(hands.EnumerateHeld(writer).Single()).Content, Is.EqualTo("CIA-42"));
            Assert.That(verbs.GetLocalVerbs(sheet, writer, typeof(AlternativeVerb)).Any(v => v.Text == copy.Text), Is.False);
            var apc = Spawn("CMApc");
            var tuner = Spawn("CMUCIATuner");
            SEntMan.EventBus.RaiseLocalEvent(tuner, new AfterInteractEvent(writer, tuner, apc, map.GridCoords, true));
            Assert.That(SComp<RMCApcComponent>(apc).Locked, Is.True);
            SEntMan.EventBus.RaiseLocalEvent(tuner, new AfterInteractEvent(user, tuner, apc, map.GridCoords, true));
            Assert.That(SComp<RMCApcComponent>(apc).Locked, Is.False);
            foreach (var product in balance.Goods.Keys)
                Spawn(product.Id);

            // Exercise every pool entry directly, including the rarer UPP combinations.
            var checkedKits = 0;
            foreach (var kit in SProtoMan.EnumeratePrototypes<StartingGearPrototype>())
            {
                if (kit.Equipment.Count == 0 || !(kit.ID.StartsWith("CMUCIAGear", StringComparison.Ordinal) ||
                    kit.ID.StartsWith("CMUCIAGearSAD", StringComparison.Ordinal)))
                    continue;
                checkedKits++;
                var dummy = spawning.SpawnPlayerMob(map.GridCoords, null, new HumanoidCharacterProfile(), station: null);
                spawning.EquipStartingGear(dummy, kit);
                foreach (var (slot, item) in kit.Equipment)
                {
                    if (!inventory.TryGetSlotEntity(dummy, slot, out var actual) ||
                        (kit.CmuEquipmentChoices?.ContainsKey(slot) != true && Id(actual.Value) != item.Id))
                        failures.Add($"{kit.ID} missing {item} in {slot}");
                }
                foreach (var (slot, items) in kit.Storage)
                {
                    var container = Worn(dummy, slot);
                    var actual = SEntMan.TryGetComponent<StorageComponent>(container, out var stored)
                        ? stored.Container.ContainedEntities.Select(Id).ToList() : new List<string>();
                    foreach (var item in items)
                    {
                        if (!actual.Remove(item.Id))
                        {
                            failures.Add($"{kit.ID} missing {item} in {slot} ({Id(container)})");
                            break;
                        }
                    }
                }
                if (kit.CmuSpareAmmo is { } ammo)
                {
                    var count = 0;
                    foreach (var slot in new[] { "jumpsuit", "outerClothing", "back" })
                    {
                        if (SEntMan.TryGetComponent<StorageComponent>(Worn(dummy, slot), out var storage))
                            count += storage.Container.ContainedEntities.Count(e => Id(e) == ammo.Id);
                    }
                    if (count is < 2 or > 12) failures.Add($"{kit.ID} only {count} spare {ammo}");
                    if (hands.EnumerateHeld(dummy).Count() != 1) failures.Add($"{kit.ID} missing second item");
                }
                SEntMan.DeleteEntity(dummy);
            }
            Assert.That(checkedKits, Is.EqualTo(136));
        });
        await Pair.RunUntilSynced();
        string[] Layers()
        {
            Client.System<AppearanceSystem>().FrameUpdate(0);
            return CEntMan.GetComponent<SpriteComponent>(CEntMan.GetEntity(wearer)).AllLayers.Cast<SpriteComponent.Layer>()
                .Where(layer => layer.Visible && layer.ActualRsi?.Path.ToString().Contains("CMU14/Clothing/CIA/") == true)
                .Select(layer => layer.State.Name).ToArray();
        }
        await Client.WaitAssertion(() =>
        {
            var states = Layers();
            var ui = Client.System<SharedUserInterfaceSystem>();
            if (!ui.TryGetUiState<CMUCIACaseState>(CEntMan.GetEntity(terminal), CMUCIACaseUi.Key, out var data) ||
                data.Points != 175 || data.Goods.Count != 28)
                failures.Add("Case state did not reach the client");
            if (!ui.TryGetUiState<CMUCIACaseState>(CEntMan.GetEntity(covertTerminal), CMUCIACaseUi.Key, out var covertData) ||
                covertData.Points != 300 || covertData.Goods.Count != 28)
                failures.Add("Covert case state did not reach the client");
            foreach (var net in new[] { terminal, covertTerminal })
                if (!ui.TryGetOpenUi<Content.Client.CMU14.CIA.CMUCIACaseBui>(CEntMan.GetEntity(net), CMUCIACaseUi.Key, out _))
                    failures.Add("Missing client vendor interface for " + net);
            foreach (var state in new[] { "equipped-INNERCLOTHING", "equipped-OUTERCLOTHING", "equipped-HEAD", "equipped-MASK", "equipped-EARS", "helmet-down", "eye-glow" })
                if (!states.Contains(state)) failures.Add("Client missing " + state + ": " + string.Join(", ", states));
        });
        await Server.WaitAssertion(() =>
        {
            var battery = Server.System<SharedBatterySystem>();
            Assert.That(battery.GetCharge(goggles), Is.LessThan(300000f));
            battery.SetCharge(goggles, 0);
        });
        await Pair.RunSeconds(4.5f);
        await Pair.RunUntilSynced();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<ItemToggleSystem>().IsActivated(goggles), Is.False);
            Assert.That(SEntMan.GetComponent<NightVisionItemComponent>(goggles).User, Is.Null);
            Assert.That(SEntMan.GetComponent<NightVisionItemComponent>(removedGoggles).User, Is.Null);
            Assert.That(SComp<CMUCIABinocularComponent>(removedGoggles).Wearer, Is.Null);
            Assert.That(SComp<ActionComponent>(SComp<CMUCIABinocularComponent>(goggles).ActionEntity!.Value).Enabled, Is.False);
            foreach (var (uniform, expected) in webbing)
            {
                var items = SComp<StorageComponent>(uniform).Container.ContainedEntities;
                if (items.Count(e => SComp<MetaDataComponent>(e).EntityPrototype?.ID == expected.Id) != expected.Count)
                    failures.Add($"{uniform} expected {expected.Count} x {expected.Id} after transfer, got " +
                        string.Join(", ", items.Select(e => SComp<MetaDataComponent>(e).EntityPrototype?.ID)));
            }
            if (SEntMan.HasComponent<CMUCIARestrainedComponent>(subject) || SComp<CMUCIAClothComponent>(cloth).Uses != 7)
                failures.Add("Cloth duration or charges");
            if (SEntMan.EntityExists(originalMag) || !Server.System<SharedHandsSystem>().EnumerateHeld(exchangeUser).Any(e =>
                SEntMan.GetComponent<MetaDataComponent>(e).EntityPrototype?.ID == "CMU14MagazinePistolM1984Rubber"))
                failures.Add("Magazine exchange failed");
        });
        await Client.WaitAssertion(() =>
        {
            var states = Layers();
            if (!states.Contains("helmet") || states.Contains("eye-glow") || states.Contains("helmet-down"))
                failures.Add("Battery depleted: " + string.Join(", ", states));
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        });
    }
}
