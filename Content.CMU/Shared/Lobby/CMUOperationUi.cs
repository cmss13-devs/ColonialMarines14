using Content.Shared.Eui;
using Content.Shared.Preferences;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Lobby;

[Serializable, NetSerializable]
public enum CMUDeployment : byte
{
    Default, Planet, GovforShip, OpforShip,
}

public static class CMUOperationDefaults
{
    public static CMUOperationRole[] MarineSquad() =>
    [
        Marine("AU14JobGOVFORSquadSergeant", 1, "RMCRankSergeant"),
        Marine("AU14JobGOVFORPlatoonCorpsman", 1),
        Marine("AU14JobGOVFORSquadAutomaticRifleman", 1),
        Marine("AU14JobGOVFORSquadRifleman", 5),
    ];

    private static CMUOperationRole Marine(string job, int slots, string rank = "") =>
        new(job, slots, "", 0, 0, rank, "", CMUDeployment.Default, 0, 0);
}

/// <summary>One canonical station job. An empty roster is open to all otherwise eligible players.</summary>
[Serializable, NetSerializable]
public sealed record CMUOperationRole(string Job, int Slots, string Roster, int LockMinutes, int PlayMinutes,
    string Rank, string Gear, CMUDeployment Destination, float X, float Y, string Items = "", string Platoon = "");

[Serializable, NetSerializable]
public sealed record CMUOperator(NetUserId Id, string Name, bool GameMaster);

[Serializable, NetSerializable]
public sealed class CMUOperationState : EuiStateBase
{
    public List<CMUOperator> Players = new();
    public List<CMUOperationRole> Roles = new();
    public bool CanAppoint;
    public bool Lobby;
    public bool Pve;
    public string Govfor = "", Opfor = "", Planet = "", GovforShip = "", OpforShip = "";
    public CMUEventSetupState? Events;
    public bool OpenEvents;
    public bool Paused;
    public bool Exclusive;
    public int Revision;
    public string Briefing = "";
    public string Feedback = "";
}

[Serializable, NetSerializable]
public enum CMUOperationAction : byte
{
    Refresh, Appoint, Revoke, Publish, Pause, Countdown, SetForces,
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
    public string Planet = "", Govfor = "", Opfor = "", GovforShip = "", OpforShip = "";
}

// The public lobby never receives account lists or privileged editor state.
[Serializable, NetSerializable]
public sealed record CMUOperationListing(string Job, int Slots, bool Locked, bool Reserved, int PlayMinutes,
    bool PersonalGear, string Rank, CMUDeployment Destination, JobPriority Priority, List<string> GearIcons, string Platoon = "");

[Serializable, NetSerializable]
public sealed class CMUOperationBoard(string briefing, List<CMUOperationListing> roles, bool exclusive,
    string? selected, bool pve) : EntityEventArgs
{
    public bool Pve { get; } = pve;
    public string Briefing { get; } = briefing;
    public List<CMUOperationListing> Roles { get; } = roles;
    public bool Exclusive { get; } = exclusive;
    public string? Selected { get; } = selected;
}

[Serializable, NetSerializable]
public sealed class CMUChooseOperationRole(string? job, JobPriority priority = JobPriority.High) : EntityEventArgs
{
    public JobPriority Priority { get; } = priority;
    public string? Job { get; } = job;
}
