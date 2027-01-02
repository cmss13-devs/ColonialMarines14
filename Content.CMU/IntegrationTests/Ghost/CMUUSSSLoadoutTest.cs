using Content.IntegrationTests.CMU14.Chat;
using Content.IntegrationTests.Fixtures;
using Content.Server.Chat.Systems;
using Content.Server.Humanoid.Systems;
using Content.Server.Radio.EntitySystems;
using Content.Server.Station.Systems;
using Content.Shared._RMC14.Marines;
using Content.Shared.Access.Components;
using Content.Shared.Body;
using Content.Shared.Chat;
using Content.Shared.CMU14.Radio;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Robust.Client.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.CMU14.Ghost;

[TestFixture]
public sealed class CMUUSSSLoadoutTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true, Connected = true };

    [Test]
    public async Task CombatLoadoutsWithMatchingCredentialsAndIcon()
    {
        var map = await Pair.CreateTestMap();
        var uniforms = new Dictionary<NetEntity, (string Role, int Count)>();
        await Server.WaitAssertion(() =>
        {
            var inventory = Server.System<InventorySystem>();
            var containers = Server.System<SharedContainerSystem>();
            string Prototype(EntityUid item) => SEntMan.GetComponent<MetaDataComponent>(item).EntityPrototype!.ID;
            var random = Server.System<RandomHumanoidSystem>();
            var marines = Server.System<SharedMarineSystem>();
            var spawning = Server.System<StationSpawningSystem>();
            var selected = new HumanoidCharacterProfile().WithSex(Sex.Female).WithGender(Gender.Female);
            selected.Appearance.SkinColor = Color.FromHex("#754F34");
            selected.Appearance.Markings["Head"] = new()
            {
                [HumanoidVisualLayers.Hair] = [new("RMCHumanHairLong", 1)],
                [HumanoidVisualLayers.FacialHair] = [new("CMUHumanFacialHairFullEnglish", 1)],
            };
            foreach (var role in new[] { "Agent", "Advance", "CATLead", "Officer", "Patrol", "CAT" })
            {
                var job = SProtoMan.Index<JobPrototype>("CMUUSSS" + role);
                Assert.That(job.IsCM && job.Hidden && !job.SetPreference, Is.True, role);
                var gear = SProtoMan.Index<StartingGearPrototype>(job.StartingGear!.Value);
                var cat = role is "CATLead" or "CAT";
                var smg = role is "Advance" or "Patrol";
                if (cat)
                {
                    Assert.That(gear.Equipment["jumpsuit"].Id, Is.EqualTo("CMUUSSSCombat"));
                    Assert.That(gear.Equipment["outerClothing"].Id, Is.EqualTo("CMUUSSSAssault"));
                }
                Assert.That(gear.Inhand, Is.Empty);
                var ghost = random.SpawnRandomHumanoid("CMUUSSSGhost" + role, map.GridCoords, role);
                var player = spawning.SpawnPlayerMob(map.GridCoords, job.ID, selected, station: null);
                marines.MakeMarine(player, null, hideIcon: true);
                if (role == "Agent")
                    Server.PlayerMan.SetAttachedEntity(ServerSession!, player);

                foreach (var mob in new[] { ghost, player })
                {
                    var customLayers = gear.Equipment.Values.Count(p => p.Id.StartsWith("CMUUSSS", StringComparison.Ordinal));
                    uniforms.Add(SEntMan.GetNetEntity(mob), (role, customLayers));
                    CheckBody(Server.System<SharedVisualBodySystem>(), mob, SEntMan.GetComponent<HumanoidProfileComponent>(mob));
                    EntityUid Worn(string slot)
                    {
                        Assert.That(inventory.TryGetSlotEntity(mob, slot, out var uid), Is.True, $"{role}: {slot}");
                        return uid!.Value;
                    }

                    Worn("shoes");
                    Assert.That(inventory.TryGetSlotEntity(mob, "eyes", out _), Is.False, role);
                    foreach (var (slot, proto) in gear.Equipment)
                    {
                        var item = Worn(slot);
                        Assert.That(Prototype(item), Is.EqualTo(proto.Id), $"{role}: {slot}");
                    }

                    IReadOnlyList<EntityUid> Stored(string slot) =>
                        SEntMan.GetComponent<StorageComponent>(Worn(slot)).Container.ContainedEntities;
                    foreach (var (slot, contents) in gear.Storage)
                        Assert.That(Stored(slot).Select(Prototype), Is.EquivalentTo(contents.Select(p => p.Id)), $"{role}: {slot}");
                    Assert.That(Stored("pocket1").Select(Prototype), Does.Contain("CMGauze10"), role);
                    var pistol = Stored("belt").Single(e => Prototype(e) == "CMWeaponPistolM1984");
                    string Magazine(EntityUid gun) => Prototype(containers.GetContainer(gun, "gun_magazine").ContainedEntities.Single());
                    Assert.That(Magazine(pistol), Is.EqualTo("CMMagazinePistolM1984"), role);
                    Assert.That(Stored("belt").Count(e => Prototype(e) == Magazine(pistol)), Is.EqualTo(2), role);
                    if (cat || smg)
                    {
                        var magazine = Magazine(Worn("suitstorage"));
                        Assert.That(Stored("pocket2").Select(Prototype), Is.EquivalentTo(Enumerable.Repeat(magazine, cat ? 4 : 3)), role);
                    }
                    const string channel = CMUUSSSRadioComponent.Channel;
                    Assert.That(SEntMan.HasComponent<CMUUSSSRadioComponent>(mob), Is.True, role);
                    Assert.That(SEntMan.HasComponent<IntrinsicRadioReceiverComponent>(mob), Is.True, role);
                    Assert.That(SEntMan.GetComponent<ActiveRadioComponent>(mob).Channels.Contains(channel), Is.True, role);
                    Assert.That(SEntMan.GetComponent<IntrinsicRadioTransmitterComponent>(mob).Channels.Contains(channel), Is.True, role);
                    Assert.That(SEntMan.GetComponent<EncryptionKeyHolderComponent>(Worn("ears")).Channels.Contains(channel), Is.False, role);
                    Assert.That(Server.System<SharedHandsSystem>().EnumerateHeld(mob), Is.Empty);
                    var card = SEntMan.GetComponent<IdCardComponent>(Worn("id"));
                    Assert.That(card.FullName, Is.Not.Empty);
                    Assert.That(card.FullName, Is.EqualTo(SEntMan.GetComponent<MetaDataComponent>(mob).EntityName));
                    Assert.That(card.JobIcon.Id, Is.EqualTo("CMUUSSSIcon" + role));
                    Assert.That(SEntMan.HasComponent<ShowMarineIconsComponent>(mob), Is.True);
                    var icon = marines.GetMarineIcon(mob).Icon as SpriteSpecifier.Rsi;
                    Assert.That(icon?.RsiState, Is.EqualTo(role.ToLowerInvariant()), role);
                }
            }

            Assert.That(selected.Sex, Is.EqualTo(Sex.Female));
            Assert.That(selected.Appearance.SkinColor, Is.EqualTo(Color.FromHex("#754F34")));
            Assert.That(selected.Appearance.Markings["Head"][HumanoidVisualLayers.Hair], Has.Count.EqualTo(1));
            var control = spawning.SpawnPlayerMob(map.GridCoords, null, selected, station: null);
            Assert.That(SEntMan.GetComponent<HumanoidProfileComponent>(control).Sex, Is.EqualTo(Sex.Female));
        });

        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            Client.System<AppearanceSystem>().FrameUpdate(0);
            foreach (var (net, (role, count)) in uniforms)
            {
                var mob = CEntMan.GetEntity(net);
                CheckBody(Client.System<SharedVisualBodySystem>(), mob, CEntMan.GetComponent<HumanoidProfileComponent>(mob));
                var sprite = CEntMan.GetComponent<SpriteComponent>(mob);
                var states = sprite.AllLayers.Cast<SpriteComponent.Layer>()
                    .Where(layer => layer.Visible && layer.ActualRsi?.Path.ToString().Contains("CMU14/USSS/") == true)
                    .Select(layer => layer.State.Name).ToArray();
                Assert.That(states, Has.Length.EqualTo(count), $"{role}: {string.Join(", ", states)}");
                var icon = Client.System<SharedMarineSystem>().GetMarineIcon(mob).Icon as SpriteSpecifier.Rsi;
                Assert.That(icon?.RsiState, Is.EqualTo(role.ToLowerInvariant()), role);
            }
        });
    }

    [Test]
    public async Task PrivateRadioAcrossMapsWithoutHeadsets()
    {
        var local = await Pair.CreateTestMap();
        var remote = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            _ = Server.System<CMURadioEmoteProbeSystem>();
            var chat = Server.System<ChatSystem>();
            var inventory = Server.System<InventorySystem>();
            var channel = SProtoMan.Index<RadioChannelPrototype>(CMUUSSSRadioComponent.Channel);
            Assert.That(channel.LongRange && !channel.Tower && !channel.AnchorGated, Is.True);
            var agent = Server.System<StationSpawningSystem>().SpawnPlayerMob(local.GridCoords,
                "CMUUSSSAgent", new HumanoidCharacterProfile(), station: null);
            var cat = Server.System<RandomHumanoidSystem>().SpawnRandomHumanoid("CMUUSSSGhostCAT", remote.GridCoords, "CAT");
            var outsider = SEntMan.SpawnEntity("CMMobHuman", local.GridCoords);
            var agentProbe = SEntMan.EnsureComponent<CMURadioEmoteProbeComponent>(agent);
            var catProbe = SEntMan.EnsureComponent<CMURadioEmoteProbeComponent>(cat);
            var outsiderProbe = SEntMan.EnsureComponent<CMURadioEmoteProbeComponent>(outsider);
            SEntMan.EnsureComponent<ActiveRadioComponent>(outsider).ReceiveAllChannels = true;
            SEntMan.EnsureComponent<IntrinsicRadioReceiverComponent>(outsider);
            void Speak(EntityUid speaker, string text) => chat.TrySendInGameICMessage(speaker,
                ":= " + text, InGameICChatType.Speak, ChatTransmitRange.Normal);
            Speak(agent, "Radio check");
            Assert.That(catProbe.Wrapped.Single(), Does.Contain("Radio check"));
            Assert.That(inventory.TryGetSlotEntity(agent, "ears", out var headset), Is.True);
            Assert.That(inventory.TryUnequip(agent, "ears"), Is.True);
            Assert.That(inventory.TryUnequip(cat, "ears"), Is.True);
            Assert.That(inventory.TryEquip(outsider, headset!.Value, "ears", force: true), Is.True);
            foreach (var coords in new[] { local.GridCoords, remote.GridCoords })
            {
                var jammer = SEntMan.SpawnEntity("AU14RadioJammer", coords);
                SEntMan.EnsureComponent<ActiveRadioJammerComponent>(jammer);
            }

            agentProbe.Wrapped.Clear();
            catProbe.Wrapped.Clear();
            Speak(cat, "CAT ready");
            Assert.That(agentProbe.Wrapped.Single(), Does.Contain("CAT ready"));
            Speak(agent, "Copy");
            Assert.That(catProbe.Wrapped.Last(), Does.Contain("Copy"));
            Assert.That(outsiderProbe.Wrapped, Is.Empty);

            agentProbe.Wrapped.Clear();
            catProbe.Wrapped.Clear();
            Speak(outsider, "Wrong role");
            Server.System<RadioSystem>().SendRadioMessage(outsider, "Wrong transmitter", channel, headset.Value);
            Assert.That(agentProbe.Wrapped, Is.Empty);
            Assert.That(catProbe.Wrapped, Is.Empty);
        });
    }

    private static void CheckBody(SharedVisualBodySystem bodies, EntityUid mob, HumanoidProfileComponent profile)
    {
        Assert.That(profile.Species.Id, Is.EqualTo("Human"));
        Assert.That(profile.Sex, Is.EqualTo(Sex.Male));
        Assert.That(profile.Gender, Is.EqualTo(Gender.Male));
        Assert.That(profile.Voice.Id, Is.EqualTo("RMCMaleHuman"));
        Assert.That(bodies.TryGatherMarkingsData(mob, null, out var parts, out _, out var markings), Is.True);
        Assert.That(parts!.ContainsKey("Head"), Is.True);
        foreach (var part in parts.Values)
        {
            Assert.That(part.Sex, Is.EqualTo(Sex.Male));
            Assert.That(part.SkinColor, Is.EqualTo(Color.FromHex("#FADAC3")));
        }

        foreach (var layers in markings!.Values)
        {
            Assert.That(layers.GetValueOrDefault(HumanoidVisualLayers.Hair), Is.Null.Or.Empty);
            Assert.That(layers.GetValueOrDefault(HumanoidVisualLayers.FacialHair), Is.Null.Or.Empty);
        }
    }
}
