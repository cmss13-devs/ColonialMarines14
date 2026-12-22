namespace Content.Shared.CMU14.Camera;

/// <summary>
///     A wall camera whose art is drawn in the middle of its tile. The client slides the sprite onto
///     the face of the wall behind it, wherever the camera was mapped: on the floor in front of the
///     wall, on the wall tile itself, or nudged by hand.
/// </summary>
[RegisterComponent]
public sealed partial class CMUWallMountedCameraComponent : Component
{
    /// <summary>
    ///     Off for cameras that aren't hung on walls, like ones placed freely inside vehicles.
    /// </summary>
    [DataField]
    public bool Enabled = true;
}
