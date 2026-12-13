namespace Content.Shared.CMU14.Medical.Treatment.Surgery.Traits;

public enum CMUSurgicalTrait : byte
{
    VascularTear,
    EmbeddedForeignBody,
    CompartmentPressure,
    ContaminatedWound,
    BoneSplintered,
    OrganAdhesion,
    OrganHemorrhage,
    NecroticTissue, // CMU14: a limb left under a tourniquet too long
}

public static class CMUSurgicalTraitMetadata
{
    public const int MaxGeneratedTraitsPerPart = 2;

    public static readonly CMUSurgicalTrait[] ResolutionOrder =
    {
        CMUSurgicalTrait.VascularTear,
        CMUSurgicalTrait.EmbeddedForeignBody,
        CMUSurgicalTrait.CompartmentPressure,
        CMUSurgicalTrait.ContaminatedWound,
        CMUSurgicalTrait.BoneSplintered,
        CMUSurgicalTrait.OrganAdhesion,
        CMUSurgicalTrait.OrganHemorrhage,
        CMUSurgicalTrait.NecroticTissue,
    };

    public static string ConditionLocId(CMUSurgicalTrait trait)
    {
        return trait switch
        {
            CMUSurgicalTrait.VascularTear => "cmu-medical-surgery-condition-vascular-tear",
            CMUSurgicalTrait.EmbeddedForeignBody => "cmu-medical-surgery-condition-embedded-foreign-body",
            CMUSurgicalTrait.CompartmentPressure => "cmu-medical-surgery-condition-compartment-pressure",
            CMUSurgicalTrait.ContaminatedWound => "cmu-medical-surgery-condition-contaminated-wound",
            CMUSurgicalTrait.BoneSplintered => "cmu-medical-surgery-condition-bone-splinters",
            CMUSurgicalTrait.OrganAdhesion => "cmu-medical-surgery-condition-organ-adhesion",
            CMUSurgicalTrait.OrganHemorrhage => "cmu-medical-surgery-condition-organ-hemorrhage",
            CMUSurgicalTrait.NecroticTissue => "cmu-medical-surgery-condition-necrotic-tissue",
            _ => "cmu-medical-surgery-condition-in-progress",
        };
    }
}
