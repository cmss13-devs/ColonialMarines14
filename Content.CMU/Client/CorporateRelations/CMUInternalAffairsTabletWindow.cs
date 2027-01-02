using System.Linq;
using System.Numerics;
using Content.Shared.CMU14.CorporateRelations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client.CMU14.CorporateRelations;

/// <summary>
///     The Internal Affairs tablet: the site's WY staff, each with their job beside their name,
///     filtered by name and department, with a button to suspend or reinstate them.
/// </summary>
public sealed class CMUInternalAffairsTabletWindow : DefaultWindow
{
    private static readonly Color JobColor = Color.FromHex("#b8b8b8");
    private static readonly Color DepartmentColor = Color.FromHex("#e3ce94");
    private static readonly Color SuspendedColor = Color.FromHex("#ff4e5e");

    public event Action<NetEntity, bool>? OnSetSuspended;

    private readonly LineEdit _search;
    private readonly OptionButton _department;
    private readonly BoxContainer _rows;
    private readonly List<string> _departments = new();
    private List<CMUInternalAffairsStaff> _staff = new();

    public CMUInternalAffairsTabletWindow()
    {
        Title = Loc.GetString("cmu-ia-tablet-title");
        MinSize = new Vector2(560, 420);
        SetSize = new Vector2(620, 480);

        _search = new LineEdit
        {
            PlaceHolder = Loc.GetString("cmu-ia-tablet-search"),
            HorizontalExpand = true,
        };
        _search.OnTextChanged += _ => Refresh();

        _department = new OptionButton { MinWidth = 180 };
        _department.OnItemSelected += args =>
        {
            _department.SelectId(args.Id);
            Refresh();
        };

        _rows = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 4,
        };

        var filters = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 8,
        };
        filters.AddChild(_search);
        filters.AddChild(_department);

        var scroll = new ScrollContainer
        {
            VerticalExpand = true,
            HScrollEnabled = false,
        };
        scroll.AddChild(_rows);

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
            Margin = new Thickness(6),
        };
        root.AddChild(filters);
        root.AddChild(scroll);
        Contents.AddChild(root);

        SetDepartments(new List<string>());
    }

    public void UpdateState(CMUInternalAffairsTabletBuiState state)
    {
        _staff = state.Staff;
        SetDepartments(_staff.Select(s => s.Department).Distinct().OrderBy(d => d).ToList());
        Refresh();
    }

    /// <summary>
    ///     Rebuilds the department list, keeping the current choice when it's still there.
    /// </summary>
    private void SetDepartments(List<string> departments)
    {
        var selected = SelectedDepartment();
        if (departments.SequenceEqual(_departments) && _department.ItemCount > 0)
            return;

        _departments.Clear();
        _departments.AddRange(departments);
        _department.Clear();
        _department.AddItem(Loc.GetString("cmu-ia-tablet-department-all"), 0);
        for (var i = 0; i < _departments.Count; i++)
            _department.AddItem(_departments[i], i + 1);

        var index = selected == null ? -1 : _departments.IndexOf(selected);
        _department.SelectId(index + 1);
    }

    private string? SelectedDepartment()
    {
        var id = _department.SelectedId;
        return id > 0 && id <= _departments.Count ? _departments[id - 1] : null;
    }

    private void Refresh()
    {
        _rows.RemoveAllChildren();
        var search = _search.Text.Trim();
        var department = SelectedDepartment();
        var shown = _staff
            .Where(s => department == null || s.Department == department)
            .Where(s => search.Length == 0 || s.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (shown.Count == 0)
        {
            _rows.AddChild(new Label { Text = Loc.GetString("cmu-ia-tablet-empty"), FontColorOverride = JobColor });
            return;
        }

        foreach (var staff in shown)
            _rows.AddChild(MakeRow(staff));
    }

    private Control MakeRow(CMUInternalAffairsStaff staff)
    {
        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 8,
        };

        // Name with the job beside it, the department under both.
        var who = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalExpand = true,
        };
        var nameLine = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 6,
        };
        nameLine.AddChild(new Label { Text = staff.Name });
        nameLine.AddChild(new Label { Text = $"({staff.Job})", FontColorOverride = JobColor });
        if (staff.Suspended)
            nameLine.AddChild(new Label { Text = Loc.GetString("cmu-ia-tablet-suspended"), FontColorOverride = SuspendedColor });

        who.AddChild(nameLine);
        who.AddChild(new Label { Text = staff.Department, FontColorOverride = DepartmentColor });
        row.AddChild(who);

        var button = new Button
        {
            Text = Loc.GetString(staff.Suspended ? "cmu-ia-tablet-reinstate" : "cmu-ia-tablet-suspend"),
            MinWidth = 100,
            VerticalAlignment = VAlignment.Center,
        };
        if (!staff.Suspended)
            button.AddStyleClass("ButtonColorRed");

        button.OnPressed += _ => OnSetSuspended?.Invoke(staff.Entity, !staff.Suspended);
        row.AddChild(button);
        return row;
    }
}
