using System.Globalization;
using System.Linq;
using Content.Client.Eui;
using Content.Shared._RMC14.Marines.Roles.Ranks;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14.Threats;
using Content.Shared.CMU14.util;
using Robust.Shared.Console;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Eui;
using Content.Shared.Roles;
using Robust.Client.Console;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui : BaseEui
{
    [Dependency] private IComponentFactory _factory = default!;
    [Dependency] private IClipboardManager _clipboard = default!;
    [Dependency] private IClientConsoleHost _console = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private static readonly string[] Tools =
        ["setplanet", "setgovfor", "setgovforship", "setopfor", "setopforship", "spawnthreat", "spawnthirdparty"];
    private string[] _options = [];
    private readonly CMUOperationWindow _ui = new();
    private readonly List<CMUOperationRole> _draft = new();
    private CMUOperationState _state = new();
    private int _revision = -1;
    private bool _publishing;
    private bool _closed;
    private string[] _jobs = [], _gear = [], _ranks = [];
    private Dictionary<string, string> _catalog = new();
    private string[] _kits = [], _grades = [];
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public override void Opened()
    {
        _catalog = CMUEventJobCatalog.GetJobs(_prototypes)
            .ToDictionary(job => job.ID, job => $"{job.LocalizedName} · {job.RoundSide} · {job.ID}");
        _kits = _prototypes.EnumeratePrototypes<StartingGearPrototype>().Select(p => p.ID).Order().ToArray();
        _grades = _prototypes.EnumeratePrototypes<RankPrototype>().Select(p => p.ID).Order().ToArray();
        foreach (var picker in new[] { _ui.Job, _ui.Rank, _ui.Gear, _ui.Player, _ui.Destination })
            picker.OnItemSelected += args => picker.SelectId(args.Id);
        foreach (var destination in Enum.GetValues<CMUDeployment>())
            _ui.Destination.AddItem(Loc.GetString($"cmu-operation-place-{(int) destination}"), (int) destination);
        _ui.Destination.SelectId(0);
        _ui.Search.OnTextChanged += _ => ShowJobs();
        _ui.RankSearch.OnTextChanged += _ => _ranks = Fill(_ui.Rank, _grades, _ui.RankSearch.Text);
        _ui.GearSearch.OnTextChanged += _ => _gear = Fill(_ui.Gear, _kits, _ui.GearSearch.Text);
        ShowJobs();
        SetItems("");
        _ui.Customize.OnPressed += _ => OpenKit();
        _ranks = Fill(_ui.Rank, _grades, "");
        _gear = Fill(_ui.Gear, _kits, "");
        _ui.Draft.OnItemSelected += e => Edit(_draft[e.ItemIndex]);
        _ui.SaveRole.OnPressed += _ => Save();
        _ui.RemoveRole.OnPressed += _ =>
        {
            _draft.RemoveAll(role => role.Job == Selected(_ui.Job, _jobs));
            Render();
        };
        _ui.PasteNames.OnPressed += async _ =>
        {
            var text = await _clipboard.GetText();
            if (!_closed && text.Length <= 2048)
                _ui.Roster.Text = string.Join(",", text.Split([',', ' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries));
        };
        _ui.CopyPlan.OnPressed += _ => _clipboard.SetText(string.Join("\n", _draft.Select(Format)));
        _ui.PastePlan.OnPressed += async _ =>
        {
            var text = await _clipboard.GetText();
            if (!_closed)
                Import(text);
        };
        _ui.AddPlayer.OnPressed += _ =>
        {
            if (CurrentPlayer() is { } player)
                _ui.Roster.Text = string.Join(",", _ui.Roster.Text.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Append(player.Name).Distinct(StringComparer.OrdinalIgnoreCase));
        };
        _ui.Appoint.OnPressed += _ => Staff(CMUOperationAction.Appoint);
        _ui.Revoke.OnPressed += _ => Staff(CMUOperationAction.Revoke);
        _ui.Pause.OnPressed += _ => SendMessage(new CMUOperationMessage(CMUOperationAction.Pause));
        _ui.Countdown.OnPressed += _ =>
        {
            if (int.TryParse(_ui.Seconds.Text, out var seconds) && seconds is >= 5 and <= 86400)
                SendMessage(new CMUOperationMessage(CMUOperationAction.Countdown) { Seconds = seconds });
            else
                Error();
        };
        _ui.Refresh.OnPressed += _ => SendMessage(new CMUOperationMessage(CMUOperationAction.Refresh));
        _ui.Reload.OnPressed += _ => LoadDraft();
        _ui.Publish.OnPressed += _ =>
        {
            _publishing = true;
            SendMessage(new CMUOperationMessage(CMUOperationAction.Publish)
            {
                Revision = _revision, Roles = _draft.ToList(), Briefing = _ui.Briefing.Text, Exclusive = _ui.Exclusive.Pressed,
            });
        };
        for (var i = 0; i < Tools.Length; i++)
            _ui.Tool.AddItem(Loc.GetString($"cmu-operation-{Tools[i]}"), i);
        _ui.Tool.OnItemSelected += args => PickTool(args.Id);
        _ui.Prototype.OnItemSelected += args => _ui.Prototype.SelectId(args.Id);
        _ui.ApplyTool.OnPressed += _ =>
        {
            var id = Selected(_ui.Prototype, _options);
            if (id.Length == 0)
                return;
            var tool = Tools[_ui.Tool.SelectedId];
            var options = tool switch
            {
                "spawnthreat" => " true",
                "spawnthirdparty" => " false none true",
                _ => "",
            };
            _console.ExecuteCommand($"{tool} \"{CommandParsing.Escape(id)}\"{options}");
        };
        _ui.HoldEnd.OnPressed += _ => _console.ExecuteCommand("endroundhold true");
        _ui.ReleaseEnd.OnPressed += _ => _console.ExecuteCommand("endroundhold false");
        _ui.Squads.OnPressed += _ => _console.ExecuteCommand("cmu-squads");
        _ui.Events.OnPressed += _ => _console.ExecuteCommand("eventsetup");
        _ui.OnClose += OnClose;
        _ui.OpenCentered();
    }

    private void PickTool(int index)
    {
        _ui.Tool.SelectId(index);
        _ui.Prototype.Clear();
        IEnumerable<string> values = Tools[index] switch
        {
            "setplanet" => _prototypes.EnumeratePrototypes<EntityPrototype>()
                .Where(p => p.TryComp(out RMCPlanetMapPrototypeComponent? _, _factory)).Select(p => p.ID),
            "setgovforship" or "setopforship" => _prototypes.EnumeratePrototypes<PlatoonPrototype>()
                .SelectMany(p => p.PossibleShips).Distinct(),
            "spawnthreat" => _prototypes.EnumeratePrototypes<ThreatPrototype>().Select(p => p.ID),
            "spawnthirdparty" => _prototypes.EnumeratePrototypes<ThirdPartyPrototype>().Select(p => p.ID),
            _ => _prototypes.EnumeratePrototypes<PlatoonPrototype>().Select(p => p.ID),
        };
        _options = values.Order().ToArray();
        for (var i = 0; i < _options.Length; i++)
            _ui.Prototype.AddItem(_options[i], i);
        if (_options.Length > 0)
            _ui.Prototype.SelectId(0);
        _ui.ApplyTool.Disabled = _options.Length == 0 || _state.Lobby == Tools[index].StartsWith("spawn", StringComparison.Ordinal);
    }

    private void OnClose() => SendMessage(new CloseEuiMessage());

    public override void Closed()
    {
        _closed = true;
        _kit?.Close();
        _ui.OnClose -= OnClose;
        _ui.Close();
        base.Closed();
    }

    private CMUOperator? CurrentPlayer() => _ui.Player.SelectedId >= 0 && _ui.Player.SelectedId < _state.Players.Count
        ? _state.Players[_ui.Player.SelectedId] : null;

    private void Staff(CMUOperationAction action)
    {
        if (CurrentPlayer() is { } player)
            SendMessage(new CMUOperationMessage(action) { Player = player.Id });
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not CMUOperationState snapshot)
            return;

        var previous = CurrentPlayer();
        var refreshTools = _revision < 0 || _state.Lobby != snapshot.Lobby;
        _state = snapshot;
        if (refreshTools)
            PickTool(snapshot.Lobby ? 0 : Array.IndexOf(Tools, "spawnthreat"));
        _ui.Player.Clear();
        for (var i = 0; i < snapshot.Players.Count; i++)
        {
            var player = snapshot.Players[i];
            _ui.Player.AddItem(player.GameMaster ? $"★ {player.Name}" : player.Name, i);
        }
        if (snapshot.Players.Count > 0)
            _ui.Player.SelectId(Math.Max(0, snapshot.Players.FindIndex(p => p.Id == previous?.Id)));
        _ui.Appoint.Visible = _ui.Revoke.Visible = snapshot.CanAppoint;
        _ui.Pause.Disabled = !snapshot.Lobby || snapshot.Paused;
        _ui.Countdown.Disabled = _ui.Publish.Disabled = !snapshot.Lobby;
        if (_revision < 0 || _publishing && snapshot.Revision == _revision + 1 &&
            snapshot.Feedback == Loc.GetString("cmu-operation-saved"))
            LoadDraft();
        _publishing = false;
        _ui.Feedback.SetMessage(FormattedMessage.FromUnformatted(_revision != snapshot.Revision
            ? Loc.GetString("cmu-operation-stale") : snapshot.Feedback));
    }

    private void LoadDraft()
    {
        _revision = _state.Revision;
        _ui.Briefing.Text = _state.Briefing;
        _ui.Exclusive.Pressed = _state.Exclusive;
        _draft.Clear();
        _draft.AddRange(_state.Roles);
        Render();
    }

    private void ShowJobs(string selected = "")
    {
        _ui.Job.Clear();
        _jobs = _catalog.Where(p => p.Value.Contains(_ui.Search.Text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Value).Select(p => p.Key).ToArray();
        for (var i = 0; i < _jobs.Length; i++)
            _ui.Job.AddItem(_catalog[_jobs[i]], i);
        if (_jobs.Length > 0)
            _ui.Job.SelectId(Math.Max(0, Array.IndexOf(_jobs, selected)));
    }

    private static string[] Fill(OptionButton picker, string[] values, string query, string selected = "")
    {
        picker.Clear();
        picker.AddItem(Loc.GetString("cmu-operation-default"), 0);
        var items = values.Where(value => value.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(80).Append(selected).Prepend("").Distinct().ToArray();
        for (var i = 1; i < items.Length; i++)
            picker.AddItem(items[i], i);
        picker.SelectId(Array.IndexOf(items, selected));
        return items;
    }

    private static string Selected(OptionButton picker, string[] source) =>
        picker.SelectedId >= 0 && picker.SelectedId < source.Length ? source[picker.SelectedId] : "";

    private void Edit(CMUOperationRole role)
    {
        _ui.Search.Text = _ui.RankSearch.Text = _ui.GearSearch.Text = "";
        ShowJobs(role.Job);
        _ranks = Fill(_ui.Rank, _grades, "", role.Rank);
        _gear = Fill(_ui.Gear, _kits, "", role.Gear);
        _kit?.Close();
        SetItems(role.Items);
        _ui.Slots.Text = role.Slots.ToString();
        _ui.Roster.Text = role.Roster;
        _ui.Minutes.Text = role.LockMinutes.ToString();
        _ui.Playtime.Text = role.PlayMinutes.ToString();
        _ui.Destination.SelectId((int) role.Destination);
        _ui.PosX.Text = role.X.ToString(Invariant);
        _ui.PosY.Text = role.Y.ToString(Invariant);
    }

    private void Save()
    {
        if (!Parse([Selected(_ui.Job, _jobs), _ui.Slots.Text, _ui.Roster.Text, _ui.Minutes.Text, _ui.Playtime.Text,
                Selected(_ui.Rank, _ranks), Selected(_ui.Gear, _gear), _ui.Destination.SelectedId.ToString(),
                _ui.PosX.Text, _ui.PosY.Text, _itemEdits], out var role))
        {
            Error();
            return;
        }
        _draft.RemoveAll(entry => entry.Job == role.Job);
        _draft.Add(role);
        Render();
    }

    // Use the array overload. The params-span overload emits an inline array the launcher cannot verify.
    private static string Format(CMUOperationRole role) => string.Join("\t", new[]
    {
        role.Job, role.Slots.ToString(Invariant), role.Roster, role.LockMinutes.ToString(Invariant),
        role.PlayMinutes.ToString(Invariant), role.Rank, role.Gear, role.Destination.ToString(),
        role.X.ToString(Invariant), role.Y.ToString(Invariant), role.Items,
    });

    private void Import(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 65536)
        {
            Error();
            return;
        }
        var rows = new List<CMUOperationRole>();
        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Parse(line.Split('\t', StringSplitOptions.TrimEntries), out var role) ||
                rows.Any(r => r.Job == role.Job) || rows.Count >= 96)
            {
                Error();
                return;
            }
            rows.Add(role);
        }
        _draft.Clear();
        _draft.AddRange(rows);
        Render();
        Edit(rows[0]);
    }

    private bool Parse(string[] cells, out CMUOperationRole role)
    {
        role = default!;
        if (cells.Length is < 2 or > 11 || !_catalog.ContainsKey(cells[0]))
            return false;
        string Field(int index, string fallback = "") => index < cells.Length && cells[index].Length > 0 ? cells[index] : fallback;
        if (!int.TryParse(cells[1], out var slots) || slots is < 1 or > 500 ||
            !int.TryParse(Field(3, "0"), out var duration) || duration is < 0 or > 1440 ||
            !int.TryParse(Field(4, "0"), out var playtime) || playtime is < 0 or > 1000000 ||
            !CMUOperationKit.Valid(Field(10), _prototypes, _factory) ||
            Field(5) != "" && !_grades.Contains(Field(5)) || Field(6) != "" && !_kits.Contains(Field(6)) ||
            !Enum.TryParse<CMUDeployment>(Field(7, "Default"), true, out var place) || !Enum.IsDefined(place) ||
            !float.TryParse(Field(8, "0"), NumberStyles.Float, Invariant, out var x) || !float.IsFinite(x) ||
            !float.TryParse(Field(9, "0"), NumberStyles.Float, Invariant, out var y) || !float.IsFinite(y))
            return false;
        role = new CMUOperationRole(cells[0], slots, Field(2), duration, playtime, Field(5), Field(6), place, x, y, Field(10));
        return true;
    }

    private void Render()
    {
        _ui.Draft.Clear();
        foreach (var role in _draft)
        {
            var item = _ui.Draft.AddItem($"{role.Slots} × {_catalog[role.Job]}");
            item.TooltipText = Format(role);
        }
    }

    private void Error() => _ui.Feedback.SetMessage(Loc.GetString("cmu-operation-invalid"));
}
