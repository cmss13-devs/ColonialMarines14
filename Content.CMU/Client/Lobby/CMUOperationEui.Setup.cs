using System.Linq;
using Content.Shared.CMU14.Lobby;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui
{
    private void SetupDraft()
    {
        _ui.Starter.OnPressed += _ =>
        {
            foreach (var role in CMUOperationDefaults.MarineSquad())
            {
                if (_catalog.ContainsKey(role.Job) && _draft.All(entry => entry.Job != role.Job))
                    _draft.Add(role);
            }
            ResetEditor();
            _ui.Pages.CurrentTab = 1;
        };
        _ui.EmptyDraft.OnPressed += _ =>
        {
            _draft.Clear();
            ResetEditor();
            _ui.Pages.CurrentTab = 1;
        };
        _ui.ToRoles.OnPressed += _ => _ui.Pages.CurrentTab = 1;
        _ui.ToReview.OnPressed += _ => _ui.Pages.CurrentTab = 2;
        _ui.BackToRoles.OnPressed += _ => _ui.Pages.CurrentTab = 1;
        _ui.Pages.OnTabChanged += page =>
        {
            if (page == 2)
                UpdateReview();
        };
        _ui.Draft.OnItemSelected += e => Edit(_draft[e.ItemIndex]);
        _ui.Review.OnItemSelected += e =>
        {
            Edit(_draft[e.ItemIndex]);
            _ui.Pages.CurrentTab = 1;
        };
        _ui.NewRole.OnPressed += _ => NewRole();
        _ui.Job.OnItemSelected += _ => UpdateJob();
        _ui.SaveRole.OnPressed += _ => Save();
        _ui.RemoveRole.OnPressed += _ =>
        {
            _draft.RemoveAll(role => role.Job == Selected(_ui.Job, _jobs));
            ResetEditor();
        };
        _ui.Roster.OnTextChanged += _ => UpdateAccess();
        _ui.OpenRole.OnPressed += _ =>
        {
            _ui.Roster.Text = "";
            UpdateAccess();
        };
        _ui.Destination.OnItemSelected += _ => UpdateDestination();
    }

    private void ResetEditor()
    {
        if (_draft.Count > 0)
            Edit(_draft[0]);
        else
            NewRole();
        Render();
    }

    private void NewRole()
    {
        _ui.RoleOptions.CurrentTab = 0;
        Edit(new CMUOperationRole("", 1, "", 0, 0, "", "", CMUDeployment.Default, 0, 0));
        if (_ui.Pages.CurrentTab == 1)
            _ui.Search.GrabKeyboardFocus();
    }

    private void UpdateJob()
    {
        var job = Selected(_ui.Job, _jobs);
        _ui.Job.ToolTip = job;
        _ui.SaveRole.Disabled = job.Length == 0;
        _ui.RemoveRole.Disabled = _draft.All(role => role.Job != job);
    }

    private void UpdateDestination()
    {
        var place = _ui.Destination.SelectedId;
        _ui.Coords.Visible = place != 0;
        _ui.SpawnHelp.SetMessage(Loc.GetString(place switch
        {
            0 => "cmu-op-normal",
            1 => "cmu-op-planet",
            _ => "cmu-op-ship",
        }));
    }

    private string AccessLabel(string roster)
    {
        if (string.IsNullOrWhiteSpace(roster))
            return Loc.GetString("cmu-operation-available");
        var names = roster.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(id => _state.Players.FirstOrDefault(player => player.Id.ToString() == id)?.Name ?? id);
        return Loc.GetString("cmu-op-reserved", ("names", string.Join(", ", names)));
    }

    private void UpdateAccess()
    {
        _ui.Minutes.Editable = !string.IsNullOrWhiteSpace(_ui.Roster.Text);
        if (!_ui.Minutes.Editable)
            _ui.Minutes.Text = "0";
        _ui.Allowed.SetMessage(FormattedMessage.FromUnformatted(AccessLabel(_ui.Roster.Text)));
    }

    private void UpdateReview()
    {
        _ui.ReviewTitle.Text = Loc.GetString(_ui.Exclusive.Pressed ? "cmu-op-only" : "cmu-op-other",
            ("count", _draft.Sum(role => role.Slots)));
        _ui.ReviewBriefing.SetMessage(FormattedMessage.FromUnformatted(_ui.Briefing.Text));
        _ui.Review.Clear();
        foreach (var role in _draft)
        {
            var gear = role.Items.Length > 0 ? Loc.GetString("cmu-op-custom") :
                role.Gear.Length > 0 ? role.Gear : Loc.GetString("cmu-op-personal");
            var spawn = Loc.GetString($"cmu-operation-place-{(int) role.Destination}");
            if (role.Destination != CMUDeployment.Default)
                spawn += $" ({role.X}, {role.Y})";
            var details = $"{role.Slots} × {_catalog[role.Job]}  ·  {AccessLabel(role.Roster)}  ·  {gear}  ·  {spawn}  {role.Rank}";
            _ui.Review.AddItem(details).TooltipText = details;
        }
        var stale = _revision != _state.Revision;
        var unsaved = !_baseline.SequenceEqual(Fields());
        var changed = !_draft.SequenceEqual(_state.Roles) || _ui.Exclusive.Pressed != _state.Exclusive ||
            _ui.Briefing.Text.Trim() != _state.Briefing;
        var invalid = _draft.Count == 0 && (_ui.Exclusive.Pressed || _state.Pve);
        _ui.NextStep.SetMessage(Loc.GetString(!_state.Lobby ? "cmu-op-running" : stale ? "cmu-operation-stale" :
            unsaved ? "cmu-op-unsaved" : invalid ? "cmu-op-need-role" :
            changed ? "cmu-op-not-published" : "cmu-op-ready"));
        _ui.Publish.Disabled = !_state.Lobby || stale || unsaved || invalid || !changed || _publishing;
        _ui.Countdown.Disabled = !_state.Lobby || stale || unsaved || invalid || changed || _publishing;
    }
}
