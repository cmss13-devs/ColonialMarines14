using System.Linq;
using Content.Server.Administration.Managers;
using Content.Server.GameTicking;
using Content.Server.Players.PlayTimeTracking;
using Content.Shared._RMC14.Marines.Roles.Ranks;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Lobby;
using Robust.Shared.Configuration;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Lobby;

public sealed partial class CMUEventAccessSystem
{
    [Dependency] private IConfigurationManager _configuration = default!;
    [Dependency] private IComponentFactory _kitFactory = default!;
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private PlayTimeTrackingManager _playtime = default!;

    private sealed record Rule(CMUOperationRole Role, HashSet<NetUserId> Accounts, TimeSpan? ReleaseAt);

    private readonly Dictionary<string, Rule> _roles = new();
    private readonly HashSet<ProtoId<JobPrototype>> _unlisted = new();
    private readonly Dictionary<NetUserId, string> _choices = new();
    private readonly Dictionary<NetUserId, TimeSpan> _nextChoice = new();
    private TimeSpan? _nextRelease;
    public string Briefing { get; private set; } = "";
    public bool Exclusive { get; private set; }
    public int Revision { get; private set; }
    public bool HasOperation => _roles.Count != 0 || Briefing.Length != 0;
    public IEnumerable<CMUOperationRole> OperationRoles => _roles.Values.Select(rule => rule.Role);

    public CMUOperationRole? GetOperationRole(string? job) =>
        job == null ? null : _roles.GetValueOrDefault(job)?.Role;

    public bool PveLobby { get; private set; }

    private void SetLobbyDefaults()
    {
        PveLobby = _configuration.GetCVar(CCVars.CMUPveLobby);
        if (!PveLobby)
            return;

        Exclusive = true;
        foreach (var role in CMUOperationDefaults.MarineSquad())
            _roles.Add(role.Job, new Rule(role, new HashSet<NetUserId>(), null));
        UpdateUnlisted();
    }

    private void ClearOperation()
    {
        _roles.Clear();
        _choices.Clear();
        _nextChoice.Clear();
        _unlisted.Clear();
        _nextRelease = null;
        Exclusive = false;
        Briefing = "";
        SetLobbyDefaults();
        Revision++;
        if (_admins is AdminManager admins)
            admins.ClearGameMasters();
    }

