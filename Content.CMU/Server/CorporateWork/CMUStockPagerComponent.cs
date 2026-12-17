using Robust.Shared.Audio;

namespace Content.Server.CMU14.CorporateWork;

/// <summary>
///     A pager that follows the company's own stock and whatever its wearer has invested in, and
///     beeps when one of them moves sharply or makes the newswire.
/// </summary>
[RegisterComponent]
[Access(typeof(CMUMarketsSystem))]
public sealed partial class CMUStockPagerComponent : Component
{
    /// <summary>
    ///     A one-minute move in an invested listing at least this big (either way) is paged.
    /// </summary>
    [DataField]
    public float AlertChange = 0.05f;

    /// <summary>
    ///     The same for the company's own stock, which moves less and matters more.
    /// </summary>
    [DataField]
    public float CorporateAlertChange = 0.03f;

    /// <summary>
    ///     A drop at least this big is a crash rather than a fall.
    /// </summary>
    [DataField]
    public float CrashChange = 0.10f;

    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/Machines/twobeep.ogg", AudioParams.Default.WithVolume(-4f));
}
