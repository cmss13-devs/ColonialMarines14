using System.Linq;
using Content.Client._RMC14.Vendors;
using Content.Shared.CMU14.CIA;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.CIA;

public sealed class CMUCIACaseBui(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    private CMAutomatedVendorWindow? _window;
    private readonly Dictionary<string, CMAutomatedVendorEntry> _entries = new();

    protected override void Open()
    {
        base.Open();
        _entries.Clear();
        _window = this.CreateWindow<CMAutomatedVendorWindow>();
        _window.Title = EntMan.GetComponent<MetaDataComponent>(Owner).EntityName;
        _window.ReagentsContainer.Visible = false;
        _window.Search.PlaceHolder = Loc.GetString("cmu-vendor-search");
        _window.Search.OnTextChanged += _ => Filter();
        if (State is CMUCIACaseState data)
            UpdateState(data);
    }

    private static int Category(string id) => id switch
    {
        "CMPenClicky" or "CMPaper" or "CMUCIACarbon" or "CMClipboard" => 1,
        "CMUCIABaton" or "CMUCIADartGun" or "CMUCIACloth" or "CMUCIAPen" or "RMCHandcuffs" => 2,
        "AU14MagazinePistolM48A4" or "CMUCIADartMagazine" => 3,
        "ArmorHelmetM10" or "JumpsuitMarine" or "CMArmorM3Medium" or "CMArmorM3Light" or "CMArmorM3VLBallistics" => 5,
        _ when id.StartsWith("CMUCIAKey", StringComparison.Ordinal) => 6,
        _ when id.StartsWith("CMUCIAToken", StringComparison.Ordinal) => 7,
        _ => 4,
    };

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (state is not CMUCIACaseState data || _window == null)
            return;

        _window.PointsLabel.Text = Loc.GetString("cmu-cia-points", ("current", data.Points), ("limit", data.Capacity));
        if (_entries.Count != data.Goods.Count || data.Goods.Keys.Any(id => !_entries.ContainsKey(id)))
        {
            _entries.Clear();
            _window.Sections.ReleaseChildren();
            var sprites = EntMan.System<SpriteSystem>();
            foreach (var group in data.Goods.Keys.GroupBy(Category).OrderBy(g => g.Key))
            {
                var section = new CMAutomatedVendorSection();
                var title = new FormattedMessage();
                title.AddText(Loc.GetString($"cmu-cia-section-{group.Key}"));
                section.Label.SetMessage(title);
                _window.Sections.AddChild(section);
                foreach (var id in group)
                {
                    var item = _prototypes.Index<EntityPrototype>(id);
                    var row = new CMAutomatedVendorEntry();
                    row.Texture.Textures = sprites.GetPrototypeTextures(item).Select(t => t.Default).ToList();
                    row.Stock.Visible = false;
                    row.Panel.Button.TextLabel.Text = item.Name;
                    row.TooltipLabel.ToolTip = item.Description;
                    row.TooltipLabel.TooltipDelay = 0;
                    row.Panel.Button.OnPressed += _ => SendMessage(new CMUCIAVendMessage(id));
                    section.Entries.AddChild(row);
                    _entries.Add(id, row);
                }
            }
        }

        foreach (var (id, price) in data.Goods)
        {
            _entries[id].Amount.Text = price.ToString();
            _entries[id].Panel.Button.Disabled = price > data.Points;
        }
        Filter();
    }

    private void Filter()
    {
        if (_window == null)
            return;
        var text = _window.Search.Text.Trim();
        foreach (var section in _window.Sections.Children.OfType<CMAutomatedVendorSection>())
        {
            var any = false;
            foreach (var row in section.Entries.Children.OfType<CMAutomatedVendorEntry>())
            {
                row.Visible = row.Panel.Button.TextLabel.Text?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true;
                any |= row.Visible;
            }
            section.Visible = any;
        }
    }
}
