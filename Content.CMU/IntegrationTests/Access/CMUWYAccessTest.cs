using System.Collections.Generic;
using System.Linq;
using Content.Server.Shuttles.Components;
using Content.Shared._RMC14.Doors;
using Content.Shared._RMC14.Evacuation;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Access;

/// <summary>
///     Weyland-Yutani access tiers: each line of work gets its own, and only leaders get the armory.
/// </summary>
[TestFixture]
public sealed class CMUWYAccessTest
{
    private const string General = "AU14AccessCorporateWEYU";
    private const string Executive = "AU14AccessCorporateWEYULiaison";
    private const string Security = "CMUAccessWYSecurity";
    private const string Research = "CMUAccessWYResearch";
    private const string Armory = "CMUAccessWYArmory";

    private static readonly string[] Tiers = { General, Executive, Security, Research, Armory };

    // Job, then the WY tiers it should hold. Anything not listed it must not hold.
    private static readonly object[] Cases =
    {
        new object[] { "CMUJobCorporateExecutive", new[] { General } },
        new object[] { "AU14JobCivilianCorporateLiaison", new[] { General, Executive, Security, Research, Armory } },
        new object[] { "CMUJobCorporateDivisionManager", new[] { General, Executive, Security, Research, Armory } },
        new object[] { "CMUJobCorporateLegalSpecialist", new[] { General, Executive, Security, Research } },
        new object[] { "CMUJobCorporateLeadResearcher", new[] { General, Research } },
        new object[] { "AU14JobCivilianScientist", new[] { General, Research } },
        new object[] { "AU14JobWYGuard", new[] { General, Security, Research } },
        new object[] { "CMUJobWYSecuritySergeant", new[] { General, Security, Research, Armory } },
        new object[] { "CMUJobWYPersonalProtection", new[] { General, Security, Research } },
        new object[] { "CMUJobWYPersonalProtectionCoordinator", new[] { General, Security, Research, Armory } },
        new object[] { "CMUJobWYDirectorateProtectionOfficer", new[] { General, Executive, Security, Research, Armory } },
        new object[] { "AU14JobWYPMCPartyContractor", new[] { General, Security, Research } },
        new object[] { "AU14JobWYPMCPartyLeader", new[] { General, Security, Research, Armory } },
        new object[] { "CMUJobWYCommercialPilot", new[] { General, Executive, Security, Research } },
        new object[] { "AU14JobPARTPilot", new string[0] },
        new object[] { "AU14JobProdigyPartyLeader", new string[0] },
    };

    [TestCaseSource(nameof(Cases))]
    public async Task JobsHoldTheirTier(string job, string[] expected)
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ProtoMan;

        var access = new HashSet<string>(prototypes.Index<JobPrototype>(job).Access.Select(a => a.Id));
        foreach (var group in prototypes.Index<JobPrototype>(job).AccessGroups)
            access.UnionWith(prototypes.Index(group).Tags.Select(t => t.Id));

