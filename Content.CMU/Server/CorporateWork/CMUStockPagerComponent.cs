using Robust.Shared.Audio;

namespace Content.Server.CMU14.CorporateWork;

/// <summary>
///     A pager that follows WY's stock and everything the company holds on the market. It beeps
///     when one of them moves sharply, and flashes up major news.
/// </summary>
[RegisterComponent]
[Access(typeof(CMUMarketsSystem))]
public sealed partial class CMUStockPagerComponent : Component
{
    /// <summary>
    ///     A one-minute move in something WY holds at least this big (either way) is paged.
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

    /// <summary>
    ///     The last few pages, newest first. Examining the pager shows the newest.
    /// </summary>
    [ViewVariables]
    public List<string> Recent = new();

    public const int RecentKept = 5;
}
