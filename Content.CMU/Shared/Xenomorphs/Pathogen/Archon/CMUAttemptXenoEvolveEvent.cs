using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Archon;

/// <summary>
/// Raised by XenoEvolutionSystem to allow CMU systems to gate special caste evolutions
/// (e.g. Archon 10-minute death cooldown) without duplicating evolution logic upstream.
/// </summary>
[ByRefEvent]
public record struct CMUAttemptXenoEvolveEvent(
    EntityUid Xeno,
    EntProtoId Choice,
    bool DoPopup,
    bool Cancelled = false);
