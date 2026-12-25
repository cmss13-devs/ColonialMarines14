using System.Linq;
using Content.Shared.Clothing;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private const int PveTabIndex = 10;

    private void ConfigureJobLoadout(JobPrototype job, Button loadoutButton)
    {
        var (loadoutKey, loadoutProto) = LoadoutSystem.GetJobLoadoutInfo(job.ID, _prototypeManager);
        if (loadoutProto == null)
        {
            loadoutButton.Disabled = true;
        }
        else
        {
            loadoutButton.OnPressed += _ =>
            {
                RoleLoadout? loadout = null;
                if (Profile?.Loadouts.TryGetValue(loadoutKey, out var existing) == true)
                    loadout = existing.Clone();

                if (loadout == null)
                {
                    loadout = new RoleLoadout(loadoutProto.ID);
                    loadout.SetDefault(Profile, _playerManager.LocalSession, _prototypeManager);
                }

                OpenLoadout(job, loadout, loadoutProto);
            };
        }
    }

    private void ConfigureJobRank(JobPrototype job, Button rankButton)
    {
        var rankEntry = BuildRankPreferenceJobEntry(job);
        rankButton.Disabled = rankEntry == null;
        rankButton.OnPressed += _ => OpenRankPreferenceWindowForJob(job, rankEntry);
    }

    private void RefreshPveRoles()
    {
        var board = EventAccess.Board;
        var pve = board is { Pve: true };
        TabContainer.SetTabVisible(PveTabIndex, pve);
        for (var i = InsurgencyTabIndex; i <= ForceOnForceTabIndex; i++)
            TabContainer.SetTabVisible(i, !pve);
        if (pve && TabContainer.CurrentTab is >= InsurgencyTabIndex and <= ForceOnForceTabIndex)
            TabContainer.CurrentTab = PveTabIndex;
        else if (!pve && TabContainer.CurrentTab == PveTabIndex)
            TabContainer.CurrentTab = 0;

        PveJobs.RemoveAllChildren();
        if (board is not { Pve: true })
            return;

        PveTitle.Text = Loc.GetString("cmu-pve-title", ("count", board.Roles.Sum(r => r.Slots)));
        PveBriefing.Visible = board.Briefing.Length != 0;
        PveBriefing.SetMessage(FormattedMessage.FromUnformatted(board.Briefing));
        ClearPveChoice.Disabled = board.Selected == null;
        foreach (var role in board.Roles)
        {
            if (_prototypeManager.TryIndex<JobPrototype>(role.Job, out var job))
                AddPveRole(job, role, board.Selected == role.Job);
        }
    }

    private void AddPveRole(JobPrototype job, CMUOperationListing role, bool selected)
    {
        var allowed = _requirements.IsAllowed(job, Profile, out var reason) && !role.Locked;
        var card = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 3 };
        var name = Loc.GetString("cmu-pve-role", ("name", job.LocalizedName), ("count", role.Slots),
            ("place", Loc.GetString($"cmu-operation-place-{(int) role.Destination}")));
        card.AddChild(new Label { Text = name, ToolTip = job.ID, ClipText = true });
        var row = new BoxContainer { SeparationOverride = 5 };
        var choose = new Button
        {
            Text = Loc.GetString(!allowed ? "cmu-operation-locked" : selected ? "cmu-operation-selected" :
                role.Reserved ? "cmu-pve-accept" : "cmu-pve-choose"),
            Disabled = !allowed || selected,
            HorizontalExpand = true,
        };
        choose.OnPressed += _ => EventAccess.ChooseOperationRole(role.Job);
        row.AddChild(choose);
        var gear = new Button { Text = Loc.GetString("loadout-window") };
        if (role.PersonalGear)
        {
            ConfigureJobLoadout(job, gear);
            if (gear.Disabled)
                gear.Text = Loc.GetString("cmu-pve-standard");
        }
        else
        {
            gear.Text = Loc.GetString("cmu-pve-gm-kit");
            gear.Disabled = true;
        }
        row.AddChild(gear);
        var rank = new Button { Text = Loc.GetString("cmu14-rank-preference-button") };
        if (role.Rank.Length == 0)
            ConfigureJobRank(job, rank);
        else
        {
            rank.Text = Loc.GetString("cmu-pve-gm-rank");
            rank.ToolTip = role.Rank;
            rank.Disabled = true;
        }
        row.AddChild(rank);
        card.AddChild(row);
        if (!allowed)
        {
            var why = new RichTextLabel();
            why.SetMessage(role.Locked ? FormattedMessage.FromUnformatted(Loc.GetString(
                role.Reserved ? "cmu-pve-reserved" : "cmu-pve-requirements", ("minutes", role.PlayMinutes))) : reason!);
            card.AddChild(why);
        }
        CrtLobbyTheme.Apply(card);
        PveJobs.AddChild(card);
    }
}
