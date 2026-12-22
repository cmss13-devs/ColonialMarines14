using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.CriminalBackground;

/// <summary>
/// Represents a criminal background that grants starting items when a character
/// spawns as a colonist on Insurgency. Only one may be selected; "none" disables it.
/// </summary>
[Prototype("CriminalBackground")]
public sealed partial class CriminalBackgroundPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = string.Empty;

    /// <summary>
    /// Display name for the criminal background.
    /// </summary>
    [DataField(required: true)]
    public LocId Name { get; private set; } = string.Empty;

    /// <summary>
    /// Description shown in the UI.
    /// </summary>
    [DataField]
    public LocId Description { get; private set; } = string.Empty;

    /// <summary>
    /// Entity prototype ID used as the icon in the UI.
    /// </summary>
    [DataField]
    public EntProtoId? Icon { get; private set; }

    /// <summary>
    /// Entity prototypes to spawn and give to the character at round start.
    /// </summary>
    [DataField]
    public List<EntProtoId> StartingItems { get; private set; } = new();

    /// <summary>
    /// Whether this background can be selected at round start.
    /// </summary>
    [DataField]
    public bool RoundStart { get; private set; } = true;
}
