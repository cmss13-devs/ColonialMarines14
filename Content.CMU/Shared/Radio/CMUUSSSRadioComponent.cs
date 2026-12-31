using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Radio;

/// <summary>Access to the USSS detail's private channel, granted by the job to the character.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUUSSSRadioComponent : Component
{
    public const string Channel = "CMUUSSSRadio";
}
