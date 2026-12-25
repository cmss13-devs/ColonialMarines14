using Content.Server.Atmos.Rotting;
using Content.Shared._RMC14.Medical.Unrevivable;
using Content.Shared._RMC14.Suicide;
using Content.Shared.Administration;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Traits.Assorted;
using Robust.Shared.Console;

namespace Content.Server.CMU14.Medical;

[AnyCommand]
public sealed class CMUPermadieCommand : IConsoleCommand
{
    public string Command => "permadie";
    public string Description => Loc.GetString("cmu-permadie-description");
    public string Help => Loc.GetString("cmu-permadie-help");

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args is not ["confirm"])
        {
            shell.WriteLine(Help);
            return;
        }

        var entities = IoCManager.Resolve<IEntityManager>();
        if (shell.Player is not { AttachedEntity: { } body } player ||
            !entities.System<SharedMindSystem>().TryGetMind(player.UserId, out _, out var mind) ||
            mind.OwnedEntity != body ||
            !entities.System<CMUPermadieSystem>().TryPermadie(body))
        {
            shell.WriteError(Loc.GetString("cmu-permadie-invalid"));
            return;
        }

        shell.WriteLine(Loc.GetString("cmu-permadie-done"));
    }
}

public sealed partial class CMUPermadieSystem : EntitySystem
{
    [Dependency] private MobStateSystem _state = default!;
    [Dependency] private RMCUnrevivableSystem _revival = default!;
    [Dependency] private RottingSystem _rotting = default!;
    [Dependency] private ISharedAdminLogManager _admin = default!;

    public bool TryPermadie(EntityUid body)
    {
        if (!_state.IsCritical(body) && !_state.IsDead(body))
            return false;

        _admin.Add(LogType.RMCSuicide, LogImpact.High, $"{ToPrettyString(body)} chose permanent death.");
        EnsureComp<RMCHasSuicidedComponent>(body);
        if (!_state.IsDead(body))
            _state.ChangeMobState(body, MobState.Dead);

        if (TerminatingOrDeleted(body))
            return true;

        // Keep any hosted larva alive. Some species have no RMC revival timer.
        _revival.MakeUnrevivable(body, killLarva: false);
        var blocked = EnsureComp<UnrevivableComponent>(body);
        blocked.Cloneable = false;
        blocked.FromRevivalTimer = false;
        Dirty(body, blocked);
        _rotting.StartPermanentRot(body);
        return true;
    }
}
