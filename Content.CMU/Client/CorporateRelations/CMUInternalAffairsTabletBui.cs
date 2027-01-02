using Content.Shared.CMU14.CorporateRelations;
using Robust.Client.UserInterface;

namespace Content.Client.CMU14.CorporateRelations;

public sealed class CMUInternalAffairsTabletBui(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private CMUInternalAffairsTabletWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<CMUInternalAffairsTabletWindow>();
        _window.OnSetSuspended += (target, suspend) => SendMessage(new CMUInternalAffairsSetSuspendedBuiMsg(target, suspend));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (_window == null || state is not CMUInternalAffairsTabletBuiState s)
            return;

        _window.UpdateState(s);
    }
}
