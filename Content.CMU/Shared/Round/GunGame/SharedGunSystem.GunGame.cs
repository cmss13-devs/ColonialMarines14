using Content.Shared.CMU14.Round.GunGame;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    private bool TryDiscardGunGameCasing(EntityUid cartridge, EntityUid? user, bool fired)
    {
        // The shooter's HUD component is present on the server and the predicting owner.
        // A shot can be predicted before the server replicates Spent. Manual ejection
        // must still return live rounds, including those in a partially used cylinder.
        if (!HasComp<CMUGunGameComponent>(user) ||
            !fired && (!TryComp<CartridgeAmmoComponent>(cartridge, out var ammo) || !ammo.Spent))
            return false;

        // Shoot still reads the cartridge after ejection. The client already disposes
        // of its predicted ammo and must never delete a server-owned entity.
        if (_netManager.IsServer)
            QueueDel(cartridge);

        return true;
    }
}
