using Content.Client.Lobby.UI;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Roles;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUEventAccessSystem
{
    private CMUOperationBoard? _board;
    private DefaultWindow? _boardWindow;
    public CMUOperationBoard? Board => _board;
    public bool HasOperation => _board != null;

    internal List<LobbyHighJobPreviewEntry>? PvePreview()
    {
        if (_board is not { Pve: true })
            return null;
        if (_board.Selected is { } selected && _prototypes.TryIndex<JobPrototype>(selected, out var job))
        {
            // A collection expression here emits CollectionsMarshal.SetCount, unavailable in the client sandbox.
            return new List<LobbyHighJobPreviewEntry> { new(job, new[] { Loc.GetString("cmu-pve-tab") }) };
        }
        return [];
    }

    private void OnBoard(CMUOperationBoard board)
    {
        _board = !board.Pve && board.Roles.Count == 0 && board.Briefing.Length == 0 ? null : board;
        if (_board == null)
            _boardWindow?.Close();
        else if (_boardWindow != null)
            RenderBriefing();
        _requirements.RefreshEventAccess();
        Updated?.Invoke();
    }

    public void ChooseOperationRole(string? job) => RaiseNetworkEvent(new CMUChooseOperationRole(job));

    public void OpenBriefing()
    {
        if (_board == null)
            return;
        if (_boardWindow != null)
        {
            _boardWindow.MoveToFront();
            return;
        }
        _boardWindow = new DefaultWindow { Title = Loc.GetString("cmu-operation-board"), MinSize = new(590, 430) };
        _boardWindow.OnClose += () => _boardWindow = null;
        RenderBriefing();
        _boardWindow.OpenCentered();
    }

    private void RenderBriefing()
    {
        if (_boardWindow == null || _board == null)
            return;
        _boardWindow.Contents.RemoveAllChildren();
        var column = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 8 };
        _boardWindow.Contents.AddChild(column);
        var briefing = new RichTextLabel { MaxWidth = 550 };
        briefing.SetMessage(FormattedMessage.FromUnformatted(_board.Briefing));
        column.AddChild(briefing);
        var help = new RichTextLabel { MaxWidth = 550 };
        help.SetMessage(Loc.GetString(_board.Exclusive ? "cmu-operation-limited" : "cmu-operation-open"));
        column.AddChild(help);
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        var roles = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true };
        scroll.AddChild(roles);
        column.AddChild(scroll);
        foreach (var role in _board.Roles)
        {
            if (!_prototypes.TryIndex<JobPrototype>(role.Job, out var job))
                continue;
            var selected = _board.Selected == role.Job;
            var button = new Button
            {
                Text = Loc.GetString("cmu-operation-entry", ("count", role.Slots), ("name", job.LocalizedName),
                    ("side", job.RoundSide.ToString()), ("minutes", role.PlayMinutes),
                    ("status", Loc.GetString(role.Locked ? "cmu-operation-locked" : selected ?
                        "cmu-operation-selected" : role.Reserved ? "cmu-operation-invited" : "cmu-operation-available"))),
                ToolTip = job.ID,
                Disabled = role.Locked || selected,
            };
            button.OnPressed += _ => ChooseOperationRole(role.Job);
            roles.AddChild(button);
        }
        var clear = new Button { Text = Loc.GetString("cmu-operation-preferences"), Disabled = _board.Selected == null };
        clear.OnPressed += _ => ChooseOperationRole(null);
        column.AddChild(clear);
    }
}
