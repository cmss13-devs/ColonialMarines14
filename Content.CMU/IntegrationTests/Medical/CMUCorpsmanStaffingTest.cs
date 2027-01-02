using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Medical;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking.Presets;
using Content.Server.Station.Systems;
using Content.Shared.Body.Part;
using Content.Shared.CMU14.Medical.Injuries.Trauma;
using Robust.Shared.Network;

namespace Content.IntegrationTests.CMU14.Medical;

[TestFixture]
public sealed class CMUCorpsmanStaffingTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = """
- type: entity
  id: CMUCorpsmanStaffingTestStation
  components:
  - type: StationJobs
    availableJobs: {}
""";

    [TestCase("DistressSignal", 2)]
    [TestCase("DistressSignal", 0)]
    [TestCase("Insurgency", 2)]
    public async Task CountsUniqueCorpsmenAgainstFrozenRoundStartSlots(string preset, int slots)
    {
        const string medic = "AU14JobGOVFORPlatoonCorpsman";
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var round = Server.System<AuRoundSystem>();
            round.SetPreset(SProtoMan.Index<GamePresetPrototype>(preset));
            var station = SSpawnAtPosition("CMUCorpsmanStaffingTestStation", map.GridCoords);
            var jobs = Server.System<StationJobsSystem>();
            jobs.SetRoundStartJobSlot(station, medic, slots);
            var staffing = Server.System<CMUCorpsmanStaffingSystem>();
            staffing.SnapshotRoundStartSlots();
            jobs.SetRoundStartJobSlot(station, medic, 9);

            var patient = SSpawnAtPosition(null, map.GridCoords);
            var first = SSpawnAtPosition(null, map.GridCoords);
            var second = SSpawnAtPosition(null, map.GridCoords);
            var trauma = Server.System<SharedCMUTraumaSystem>();
            var id = new NetUserId(Guid.NewGuid());
            staffing.RecordSpawn(station, patient, "AU14JobGOVFORSquadRifleman", new NetUserId(Guid.NewGuid()));
            staffing.RecordSpawn(station, first, "AU14JobOPFORPlatoonCorpsman", id);
            Assert.That(trauma.InternalBleedChanceMultiplier(first), Is.EqualTo(1f));

            var active = slots > 0 && preset == "DistressSignal";
            Assert.That(trauma.InternalBleedChanceMultiplier(patient), Is.EqualTo(active ? 0.5f : 1f));
            staffing.RecordSpawn(station, first, medic, id);
            staffing.RecordSpawn(station, first, medic, id);
            SEntMan.DeleteEntity(first);
            Assert.That(trauma.InternalBleedChanceMultiplier(patient), Is.EqualTo(active ? 0.75f : 1f));
            staffing.RecordSpawn(station, second, medic + "RMC", new NetUserId(Guid.NewGuid()));
            SEntMan.DeleteEntity(second);
            Assert.That(trauma.InternalBleedChanceMultiplier(patient), Is.EqualTo(1f));
        });
    }

    [Test]
    public void ReducedChanceKeepsTheSameBoneAndOrganRoll()
    {
        var settings = CMUTraumaContactSettings.Default;
        CMUTraumaContactResult Hit(float factor) =>
            CMUTraumaContactModel.Create(CMUTraumaMechanism.Slash, default, BodyPartType.Torso, 10, true, 0.025f, settings, factor);

        var normal = Hit(1);
        var reduced = Hit(0.5f);
        Assert.That(normal.VascularContact, Is.True);
        Assert.That(reduced.VascularContact, Is.False);
        Assert.That(reduced.OrganContact, Is.EqualTo(normal.OrganContact));
        Assert.That(reduced.BoneContact, Is.EqualTo(normal.BoneContact));
    }
}
