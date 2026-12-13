using Content.Shared.CMU14.Vehicle.Aev;
using Content.Shared.Hands.EntitySystems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Vehicle.Aev;

/// <summary>Keeps a firefighting line spraying for as long as its holder holds the mouse button down.</summary>
public sealed partial class CMUAevHoseInputSystem : EntitySystem
{
    // Faster than the nozzle's own use delay, so the server sets the pace and no burst is missed.
    private static readonly TimeSpan RequestInterval = TimeSpan.FromSeconds(0.1);

    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InputSystem _input = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private TimeSpan _nextRequest;

    public override void FrameUpdate(float frameTime)
    {
        if (_player.LocalEntity is not { } user ||
            _input.CmdStates.GetState(EngineKeyFunctions.Use) != BoundKeyState.Down ||
            _hands.GetActiveItem(user) is not { } nozzle ||
            !TryComp(nozzle, out CMUAevLineEndComponent? end) ||
            end.Kind != CMUAevLineKind.Hose)
        {
            return;
        }

        var now = _timing.RealTime;
        if (now < _nextRequest)
            return;

        var mouse = _eye.PixelToMap(_inputManager.MouseScreenPosition);
        if (mouse.MapId == MapId.Nullspace || mouse.MapId != Transform(user).MapID)
            return;

        _nextRequest = now + RequestInterval;
        var target = _transform.ToCoordinates(mouse);
        RaiseNetworkEvent(new CMUAevHoseSprayRequestEvent(GetNetEntity(nozzle), GetNetCoordinates(target)));
    }
}
