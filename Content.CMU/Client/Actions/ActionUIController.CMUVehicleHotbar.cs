using Content.Shared.CMU14.Vehicle;

namespace Content.Client.UserInterface.Systems.Actions;

public sealed partial class ActionUIController
{
    /// <summary>Adds the player's actions marked for the vehicle hotbar, such as the AEV's driver actions.</summary>
    private void AddCMUVehicleHotbarActions(List<EntityUid?> desiredOrdered)
    {
        if (_actionsSystem == null)
            return;

        foreach (var action in _actionsSystem.GetClientActions())
        {
            if (EntityManager.HasComponent<CMUVehicleHotbarActionComponent>(action.Owner))
                AddVehicleAction(desiredOrdered, action.Owner);
        }
    }
}
