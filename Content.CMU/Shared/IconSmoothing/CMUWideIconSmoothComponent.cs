using Robust.Shared.Maths;

namespace Content.Shared.CMU14.IconSmoothing;

/// <summary>
///     Something anchored on one tile that also covers others, like a one-piece double door. Walls
///     next to those other tiles smooth into it as if it were anchored there too.
/// </summary>
[RegisterComponent]
public sealed partial class CMUWideIconSmoothComponent : Component
{
    /// <summary>
    ///     The other tiles it covers, from the tile it's anchored on, before its rotation.
    /// </summary>
    [DataField]
    public List<Vector2i> Offsets = new() { new Vector2i(0, 1) };
}
