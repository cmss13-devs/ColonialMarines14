using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Armor;

public sealed partial class CMArmorComponent
{
    /// <summary>Additional armor against attacks originating opposite the wearer's facing.</summary>
    [DataField, AutoNetworkedField]
    public int RearArmor;
}
