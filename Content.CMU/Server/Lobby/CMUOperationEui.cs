using System.Linq;
using Content.Server.Administration;
using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Server.CMU14.Round;
using Content.Shared.Administration;
using Content.Shared.CMU14.util;
using Robust.Shared.Prototypes;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Database;
using Content.Shared.Eui;
using Robust.Server.Player;
using Robust.Shared.Console;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Lobby;

[AdminCommand(AdminFlags.Admin)]
public sealed partial class CMUOperationCommand : LocalizedEntityCommands
{
    [Dependency] private EuiManager _euis = default!;
    public override string Command => "cmu-operation";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is { } player)
            _euis.OpenEui(new CMUOperationEui(), player);
    }
}

public sealed partial class CMUOperationEui : BaseEui
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private IAdminLogManager _logs = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IEntitySystemManager _systems = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly CMUEventAccessSystem _access;
    private readonly GameTicker _ticker;
    private readonly AuRoundSystem _round;
    private readonly PlatoonSpawnRuleSystem _platoons;
    private readonly CMUEventSlotsSystem _slots;
    private readonly CMUEventSetupEui _events;
    public bool OpenEvents { get; init; }
    private string _feedback = "";
    private TimeSpan _next;
    private AdminManager Admins => (AdminManager) _admins;
    private bool Allowed => _admins.HasAdminFlag(Player, AdminFlags.Admin | AdminFlags.Round);

    public CMUOperationEui()
    {
        IoCManager.InjectDependencies(this);
        _access = _systems.GetEntitySystem<CMUEventAccessSystem>();
        _ticker = _systems.GetEntitySystem<GameTicker>();
        _round = _systems.GetEntitySystem<AuRoundSystem>();
        _platoons = _systems.GetEntitySystem<PlatoonSpawnRuleSystem>();
        _slots = _systems.GetEntitySystem<CMUEventSlotsSystem>();
        _events = new CMUEventSetupEui();
    }

    public override void Opened()
    {
        _admins.OnPermsChanged += OnPermissions;
        _access.Changed += OnChanged;
        _slots.Changed += OnChanged;
        OnChanged();
    }

    public override void Closed()
    {
        _admins.OnPermsChanged -= OnPermissions;
        _access.Changed -= OnChanged;
        _slots.Changed -= OnChanged;
    }

    private void OnPermissions(AdminPermsChangedEventArgs args) => OnChanged();

    private void OnChanged()
    {
        if (Allowed)
            StateDirty();
        else
            Close();
    }

    public override EuiStateBase GetNewState() => !Allowed ? new CMUOperationState() : new CMUOperationState
    {
        CanAppoint = Admins.CanAppoint(Player),
        Events = _events.Snapshot(),
        OpenEvents = OpenEvents,
        Players = _players.Sessions.OrderBy(p => p.Name)
            .Select(p => new CMUOperator(p.UserId, p.Name, Admins.IsGameMaster(p))).ToList(),
        Roles = _access.OperationRoles.ToList(),
        Exclusive = _access.Exclusive,
        Pve = _access.PveLobby,
        Planet = _round.GetSelectedPlanetId() ?? "",
        Govfor = _platoons.SelectedGovforPlatoon?.ID ?? _round.GetSelectedPlanet()?.DefaultGovforPlatoon ?? "",
        Opfor = _platoons.SelectedOpforPlatoon?.ID ?? _round.GetSelectedPlanet()?.DefaultOpforPlatoon ?? "",
        GovforShip = _round.GetSelectedGovforShip() ?? "",
        OpforShip = _round.GetSelectedOpforShip() ?? "",
        Briefing = _access.Briefing,
        Revision = _access.Revision,
        Feedback = _feedback,
        Paused = _ticker.Paused,
        Lobby = _ticker.RunLevel == GameRunLevel.PreRoundLobby,
    };

    public override void HandleMessage(EuiMessageBase msg)
    {
        if (IsShutDown)
            return;
        base.HandleMessage(msg);
        if (!Allowed)
        {
            Close();
            return;
        }
        if (msg is CMUEventSetupMessage events)
        {
            _events.Apply(events);
            StateDirty();
            return;
        }
        if (msg is not CMUOperationMessage request || _timing.RealTime < _next)
            return;
        _next = _timing.RealTime + TimeSpan.FromMilliseconds(100);
        _feedback = "";
        var changed = false;
        switch (request.Action)
        {
            case CMUOperationAction.Refresh:
                StateDirty();
                return;
            case CMUOperationAction.Appoint:
            case CMUOperationAction.Revoke:
                changed = request.Player is { } id && _players.TryGetSessionById(id, out var target) &&
                    Admins.SetGameMaster(Player, target, request.Action == CMUOperationAction.Appoint);
                break;
            case CMUOperationAction.Publish:
                if (_admins.HasAdminFlag(Player, AdminFlags.Spawn) ||
                    request.Roles?.All(role => role?.Items == "" && role.Gear == "" && role.Platoon == "") == true)
                    changed = _access.TryPublish(request, out _feedback);
                break;
            case CMUOperationAction.SetForces:
                if (_access.PveLobby && _ticker.RunLevel == GameRunLevel.PreRoundLobby && _ticker.CurrentPreset == null &&
                    request.Planet is { Length: > 0 and <= 128 } &&
                    request.Govfor is { Length: > 0 and <= 128 } && request.Opfor is { Length: > 0 and <= 128 } &&
                    _prototypes.TryIndex<PlatoonPrototype>(request.Govfor, out var gov) &&
                    _prototypes.TryIndex<PlatoonPrototype>(request.Opfor, out var op) &&
                    (request.GovforShip == "" || gov.PossibleShips.Contains(request.GovforShip)) &&
                    (request.OpforShip == "" || op.PossibleShips.Contains(request.OpforShip)) &&
                    _round.SetPlanet(request.Planet))
                {
                    _platoons.SelectedGovforPlatoon = gov;
                    _platoons.SelectedOpforPlatoon = op;
                    _round.SetGovforShip(request.GovforShip);
                    _round.SetOpforShip(request.OpforShip);
                    _access.RefreshDeployment();
                    changed = true;
                    _feedback = Loc.GetString("cmu-op-forces-saved");
                }
                break;
            case CMUOperationAction.Pause:
                changed = _ticker.RunLevel == GameRunLevel.PreRoundLobby && _ticker.PauseStart();
                break;
            case CMUOperationAction.Countdown:
                changed = request.Seconds is >= 5 and <= 86400 &&
                    _ticker.RestartLobbyCountdown(TimeSpan.FromSeconds(request.Seconds));
                break;
        }

        if (changed)
            _logs.Add(LogType.AdminCommands, LogImpact.High,
                $"{Player.Name} used GM action {request.Action}, account {request.Player}, revision {_access.Revision}, seconds {request.Seconds}");
        if (_feedback.Length == 0)
            _feedback = Loc.GetString(changed ? "cmu-operation-saved" : "cmu-operation-invalid");
        StateDirty();
    }
}
