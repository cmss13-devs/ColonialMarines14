using Content.Shared.Eui;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Lobby;

[Serializable, NetSerializable]
public enum CMUDeployment : byte
{
    Default, Planet, GovforShip, OpforShip,
}

/// <summary>One canonical station job. An empty roster is open to all otherwise eligible players.</summary>
[Serializable, NetSerializable]
public sealed record CMUOperationRole(string Job, int Slots, string Roster, int LockMinutes, int PlayMinutes,
    string Rank, string Gear, CMUDeployment Destination, float X, float Y, string Items = "");

[Serializable, NetSerializable]
public sealed record CMUOperator(NetUserId Id, string Name, bool GameMaster);

[Serializable, NetSerializable]
public sealed class CMUOperationState : EuiStateBase
{
    public List<CMUOperator> Players = new();
    public List<CMUOperationRole> Roles = new();
    public bool CanAppoint;
    public bool Lobby;
    public bool Paused;
    public bool Exclusive;
    public int Revision;
    public string Briefing = "";
    public string Feedback = "";
}

[Serializable, NetSerializable]
public enum CMUOperationAction : byte
{
    Refresh, Appoint, Revoke, Publish, Pause, Countdown,
}

[Serializable, NetSerializable]
public sealed class CMUOperationMessage(CMUOperationAction action) : EuiMessageBase
{
    public CMUOperationAction Action = action;
    public NetUserId? Player;
    public List<CMUOperationRole> Roles = new();
    public bool Exclusive;
    public int Revision;
    public string Briefing = "";
    public int Seconds;
}

// The public lobby never receives account lists or privileged editor state.
[Serializable, NetSerializable]
public sealed record CMUOperationListing(string Job, int Slots, bool Locked, bool Reserved, int PlayMinutes);

[Serializable, NetSerializable]
public sealed class CMUOperationBoard(string briefing, List<CMUOperationListing> roles, bool exclusive,
    string? selected) : EntityEventArgs
{
    public string Briefing { get; } = briefing;
    public List<CMUOperationListing> Roles { get; } = roles;
    public bool Exclusive { get; } = exclusive;
    public string? Selected { get; } = selected;
}

[Serializable, NetSerializable]
public sealed class CMUChooseOperationRole(string? job) : EntityEventArgs
{
    public string? Job { get; } = job;
}
