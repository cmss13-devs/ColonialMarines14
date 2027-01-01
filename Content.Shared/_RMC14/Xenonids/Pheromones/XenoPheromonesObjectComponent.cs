using Robust.Shared.GameStates;
using Content.Shared.CMU14.Xenonids.Queen; // CMU14

namespace Content.Shared._RMC14.Xenonids.Pheromones;

// Component for adding pheromones to objects, e.g. spore resin fruit
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
// CMU14: [Access(typeof(SharedXenoPheromonesSystem))]
[Access(typeof(SharedXenoPheromonesSystem), typeof(CMUQueenOvipositorAbilitySystem))] // CMU14
public sealed partial class XenoPheromonesObjectComponent : Component
{
    [DataField, AutoNetworkedField]
    public XenoPheromones Pheromones = XenoPheromones.Recovery;
}
