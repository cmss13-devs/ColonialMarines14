using Content.Shared._RMC14.Marines.Squads;
using Content.Shared._RMC14.Roles;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Roles;
using Content.Shared.Station;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Squads;

/// <summary>
///     The squad's name goes in front of a job title on the ID card, but not twice: a WY Security
///     Officer in the Security squad is a "Security Officer", not a "Security Security Officer".
/// </summary>
[TestFixture]
[TestOf(typeof(SquadSystem))]
public sealed class CMUSquadTitleTest
{
    [TestCase("AU14JobWYGuard", "CMUSquadWYSecurity")]
    [TestCase("CMUJobCorporateExecutive", "CMUSquadWYCorporate")]
    public async Task SquadNameIsNotRepeatedInTheTitle(string jobId, string squadId)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var squads = server.System<SquadSystem>();
            var job = server.ProtoMan.Index<JobPrototype>(jobId);

            var mob = entities.SpawnEntity("CMMobHuman", map.GridCoords);
            server.System<SharedStationSpawningSystem>().EquipStartingGear(mob, server.ProtoMan.Index<StartingGearPrototype>(job.StartingGear!));
            // Spawning into a job records it on the body.
            entities.EnsureComponent<OriginalRoleComponent>(mob).Job = jobId;
            Assert.That(squads.TryEnsureSquad(squadId, out var squad), Is.True);
            squads.AssignSquad(mob, (squad.Owner, squad.Comp), jobId);

            Assert.That(server.System<SharedIdCardSystem>().TryFindIdCard(mob, out var card), Is.True);
            var title = card.Comp.LocalizedJobTitle ?? string.Empty;
            var squadName = entities.GetComponent<MetaDataComponent>(squad).EntityName;
            Assert.That(title, Does.Contain(job.LocalizedName));
            Assert.That(title, Does.Not.StartWith($"{squadName} {squadName} "), $"The squad name is repeated in \"{title}\".");

            entities.DeleteEntity(mob);
        });
        await pair.CleanReturnAsync();
    }
}
