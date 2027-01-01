using Content.Shared._RMC14.Xenonids.HiveLeader;
using Content.Shared.CMU14.Xenonids.Queen; // CMU14
using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Xenonids.Pheromones;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
// CMU14: [Access(typeof(SharedXenoPheromonesSystem), typeof(HiveLeaderSystem))]
[Access(typeof(SharedXenoPheromonesSystem), typeof(HiveLeaderSystem), typeof(CMUQueenOvipositorAbilitySystem))] // CMU14
public sealed partial class XenoActivePheromonesComponent : Component
{
    public HashSet<Entity<XenoComponent>> Receivers = new();

    [DataField, AutoNetworkedField]
    public XenoPheromones Pheromones;
}
