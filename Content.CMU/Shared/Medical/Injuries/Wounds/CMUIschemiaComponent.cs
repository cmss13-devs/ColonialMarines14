namespace Content.Shared.CMU14.Medical.Injuries.Wounds;

/// <summary>
///     How long a limb has gone without blood. It builds while a tourniquet is on and wears off more slowly once it
///     comes off, so taking a tourniquet off and putting it straight back on doesn't reset the necrosis clock.
/// </summary>
[RegisterComponent]
public sealed partial class CMUIschemiaComponent : Component
{
    [DataField]
    public float Seconds;
}
