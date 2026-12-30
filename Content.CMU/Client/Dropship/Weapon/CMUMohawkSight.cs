using System.Numerics;
using Content.Client.Viewport;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Dropship.Weapon;
using Content.Shared.Coordinates.Helpers;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._RMC14.Dropship.Weapon;

/// <summary>The M90 uses the selected mark's camera. Panning the camera does not extend the firing area.</summary>
public sealed class CMUMohawkSight : Control
{
    private static readonly Color Panel = Color.FromHex("#091614ED");
    private static readonly Color Green = Color.FromHex("#80F7AC");
    private static readonly Color Amber = Color.FromHex("#FFC864");
    private static readonly Color Track = Color.FromHex("#566865");

    private readonly IEntityManager _entities;
    private readonly EntityUid _console;
    private readonly ScalingViewport _viewport;
    private readonly bool _first;
    private readonly Action<BoundUserInterfaceMessage> _send;
    private readonly SharedTransformSystem _transform;
    private readonly DropshipWeaponSystem _weapons;
    private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();
    private readonly IInputManager _input = IoCManager.Resolve<IInputManager>();
    private readonly Label _prompt = new()
    {
        MouseFilter = MouseFilterMode.Ignore,
        HorizontalAlignment = HAlignment.Center,
        VerticalAlignment = VAlignment.Top,
        Margin = new Thickness(0, 4),
    };

    private readonly Label _ammo = new()
    {
        MouseFilter = MouseFilterMode.Ignore,
        HorizontalAlignment = HAlignment.Center,
        VerticalAlignment = VAlignment.Bottom,
        Margin = new Thickness(0, 4),
    };

    private int _rounds = -1;
    private string? _promptKey;
    private NetEntity? _mark;
    private EntityCoordinates _origin;
    private Vector2i _limit;

    public CMUMohawkSight(IEntityManager entities, EntityUid console, ScalingViewport viewport, bool first,
        Action<BoundUserInterfaceMessage> send)
    {
        _entities = entities;
        _console = console;
        _viewport = viewport;
        _first = first;
        _send = send;
        _transform = entities.System<SharedTransformSystem>();
        _weapons = entities.System<DropshipWeaponSystem>();
        MouseFilter = MouseFilterMode.Stop;
        RectClipContent = HorizontalExpand = VerticalExpand = true;
        AddChild(_prompt);
        AddChild(_ammo);
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        if (_entities.TryGetComponent(_console, out DropshipTerminalWeaponsComponent? terminal) &&
            terminal.Target is { } target && target == terminal.CameraTarget &&
            _weapons.TryGetTargetEye((_console, terminal), target, out var eyeId) &&
            _entities.TryGetComponent(eyeId, out EyeComponent? eye))
        {
            _viewport.Eye = eye.Eye;
            _mark = _entities.GetNetEntity(target);
            _origin = _transform.GetMoverCoordinates(target).SnapToGrid(_entities);
            _limit = terminal.OffsetLimit;
            return;
        }

        _viewport.Eye = null;
        _mark = null;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        // The remote eye can enter PVS after the console state has already arrived.
        UpdateCamera();
        if (!_entities.TryGetComponent(_console, out DropshipTerminalWeaponsComponent? terminal))
            return;

        var screen = _first ? terminal.ScreenOne : terminal.ScreenTwo;
        if (!_entities.TryGetEntity(screen.Weapon, out var weapon) ||
            !_entities.TryGetComponent(weapon, out DropshipWeaponComponent? mount))
            return;

        var rounds = _weapons.GetWeaponRounds((weapon.Value, mount));
        if (rounds != _rounds)
        {
            _rounds = rounds;
            _ammo.Text = Loc.GetString("cmu-mohawk-aim-ammo", ("rounds", rounds));
        }

        string key;
        if (_entities.TryGetComponent(_console, out CMUMohawkAimComponent? aim))
            key = aim.First == _first ? "cmu-mohawk-aim-time" : "cmu-mohawk-aim-busy";
        else if (_mark == null)
            key = "cmu-mohawk-aim-mark";
        else if (!_entities.System<SharedDropshipSystem>().TryGetGridDropship(_console, out var ship) ||
                 !_entities.HasComponent<DropshipInFlyByComponent>(ship.Owner))
            key = "cmu-mohawk-aim-flyby";
        else if (_timing.CurTime < mount.NextFireAt)
            key = "cmu-mohawk-aim-cooldown";
        else
            key = "cmu-mohawk-aim-pick";

        if (_promptKey != key)
        {
            _promptKey = key;
            _prompt.Text = Loc.GetString(key);
        }
    }

