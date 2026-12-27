using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Overmind;

public sealed partial class CMUXenoOvermindChangeFormActionEvent : InstantActionEvent { }

public sealed partial class CMUXenoOvermindExitActionEvent : InstantActionEvent { }

[Serializable, NetSerializable]
public sealed record CMUXenoOvermindExitConfirmEvent;

[Serializable, NetSerializable]
public sealed partial class CMUXenoBlightCoreDirectMergeDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class CMUXenoOvermindExitDoAfterEvent : SimpleDoAfterEvent;
