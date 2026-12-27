namespace Content.Shared._RMC14.Xenonids.Pheromones;

public abstract partial class SharedXenoPheromonesSystem
{
    public bool TryGetActivePheromoneInfo(
        EntityUid emitter,
        out XenoPheromones type,
        out float range,
        out float multiplier)
    {
        type = default;
        range = 0f;
        multiplier = 0f;

        if (!TryComp<XenoActivePheromonesComponent>(emitter, out var active) ||
            !TryComp<XenoPheromonesComponent>(emitter, out var phero))
        {
            return false;
        }

        type = active.Pheromones;
        range = phero.PheromonesRange;
        multiplier = phero.PheromonesMultiplier.Float();
        return true;
    }

    public void SetActivePheromones(EntityUid emitter, XenoPheromones type)
    {
        if (!TryComp<XenoPheromonesComponent>(emitter, out var phero))
            return;

        var active = EnsureComp<XenoActivePheromonesComponent>(emitter);
        active.Pheromones = type;
        Dirty(emitter, active);

        phero.NextPheromonesPlasmaUse = _timing.CurTime + _pheromonePlasmaUseDelay;
        Dirty(emitter, phero);
    }
}