    private bool TryOffset(Vector2 pixel, out Vector2i offset)
    {
        offset = default;
        if (_mark == null)
            return false;

        var map = _viewport.PixelToMap(pixel);
        if (map.MapId != _transform.ToMapCoordinates(_origin).MapId)
            return false;

        var delta = _transform.ToCoordinates(_origin.EntityId, map).Position - _origin.Position;
        offset = new Vector2i((int) MathF.Floor(delta.X + 0.5f), (int) MathF.Floor(delta.Y + 0.5f));
        return Math.Abs(offset.X) <= _limit.X && Math.Abs(offset.Y) <= _limit.Y;
    }

    protected override void KeyBindDown(GUIBoundKeyEventArgs args)
    {
        base.KeyBindDown(args);
        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        args.Handle();
        if (_entities.TryGetComponent(_console, out CMUMohawkAimComponent? aim))
        {
            if (aim.First == _first)
                _send(new CMUMohawkTriggerMsg(aim.Id));
            return;
        }

        if (_mark is { } mark && TryOffset(_input.MouseScreenPosition.Position, out var offset))
            _send(new CMUMohawkAimMsg(_first, mark, offset));
    }

    private Vector2 Pixel(EntityCoordinates point)
    {
        return _viewport.WorldToScreen(_transform.ToMapCoordinates(point).Position) - GlobalPixelPosition;
    }

    protected override void Draw(DrawingHandleScreen handle)
    {
        var scale = UIScale;
        var width = PixelWidth;
        var active = _entities.TryGetComponent(_console, out CMUMohawkAimComponent? aim) && aim.First == _first;
        if (_mark != null)
        {
            var x = new Vector2(_limit.X + 0.5f, 0);
            var y = new Vector2(0, _limit.Y + 0.5f);
            var a = Pixel(_origin.Offset(-x - y));
            var b = Pixel(_origin.Offset(x - y));
            var c = Pixel(_origin.Offset(x + y));
            var d = Pixel(_origin.Offset(-x + y));
            handle.DrawLine(a, b, Green);
            handle.DrawLine(b, c, Green);
            handle.DrawLine(c, d, Green);
            handle.DrawLine(d, a, Green);

            if (active)
                DrawReticle(handle, Pixel(aim!.Point), Amber);
            else if (aim == null && TryOffset(_input.MouseScreenPosition.Position, out var offset))
                DrawReticle(handle, Pixel(_origin.Offset(offset)), Green);
        }

        handle.DrawRect(new UIBox2(0, 0, width, (active ? 56 : 30) * scale), Panel);
        handle.DrawRect(new UIBox2(0, PixelHeight - 30 * scale, width, PixelHeight), Panel);
        if (!active)
            return;

        var elapsed = _timing.CurTime - aim!.StartedAt;
        var left = 16 * scale;
        float Position(TimeSpan t) => left + (width - left * 2) * (float) Math.Clamp(t / CMUMohawkAimComponent.Sweep, 0, 1);
        var start = Position(aim.WindowStart);
        var end = Position(aim.WindowStart + CMUMohawkAimComponent.Window);
        var needle = Position(elapsed);
        handle.DrawRect(new UIBox2(left, 34 * scale, width - left, 44 * scale), Track);
        handle.DrawRect(new UIBox2(start, 30 * scale, end, 48 * scale), Green);
        handle.DrawRect(new UIBox2(needle - 3 * scale, 27 * scale, needle + 3 * scale, 51 * scale), Color.Black);
        handle.DrawRect(new UIBox2(needle - scale, 27 * scale, needle + scale, 51 * scale), Color.White);
    }

    private void DrawReticle(DrawingHandleScreen handle, Vector2 point, Color color)
    {
        handle.DrawCircle(point, 8 * UIScale, color, false);
        DrawAxis(Vector2.UnitX);
        DrawAxis(Vector2.UnitY);

        void DrawAxis(Vector2 axis)
        {
            handle.DrawLine(point + axis * 4 * UIScale, point + axis * 13 * UIScale, color);
            handle.DrawLine(point - axis * 4 * UIScale, point - axis * 13 * UIScale, color);
        }
    }
}
