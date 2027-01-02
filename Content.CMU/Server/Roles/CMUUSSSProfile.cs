using Content.Server.Ghost.Roles.Components;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Preferences;
using Robust.Shared.Enums;
using static Content.Shared.Preferences.HumanoidCharacterProfile;

namespace Content.Server.CMU14.Roles;

internal static class CMUUSSSProfile
{
    public static bool IsJob(string? job) => job is
        "CMUUSSSAgent" or "CMUUSSSAdvance" or "CMUUSSSCATLead" or
        "CMUUSSSOfficer" or "CMUUSSSPatrol" or "CMUUSSSCAT";

    public static bool IsGhostRole(RandomHumanoidSettingsPrototype settings) =>
        settings.Components?.TryGetValue("GhostRole", out var entry) == true &&
        entry.Component is GhostRoleComponent ghost && IsJob(ghost.JobProto?.Id);

    // Build the body before spawning so the ID, voice and visible organs all use the same profile.
    public static HumanoidCharacterProfile Create(HumanoidCharacterProfile? selected = null)
    {
        var template = new HumanoidCharacterProfile();
        template.Appearance.SkinColor = Color.FromHex("#FADAC3");
        // Omitted layers would leave existing hair intact when a body is reused.
        template.Appearance.Markings["Head"] = new()
        {
            [HumanoidVisualLayers.Hair] = [],
            [HumanoidVisualLayers.FacialHair] = [],
        };
        if (selected == null)
            return HumanoidCharacterProfile.Random(RandomizeCfg.Name | RandomizeCfg.Age | RandomizeCfg.Eyes, template);

        // Keep the player's identity and preferences; never edit the stored lobby profile.
        var profile = selected.WithSpecies(DefaultSpecies).WithSex(Sex.Male).WithGender(Gender.Male);
        profile.Voice = "RMCMaleHuman";
        template.Appearance.EyeColor = selected.Appearance.EyeColor;
        profile.Appearance = HumanoidCharacterAppearance.EnsureValid(template.Appearance, DefaultSpecies, Sex.Male);
        return profile;
    }
}
