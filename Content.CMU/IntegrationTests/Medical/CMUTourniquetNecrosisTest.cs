using Content.IntegrationTests.Fixtures;
using Content.Shared.Body.Part;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.CMU14.Medical.Injuries.Wounds;
using Content.Shared.CMU14.Medical.Treatment.Surgery.Traits;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Medical;

[TestFixture]
[TestOf(typeof(SharedCMUTourniquetSystem))]
public sealed class CMUTourniquetNecrosisTest : GameTest
{
    [Test]
    public async Task NecrosisRotsTheLimbAndCannotBeResetByRetying()
    {
        var map = await Pair.CreateTestMap();
        var cfg = Server.ResolveDependency<IConfigurationManager>();
        var necrosis = cfg.GetCVar(CMUMedicalCCVars.TourniquetNecrosisMinutes);
        var permanent = cfg.GetCVar(CMUMedicalCCVars.TourniquetPermanentNecrosisMinutes);
        var rot = cfg.GetCVar(CMUMedicalCCVars.TourniquetNecrosisDamagePerMinute);
        EntityUid patient = default, arm = default;
        SharedCMUTourniquetSystem tourniquets = default!;

        try
        {
            await Server.WaitAssertion(() =>
            {
                // 3 seconds to necrosis, 6 to permanent, fast rot.
                cfg.SetCVar(CMUMedicalCCVars.TourniquetNecrosisMinutes, 0.05f);
                cfg.SetCVar(CMUMedicalCCVars.TourniquetPermanentNecrosisMinutes, 0.1f);
                cfg.SetCVar(CMUMedicalCCVars.TourniquetNecrosisDamagePerMinute, 60f);

                patient = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
                Assert.That(Server.System<CMUMedicalBodyIndexSystem>()
                    .TryGetBodyPart(patient, new(BodyPartType.Arm, BodyPartSymmetry.Left), out arm), Is.True);
                tourniquets = Server.System<SharedCMUTourniquetSystem>();
                Tie();
            });

            await Server.WaitRunTicks(Pair.SecondsToTicks(4));
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.HasComponent<CMUNecroticComponent>(arm), Is.True, "the limb goes necrotic");
                SEntMan.RemoveComponent<CMUTourniquetComponent>(arm);
            });

            // Off for a moment, then straight back on: the clock doesn't reset.
            await Server.WaitRunTicks(Pair.SecondsToTicks(1));
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.HasComponent<CMUNecroticComponent>(arm), Is.True,
                    "taking the tourniquet off doesn't clear necrosis at once");
                Tie();
            });

            await Server.WaitRunTicks(Pair.SecondsToTicks(4));
            await Server.WaitAssertion(() =>
            {
                var traits = Server.System<SharedCMUSurgicalTraitSystem>();
                Assert.That(traits.HasTrait(arm, CMUSurgicalTrait.NecroticTissue), Is.True,
                    "retying carries on the clock until the tissue dies for good");
                var health = SEntMan.GetComponent<BodyPartHealthComponent>(arm);
                Assert.That(health.Current, Is.LessThan(health.Max), "necrosis rots the limb");
                SEntMan.RemoveComponent<CMUTourniquetComponent>(arm);
            });

            await Server.WaitRunTicks(Pair.SecondsToTicks(5));
            await Server.WaitAssertion(() =>
            {
                var traits = Server.System<SharedCMUSurgicalTraitSystem>();
                Assert.That(traits.HasTrait(arm, CMUSurgicalTrait.NecroticTissue), Is.True,
                    "dead tissue stays after the tourniquet comes off");

                traits.RemoveTrait(arm, CMUSurgicalTrait.NecroticTissue);
                Assert.That(SEntMan.HasComponent<CMUIschemiaComponent>(arm), Is.False, "excising it starts the clock over");
                Assert.That(SEntMan.HasComponent<CMUNecroticComponent>(arm), Is.False);
            });
        }
        finally
        {
            await Server.WaitPost(() =>
            {
                if (SEntMan.EntityExists(patient))
                    SEntMan.DeleteEntity(patient);
                cfg.SetCVar(CMUMedicalCCVars.TourniquetNecrosisMinutes, necrosis);
                cfg.SetCVar(CMUMedicalCCVars.TourniquetPermanentNecrosisMinutes, permanent);
                cfg.SetCVar(CMUMedicalCCVars.TourniquetNecrosisDamagePerMinute, rot);
            });
        }

        void Tie()
        {
            var item = SEntMan.SpawnEntity("AU14Tourniquet", map.GridCoords);
            var comp = SEntMan.GetComponent<CMUTourniquetItemComponent>(item);
            Assert.That(tourniquets.ApplyTourniquetToPart((item, comp), arm), Is.True);
        }
    }
}
