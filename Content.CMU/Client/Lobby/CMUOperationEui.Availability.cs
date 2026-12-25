using System.Linq;
using Content.Shared.CMU14.Lobby;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui
{
    private DefaultWindow? _availability;

    private void OpenAvailability()
    {
        if (_availability != null)
        {
            _availability.MoveToFront();
            return;
        }

        var state = _state;
        var options = state.Options;
        var window = new DefaultWindow { Title = Loc.GetString("cmu-pve-controls"), MinSize = new(545, 485) };
        _availability = window;
        window.OnClose += () => _availability = null;
        var column = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, Margin = new Thickness(12), SeparationOverride = 9 };
        window.Contents.AddChild(column);
        var apply = new CMUActionButton { Text = Loc.GetString("cmu-pve-apply"), Primary = true, MinHeight = 34 };

        CheckBox[] Squads(string side, int mask)
        {
            var row = new BoxContainer { SeparationOverride = 9 };
            row.AddChild(new Label { Text = Loc.GetString("cmu-op-" + side), MinWidth = 85 });
            var picks = new CheckBox[3];
            for (var i = 0; i < picks.Length; i++)
            {
                picks[i] = new CheckBox { Text = Loc.GetString($"cmu-pve-{side}-{i}"), Pressed = (mask & (1 << i)) != 0 };
                row.AddChild(picks[i]);
            }
            column.AddChild(row);
            return picks;
        }

        static int Mask(CheckBox[] picks) => (picks[0].Pressed ? 1 : 0) | (picks[1].Pressed ? 2 : 0) | (picks[2].Pressed ? 4 : 0);

        column.AddChild(new Label { Text = Loc.GetString("cmu-pve-squad-pick"), StyleClasses = { "LabelHeading" } });
        var gov = Squads("gov", options.GovSquads);
        var op = Squads("op", options.OpSquads);
        foreach (var box in gov.Concat(op))
            box.OnToggled += _ => apply.Disabled = Mask(gov) == 0 || Mask(op) == 0;
        column.AddChild(new RichTextLabel { Text = Loc.GetString("cmu-pve-squad-hint"), MaxWidth = 480 });
        var late = new CheckBox { Text = Loc.GetString("cmu-pve-allow"), Pressed = options.LateJoin };
        column.AddChild(late);
        var choices = new Dictionary<string, CheckBox>();
        var roles = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 5 };
        column.AddChild(new ScrollContainer { HScrollEnabled = false, VerticalExpand = true, Children = { roles } });
        foreach (var role in state.Roles)
        {
            var label = TitleFor(role.Job, role.Platoon);
            var box = new CheckBox
            {
                Text = Short(label, 47), ToolTip = label, Pressed = !options.Closed.Contains(role.Job), Disabled = !late.Pressed,
            };
            choices.Add(role.Job, box);
            roles.AddChild(box);
        }
        late.OnToggled += args =>
        {
            foreach (var box in choices.Values)
                box.Disabled = !args.Pressed;
        };
        column.AddChild(new RichTextLabel { Text = Loc.GetString("cmu-pve-late-hint"), MaxWidth = 480 });
        apply.OnPressed += _ =>
        {
            SendMessage(new CMUOperationMessage(CMUOperationAction.SetAvailability)
            {
                Revision = state.Revision,
                Options = new CMUPveOptions
                {
                    Revision = options.Revision, GovSquads = Mask(gov), OpSquads = Mask(op), LateJoin = late.Pressed,
                    Closed = choices.Where(pair => !pair.Value.Pressed).Select(pair => pair.Key).ToList(),
                },
            });
            window.Close();
        };
        column.AddChild(apply);
        window.OpenCentered();
    }
}