        Assert.Multiple(() =>
        {
            foreach (var tier in Tiers)
                Assert.That(access.Contains(tier), Is.EqualTo(expected.Contains(tier)), $"{job} {(expected.Contains(tier) ? "lacks" : "has")} {tier}.");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TieredDoorsUseRealAccess()
    {
        await using var pair = await PoolManager.GetServerClient();
        var prototypes = pair.Server.ProtoMan;
        var doors = prototypes.EnumeratePrototypes<EntityPrototype>().Where(p => p.ID.StartsWith("CMUWY") && p.ID.Contains("Airlock") || p.ID.StartsWith("CMUWY") && p.ID.Contains("DoubleDoor")).ToList();
        Assert.That(doors, Has.Count.GreaterThan(100));
        foreach (var tier in new[] { "Executive", "Security", "Research", "Armory" })
            Assert.That(doors.Any(d => d.ID.StartsWith("CMUWY" + tier)), $"No {tier} doors.");
        await pair.CleanReturnAsync();
    }

    // WY access versions are only for ordinary doors: never escape pod or lifeboat airlocks, shuttle
    // docking airlocks, or blast doors, shutters and pod doors, which have jobs of their own.
    [Test]
    public async Task WYDoorsAreOrdinaryDoors()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var factory = server.EntMan.ComponentFactory;
        var wyAccess = new HashSet<string>(Tiers);

        await server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                foreach (var proto in server.ProtoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (proto.Abstract ||
                        !proto.TryGetComponent<DoorComponent>(out _, factory) ||
                        !proto.TryGetComponent<AccessReaderComponent>(out var reader, factory) ||
                        !reader.AccessLists.Any(list => list.Any(tag => wyAccess.Contains(tag.Id))))
                    {
                        continue;
                    }

                    Assert.That(proto.TryGetComponent<RMCPodDoorComponent>(out _, factory), Is.False, $"{proto.ID} is a WY blast door, shutter or pod door.");
                    Assert.That(proto.TryGetComponent<EvacuationDoorComponent>(out _, factory), Is.False, $"{proto.ID} is a WY escape pod or lifeboat airlock.");
                    Assert.That(proto.TryGetComponent<DockingComponent>(out _, factory), Is.False, $"{proto.ID} is a WY shuttle docking airlock.");
                }
            });
        });
        await pair.CleanReturnAsync();
    }

    // Every WY access level offers the same door styles, so a good-looking door isn't stuck at one
    // tier. A WY door's ID is CMUWY, then its tier (none for the plain WY level), then the door it's
    // a version of, so map-specific WY doors defined elsewhere are held to this too.
    [Test]
    public async Task EveryAccessLevelHasEveryDoorStyle()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var factory = server.EntMan.ComponentFactory;
        var levels = new[] { "Executive", "Security", "Research", "Armory" };
        var styles = new Dictionary<string, HashSet<string>> { ["General"] = new() };
        foreach (var level in levels)
            styles[level] = new HashSet<string>();

        foreach (var proto in server.ProtoMan.EnumeratePrototypes<EntityPrototype>())
        {
            if (proto.Abstract || !proto.ID.StartsWith("CMUWY") || !proto.TryGetComponent<DoorComponent>(out _, factory))
                continue;

            var rest = proto.ID["CMUWY".Length..];
            var level = levels.FirstOrDefault(l => rest.StartsWith(l)) ?? "General";
            styles[level].Add(level == "General" ? rest : rest[level.Length..]);
        }

        Assert.That(styles["General"], Is.Not.Empty);
        Assert.Multiple(() =>
        {
            foreach (var level in levels)
            {
                Assert.That(styles[level].Except(styles["General"]), Is.Empty, $"Styles only at {level} access.");
                Assert.That(styles["General"].Except(styles[level]), Is.Empty, $"Styles missing at {level} access.");
            }
        });
        await pair.CleanReturnAsync();
    }

    // Admins in aghost open every WY door, whatever its tier.
    [Test]
    public async Task AdminPdaCardCanConfigureAdvertisedAccess()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var tool = entities.SpawnEntity("CMUAdminAccessConfigurator", map.GridCoords);
            var card = entities.SpawnEntity("CMIDCardHighCommand", map.GridCoords);
            var advertised = entities.GetComponent<AccessOverriderComponent>(tool).AccessLevels;
            var allowed = server.System<AccessReaderSystem>().FindAccessTags(card);
            Assert.That(advertised, Is.Not.Empty);
            Assert.That(advertised.Except(allowed), Is.Empty);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AdminGhostOpensEveryWYDoor()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var doors = server.ProtoMan.EnumeratePrototypes<EntityPrototype>()
            .Where(p => !p.Abstract && p.ID.StartsWith("CMUWY") && p.Components.ContainsKey("AccessReader"))
            .Select(p => p.ID)
            .ToList();
        Assert.That(doors, Is.Not.Empty);

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var reader = server.System<AccessReaderSystem>();
            var ghost = entities.SpawnEntity("AdminObserver", map.GridCoords);
            Assert.Multiple(() =>
            {
                foreach (var id in doors)
                {
                    var door = entities.SpawnEntity(id, map.GridCoords);
                    Assert.That(reader.IsAllowed(ghost, door), $"Admin ghost is refused by {id}.");
                    entities.DeleteEntity(door);
                }
            });
            entities.DeleteEntity(ghost);
        });
        await pair.CleanReturnAsync();
    }

    private const string WYOverwatch = "RMCOverwatchConsoleWeYa";

    // Every WY employee but the office worker can run the corporate Overwatch console.
    [TestCase("CMUJobCorporateExecutive", false)]
    [TestCase("AU14JobCivilianCorporateLiaison", true)]
    [TestCase("AU14JobCivilianScientist", true)]
    [TestCase("CMUJobCorporateLeadResearcher", true)]
    [TestCase("CMUJobCorporateLegalSpecialist", true)]
    [TestCase("AU14JobWYGuard", true)]
    [TestCase("CMUJobWYSecuritySergeant", true)]
    [TestCase("CMUJobWYPersonalProtection", true)]
    [TestCase("CMUJobWYBioTechnician", true)]
    [TestCase("AU14JobPARTPilot", false)]
    public async Task WYOverwatchOpensForWYStaffButNotOfficeWorkers(string job, bool allowed)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var prototypes = server.ProtoMan;

        var access = new HashSet<ProtoId<AccessLevelPrototype>>(prototypes.Index<JobPrototype>(job).Access);
        foreach (var group in prototypes.Index<JobPrototype>(job).AccessGroups)
            access.UnionWith(prototypes.Index(group).Tags);

        Assert.That(prototypes.Index(WYOverwatch).TryGetComponent<AccessReaderComponent>(out var reader, server.ResolveDependency<IComponentFactory>()));
        Assert.That(server.System<AccessReaderSystem>().AreAccessTagsAllowed(access, reader!), Is.EqualTo(allowed));
        await pair.CleanReturnAsync();
    }

    // Admin ghosts get in as well.
    [Test]
    public async Task WYOverwatchAdmitsAdminGhosts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var console = entities.SpawnEntity(WYOverwatch, map.GridCoords);
            var ghost = entities.SpawnEntity("AdminObserver", map.GridCoords);
            Assert.That(server.System<AccessReaderSystem>().IsAllowed(ghost, console));
            entities.DeleteEntity(console);
            entities.DeleteEntity(ghost);
        });
        await pair.CleanReturnAsync();
    }

    // The console still needs Overwatch training, so the WY roles it opens for carry it.
    [TestCase("AU14JobCivilianScientist")]
    [TestCase("CMUJobCorporateLeadResearcher")]
    [TestCase("CMUJobCorporateLegalSpecialist")]
    [TestCase("CMUJobCorporateLegalSupervisor")]
    [TestCase("AU14JobWYGuard")]
    [TestCase("CMUJobWYSecuritySergeant")]
    [TestCase("CMUJobWYPersonalProtection")]
    [TestCase("CMUJobWYRiotGrenadier")]
    [TestCase("CMUJobWYBioTechnician")]
    [TestCase("CMUJobWYIAAuditor")]
    [TestCase("CMUJobWYRecoveryOperator")]
    [TestCase("CMUJobWYDirectorateProtectionOfficer")]
    [TestCase("CMUJobWeYuGoon")]
    [TestCase("AU14JobWYPMCPartyContractor")]
    [TestCase("AU14JobWYPMCPartyEngineer")]
    public async Task WYStaffHaveOverwatchTraining(string job)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var factory = server.ResolveDependency<IComponentFactory>();
        var proto = server.ProtoMan.Index<JobPrototype>(job);

        Assert.That(proto.RoundComponents.TryGetValue("Skills", out var entry), $"{job} has no skills.");
        var comp = (SkillsComponent) entry!.Component;
        var skills = comp.Skills;
        if (comp.Preset is { } preset)
        {
            Assert.That(server.ProtoMan.Index(preset.Id).TryGetComponent<SkillPresetComponent>(out var presetComp, factory));
            skills = presetComp!.Skills;
        }

        Assert.That(skills.GetValueOrDefault("RMCSkillOverwatch"), Is.GreaterThanOrEqualTo(1), $"{job} lacks Overwatch training.");
        await pair.CleanReturnAsync();
    }

    // Admins can hand out every WY tier with the CMU admin access configurator.
    [Test]
    public async Task AdminConfiguratorGrantsEveryWYTier()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        Assert.That(server.ProtoMan.Index("CMUAdminAccessConfigurator")
            .TryGetComponent<AccessOverriderComponent>(out var overrider, server.ResolveDependency<IComponentFactory>()));
        var levels = overrider!.AccessLevels.Select(l => l.Id).ToHashSet();
        foreach (var tier in Tiers)
            Assert.That(levels, Does.Contain(tier));
        await pair.CleanReturnAsync();
    }
}
