using Robust.Shared.Localization;

namespace Content.Server.Access.Components;

public sealed partial class PresetIdCardComponent
{
    /// <summary>Optional public title, independent of the job granting access and the HUD icon.</summary>
    [DataField("cmuJobTitle")]
    public LocId? CMUJobTitle;
}