    public bool TryPublish(CMUOperationMessage request, out string feedback)
    {
        feedback = Loc.GetString("cmu-operation-invalid");
        if (_ticker.RunLevel != GameRunLevel.PreRoundLobby || request.Roles is not { Count: <= 96 } ||
            request.Briefing is not { Length: <= 500 } || (request.Exclusive || PveLobby) && request.Roles.Count == 0)
            return false;
        if (request.Revision != Revision)
        {
            feedback = Loc.GetString("cmu-operation-stale");
            return false;
        }

        var catalog = CMUEventJobCatalog.GetJobs(_prototypes).ToDictionary(job => job.ID);
        var edits = new Dictionary<string, Rule>();
        foreach (var role in request.Roles)
        {
            if (role?.Job is not { Length: > 0 and <= 128 } || !catalog.TryGetValue(role.Job, out var job) ||
                edits.ContainsKey(role.Job) || role.Slots is < 1 or > 500 ||
                role.LockMinutes is < 0 or > 1440 || role.PlayMinutes is < 0 or > 1000000 ||
                role.Roster is not { Length: <= 2048 } || role.Rank is not { Length: <= 128 } ||
                role.Gear is not { Length: <= 128 } || !Enum.IsDefined(role.Destination) ||
                !float.IsFinite(role.X) || !float.IsFinite(role.Y) || Math.Abs(role.X) > 10000 || Math.Abs(role.Y) > 10000 ||
                role.Rank.Length > 0 && !_prototypes.HasIndex<RankPrototype>(role.Rank) ||
                !CMUOperationKit.Valid(role.Items, _prototypes, _kitFactory) ||
                (role.Gear.Length > 0 || role.Items.Length > 0) && job.JobEntity != null ||
                role.Gear.Length > 0 && !_prototypes.HasIndex<StartingGearPrototype>(role.Gear))
                return false;

            var accounts = new HashSet<NetUserId>();
            foreach (var name in role.Roster.Split([',', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (Guid.TryParse(name, out var guid) && guid != Guid.Empty)
                    accounts.Add(new NetUserId(guid));
                else if (_players.Sessions.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } player)
                    accounts.Add(player.UserId);
                else
                {
                    feedback = Loc.GetString("cmu-operation-unknown", ("name", name));
                    return false;
                }
            }
            if (accounts.Count == 0 && (role.LockMinutes > 0 || role.Roster.Length != 0))
                return false;

            // Preserve identities across renames, reconnects and subsequent edits from another GM.
            var roster = string.Join(",", accounts.OrderBy(id => id.ToString()));
            if (roster.Length > 2048)
                return false;
            var canonical = role with { Roster = roster };
            TimeSpan? expiry = role.LockMinutes == 0 ? null : _timing.RealTime + TimeSpan.FromMinutes(role.LockMinutes);
            if (_roles.TryGetValue(role.Job, out var old) && old.Role.Roster == roster && old.Role.LockMinutes == role.LockMinutes)
                expiry = old.ReleaseAt;
            edits.Add(role.Job, new Rule(canonical, accounts, expiry));
        }

        _roles.Clear();
        foreach (var (id, rule) in edits)
            _roles.Add(id, rule);
        Exclusive = request.Exclusive;
        Briefing = request.Briefing.Trim();
        UpdateUnlisted();
        foreach (var (player, job) in _choices.ToArray())
        {
            if (!_roles.ContainsKey(job) || !CanAccessJob(player, job))
                _choices.Remove(player);
        }
        Revision++;
        UpdateRelease();
        SendStates();
        Changed?.Invoke();
        feedback = Loc.GetString("cmu-operation-saved");
        return true;
    }

    private void UpdateUnlisted()
    {
        _unlisted.Clear();
        if (Exclusive)
        {
            foreach (var job in _prototypes.EnumeratePrototypes<JobPrototype>())
            {
                if (!_roles.ContainsKey(job.ID))
                    _unlisted.Add(job.ID);
            }
        }
    }

    private void UpdateRelease() => _nextRelease = _roles.Values.Select(rule => rule.ReleaseAt)
        .Where(time => time > _timing.RealTime).Min();

    public override void Update(float frameTime)
    {
        if (_nextRelease == null || _timing.RealTime < _nextRelease)
            return;

        UpdateRelease();
        SendStates();
        Changed?.Invoke();
    }

    private bool Reserved(Rule rule) =>
        rule.Accounts.Count > 0 && (rule.ReleaseAt == null || _timing.RealTime < rule.ReleaseAt);

    private bool CanAccessOperation(NetUserId player, string job)
    {
        if (!_roles.TryGetValue(job, out var rule))
            return !Exclusive;
        if (Reserved(rule) && !rule.Accounts.Contains(player))
            return false;
        return rule.Role.PlayMinutes == 0 || _players.TryGetSessionById(player, out var session) &&
            _playtime.TryGetTrackerTimes(session, out _) &&
            _playtime.GetOverallPlaytime(session).TotalMinutes >= rule.Role.PlayMinutes;
    }

    private void SendBoard(ICommonSession player, HashSet<ProtoId<JobPrototype>> locked)
    {
        var roles = _roles.Values.Select(rule => new CMUOperationListing(rule.Role.Job, rule.Role.Slots,
            locked.Contains(rule.Role.Job), Reserved(rule), rule.Role.PlayMinutes,
            rule.Role.Gear.Length == 0 && rule.Role.Items.Length == 0, rule.Role.Rank, rule.Role.Destination)).ToList();
        RaiseNetworkEvent(new CMUOperationBoard(Briefing, roles, Exclusive, GetOperationChoice(player.UserId), PveLobby),
            player.Channel);
    }

    private void OnChooseRole(CMUChooseOperationRole request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        var id = session.UserId;
        if (!HasOperation || _ticker.RunLevel != GameRunLevel.PreRoundLobby ||
            _timing.RealTime < _nextChoice.GetValueOrDefault(id))
            return;
        _nextChoice[id] = _timing.RealTime + TimeSpan.FromMilliseconds(150);
        if (request.Job == null)
            _choices.Remove(id);
        else if (request.Job.Length <= 128 && _roles.ContainsKey(request.Job) && CanAccessJob(id, request.Job))
            _choices[id] = request.Job;
        SendBoard(session, GetLockedJobs(id));
    }

    public string? GetOperationChoice(NetUserId id) =>
        _choices.TryGetValue(id, out var job) && CanAccessJob(id, job) ? job : null;

    // Keep bans, playtime, character eligibility and the actual job lottery in the normal assignment path.
    public void ApplyOperationChoices(Dictionary<NetUserId, HumanoidCharacterProfile> profiles)
    {
        foreach (var (id, job) in _choices)
        {
            if (profiles.TryGetValue(id, out var profile) && _roles.ContainsKey(job) && CanAccessJob(id, job))
                profiles[id] = profile.WithJobPriorities(new Dictionary<ProtoId<JobPrototype>, JobPriority> { [job] = JobPriority.High });
        }
    }
}
