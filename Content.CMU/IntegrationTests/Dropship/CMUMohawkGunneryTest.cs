using System.Linq;
using Content.Client._RMC14.Dropship.Weapon;
using Robust.Client.UserInterface;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Dropship.AttachmentPoint;
using Content.Shared._RMC14.Dropship.Weapon;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared._RMC14.Rules;
using Content.Shared.Buckle;
using Content.Shared.CMU14.Dropship.MultiDeck;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.IntegrationTests._CMU14.Dropship;

[TestFixture]
public sealed class CMUMohawkGunneryTest
{
    [Test]
    public async Task FlybyCameraRequiresOneTimedBurstPerPick()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, Connected = true });
        var entities = pair.Server.EntMan;
        var key = DropshipTerminalWeaponsUi.Key;
        EntityUid ship = default, mark = default, gunner = default, console = default, gun = default, ammo = default;
        var offset = new Vector2i(4, -3);

        void Send<T>(T message, EntityUid? sender = null) where T : BoundUserInterfaceMessage
        {
            message.Actor = sender ?? gunner;
            message.UiKey = key;
            entities.EventBus.RaiseLocalEvent(console, message);
        }

        void Pick(Vector2i delta) => Send(new CMUMohawkAimMsg(true, entities.GetNetEntity(mark), delta));
        int Rounds() => entities.GetComponent<DropshipAmmoComponent>(ammo).Rounds;
        CMUMohawkAimComponent Pending() => entities.GetComponent<CMUMohawkAimComponent>(console);

        await pair.Server.WaitAssertion(() =>
        {
            var maps = entities.System<SharedMapSystem>();
            maps.CreateMap(out var id);
            Assert.That(entities.System<MapLoaderSystem>().TryLoadGrid(id,
                new ResPath("/Maps/CMU14/Dropships/Mohawk/midway.yml"), out var grid), Is.True);
            ship = grid!.Value.Owner;
        });
        await pair.RunSeconds(1);
        await pair.Server.WaitAssertion(() =>
        {
            var point = entities.QueryEntities<DropshipWeaponPointComponent>().Single(p => p.Comp.FixedWeapon);
            var containers = entities.System<SharedContainerSystem>();
            gun = containers.GetContainer(point.Owner, point.Comp.WeaponContainerSlotId).ContainedEntities.Single();
            ammo = entities.SpawnAttachedTo("CMUMohawkM90Ammo", entities.GetComponent<TransformComponent>(point.Owner).Coordinates);
            Assert.That(containers.Insert(ammo, containers.GetContainer(point.Owner, point.Comp.AmmoContainerSlotId)), Is.True);
            var seat = entities.QueryEntities<MohawkGunnerySeatComponent>().Single().Owner;
            gunner = entities.SpawnAttachedTo("CMMobHuman", entities.GetComponent<TransformComponent>(seat).Coordinates);
            entities.System<SkillsSystem>().SetSkill(gunner, "RMCSkillPilot", 2);
            Assert.That(entities.System<SharedBuckleSystem>().TryBuckle(gunner, null, seat, popup: false), Is.True);
            console = entities.QueryEntities<DropshipTerminalWeaponsComponent>().Single(c => c.Comp.Gunnery).Owner;

            var ground = entities.System<SharedMapSystem>().CreateMap();
            entities.AddComponent<RMCPlanetComponent>(ground);
            mark = entities.SpawnAttachedTo(null, new EntityCoordinates(ground, 20.5f, 20.5f));
            entities.AddComponent<DropshipTargetComponent>(mark);
            entities.AddComponent<DropshipDestinationComponent>(mark);
            var nav = entities.QueryEntities<DropshipNavigationComputerComponent>()
                .Single(c => entities.GetComponent<TransformComponent>(c.Owner).GridUid == ship);
            Assert.That(entities.System<SharedDropshipSystem>().FlyTo((nav.Owner, nav), mark, null,
                startupTime: 0.5f, hyperspaceTime: 30f), Is.True);
        });
        await pair.RunSeconds(1);
        await pair.Server.WaitAssertion(() =>
        {
            pair.Server.PlayerMan.SetAttachedEntity(pair.Player!, gunner);
            var ui = entities.System<SharedUserInterfaceSystem>();
            ui.OpenUi(console, key, gunner);
            Assert.That(ui.IsUiOpen(console, key, gunner), Is.True);
            Send(new DropshipTerminalWeaponsChangeScreenMsg(true, DropshipTerminalWeaponsScreen.StrikeWeapon));
            Send(new DropshipTerminalWeaponsChooseWeaponMsg(true, entities.GetNetEntity(gun)));
            Send(new DropshipTerminalWeaponsTargetsSelectMsg(entities.GetNetEntity(mark)));
            var terminal = entities.GetComponent<DropshipTerminalWeaponsComponent>(console);
            var weapons = entities.System<SharedDropshipWeaponSystem>();
            Assert.That(weapons.IsMohawkSight(terminal, terminal.ScreenOne), Is.True);
            Assert.That(weapons.TryGetTargetEye((console, terminal), mark, out _), Is.True);

            Pick(offset);
            Assert.That(entities.HasComponent<CMUMohawkAimComponent>(console), Is.False, "Transport is not a flyby.");
            entities.AddComponent<DropshipInFlyByComponent>(ship);
            Send(new DropshipTerminalWeaponsFireMsg(true));
            Pick(new Vector2i(6, 0));
            Assert.That(entities.HasComponent<CMUMohawkAimComponent>(console), Is.False);
            Assert.That(Rounds(), Is.EqualTo(400));

            Pick(offset);
            var aim = Pending();
            Assert.That(aim.Point.X, Is.EqualTo(24.5f));
            Assert.That(aim.Point.Y, Is.EqualTo(17.5f));
            Assert.That(aim.WindowStart, Is.GreaterThan(TimeSpan.Zero));
            Assert.That(aim.WindowStart + CMUMohawkAimComponent.Window, Is.LessThan(CMUMohawkAimComponent.Sweep));
            Pick(Vector2i.Zero);
            Send(new CMUMohawkTriggerMsg(aim.Id), mark);
            Send(new CMUMohawkTriggerMsg(aim.Id - 1));
            Assert.That(Pending(), Is.SameAs(aim));
            Assert.That(Rounds(), Is.EqualTo(400));

            // Move the start inside the band deterministically, independent of server tick rate.
            aim.StartedAt -= aim.WindowStart + CMUMohawkAimComponent.Window / 2;
            Send(new CMUMohawkTriggerMsg(aim.Id));
            Send(new CMUMohawkTriggerMsg(aim.Id));
            Pick(offset);
            Assert.That(entities.HasComponent<CMUMohawkAimComponent>(console), Is.False, "Cooldown applies after release.");
            Assert.That(Rounds(), Is.EqualTo(360));
            var shot = entities.QueryEntities<AmmoInFlightComponent>().Single().Comp;
            Assert.That(shot.BulletSpread, Is.EqualTo(2));
            var now = pair.Server.ResolveDependency<IGameTiming>().CurTime;
            Assert.That(shot.MarkerAt + shot.MarkerDuration - now, Is.EqualTo(TimeSpan.FromSeconds(4)));
        });

        await pair.RunSeconds(1.1f);
        await pair.Server.WaitAssertion(() =>
        {
            Pick(offset);
            Send(new CMUMohawkTriggerMsg(Pending().Id));
            Assert.That(Rounds(), Is.EqualTo(320));
            Assert.That(entities.QueryEntities<AmmoInFlightComponent>().Count(f => f.Comp.BulletSpread == 6), Is.EqualTo(1));
        });
        await pair.RunSeconds(1.1f);
        await pair.Server.WaitAssertion(() =>
        {
            Pick(offset);
            var late = Pending();
            late.StartedAt -= late.WindowStart + CMUMohawkAimComponent.Window + TimeSpan.FromMilliseconds(10);
            Send(new CMUMohawkTriggerMsg(late.Id));
            Assert.That(Rounds(), Is.EqualTo(280));
            Assert.That(entities.QueryEntities<AmmoInFlightComponent>().Count(f => f.Comp.BulletSpread == 6), Is.EqualTo(2));
        });
        await pair.RunSeconds(1.1f);
        NetEntity terminalNet = default;
        int burstId = default;
        await pair.Server.WaitAssertion(() =>
        {
            Pick(offset);
            terminalNet = entities.GetNetEntity(console);
            burstId = Pending().Id;
        });
        await pair.RunUntilSynced();
        await pair.Client.WaitAssertion(() =>
        {
            var client = pair.Client.EntMan;
            var uid = client.GetEntity(terminalNet);
            var aim = client.GetComponent<CMUMohawkAimComponent>(uid);
            Assert.That(aim.Id, Is.EqualTo(burstId));
            Assert.That(aim.Point.X, Is.EqualTo(24.5f));
            Assert.That(aim.Point.Y, Is.EqualTo(17.5f));
            var terminal = client.GetComponent<DropshipTerminalWeaponsComponent>(uid);
            var weapons = client.System<SharedDropshipWeaponSystem>();
            Assert.That(weapons.IsMohawkSight(terminal, terminal.ScreenOne), Is.True);
            Assert.That(terminal.Target, Is.Not.Null);
            Assert.That(weapons.TryGetTargetEye((uid, terminal), terminal.Target!.Value, out var eye), Is.True);
            var window = pair.Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children
                .OfType<DropshipWeaponsWindow>().Single();
            var viewport = window.ScreenOne.Viewport;
            Assert.That(viewport.Visible, Is.True);
            Assert.That(viewport.Children.OfType<CMUMohawkSight>().Count(), Is.EqualTo(1));
            Assert.That(viewport.Eye, Is.SameAs(client.GetComponent<EyeComponent>(eye).Eye));
        });
        await pair.RunSeconds(1.8f);
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(entities.HasComponent<CMUMohawkAimComponent>(console), Is.False);
            Assert.That(Rounds(), Is.EqualTo(240), "A timeout fires the committed burst.");
            Assert.That(entities.QueryEntities<AmmoInFlightComponent>().Count(f => f.Comp.BulletSpread == 6), Is.EqualTo(3));
        });
        await pair.RunSeconds(1.1f);
        await pair.Server.WaitAssertion(() =>
        {
            Pick(offset);
            var id = Pending().Id;
            entities.RemoveComponent<DropshipInFlyByComponent>(ship);
            Send(new CMUMohawkTriggerMsg(id));
            Assert.That(Rounds(), Is.EqualTo(240));
            entities.AddComponent<DropshipInFlyByComponent>(ship);
            Pick(offset);
            id = Pending().Id;
            entities.DeleteEntity(mark);
            Send(new CMUMohawkTriggerMsg(id));
            Assert.That(Rounds(), Is.EqualTo(240));
            Assert.That(entities.HasComponent<CMUMohawkAimComponent>(console), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
