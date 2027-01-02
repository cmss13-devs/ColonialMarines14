using System.Numerics;
using Content.Client.CMU14.Fighter;
using Content.Shared.CMU14.Atmos;
using Content.Shared.CMU14.Ship.Serica;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using SixLabors.ImageSharp.PixelFormats;
using static Content.Shared.CMU14.Ship.Serica.CMUSericaLandingFieldComponent;

namespace Content.Client.CMU14.Ship.Serica;

/// <summary>
/// Project the well deck onto the colony floor. The silhouette, jet wash and
/// contact wave share one draw below characters, structures and the FOV mask.
/// </summary>
internal sealed class CMUSericaLandingOverlay(
    IEntityManager entities, IPrototypeManager prototypes, IGameTiming time, IClyde clyde) : Overlay
{
    private static readonly ProtoId<ShaderPrototype> Landing = "CMUSericaLanding";
    private static readonly Vector2 Extents = new(CMUSericaState.HalfWidth + 16, CMUSericaState.HalfHeight + 16);
    private readonly SharedTransformSystem _transform = entities.System<SharedTransformSystem>();
    private readonly Dictionary<EntityUid, OwnedTexture> _masks = new();
    private ShaderInstance? _shader;

    private FighterParticleBatch? _mist;
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities | OverlaySpace.WorldSpaceBelowFOV;

    protected override void Draw(in OverlayDrawArgs args)
    {
        var foreground = args.Space == OverlaySpace.WorldSpaceBelowFOV;
        if (foreground)
        {
            _mist?.Clear();
            DrawCondensation(args);
        }

        var query = entities.EntityQueryEnumerator<CMUSericaLandingFieldComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var field, out var xform))
        {
            if (xform.MapID != args.MapId || field.Hull.Length == 0)
                continue;

            var center = _transform.GetWorldPosition(xform);
            var bounds = new Box2(center - Extents, center + Extents);
            if (!args.WorldAABB.Intersects(bounds))
                continue;

            var age = (float)(time.CurTime - field.Started).TotalSeconds;
            if (age < 0 || field.Touchdown && age >= DissipationSeconds)
                continue;

            var seconds = field.Touchdown ? age : Math.Min(0, age - CMUSericaState.ApproachSeconds);
            if (foreground)
            {
                if (seconds > -8)
                    DrawDownwash(args, center, seconds);
                continue;
            }

            if (!_masks.TryGetValue(uid, out var mask))
            {
                using var image = BuildMask(field.Hull);
                mask = clyde.LoadTextureFromImage(image, "Serica landing", new TextureLoadParameters
                {
                    Srgb = false,
                    SampleParameters = new TextureSampleParameters { Filter = true, WrapMode = TextureWrapMode.None },
                });
                _masks.Add(uid, mask);
            }

            _shader ??= prototypes.Index(Landing).InstanceUnique();
            _shader.SetParameter("span", bounds.Size);
            _shader.SetParameter("remaining", Math.Max(0, -seconds));
            _shader.SetParameter("contact", field.Touchdown ? age / DissipationSeconds : -1f);
            args.WorldHandle.UseShader(_shader);
            args.WorldHandle.DrawTextureRect(mask, bounds);
            args.WorldHandle.UseShader(null);
        }

        if (foreground)
            _mist?.Draw(args.WorldHandle, (float)time.CurTime.TotalSeconds);
    }

    // Time-based particles keep the same phase on late join, without networking
    // each puff. Reverse thrust blows steam and grit away from the centerline.
    private void DrawDownwash(in OverlayDrawArgs args, Vector2 center, float seconds)
    {
        var view = args.WorldAABB.Enlarged(14);
        var thrust = Math.Clamp((seconds + 8) / 6, 0, 1);
        var fade = 1 - Math.Clamp(seconds / DissipationSeconds, 0, 1);
        for (var n = 0; n < Nozzles.Length; n++)
        {
            var origin = center + Nozzles[n] + new Vector2(0.5f);
            if (!view.Contains(origin))
                continue;
            _mist ??= new FighterParticleBatch();
            var facing = MathF.Atan2(Nozzles[n].Y, Nozzles[n].X);
            for (var i = 0; i < 18; i++)
            {
                var seed = i * 0.618034f + n * 0.171f;
                var age = seed + Math.Min(seconds, 0) * (0.54f + i % 4 * 0.07f);
                age -= MathF.Floor(age);
                var angle = facing + MathF.Sin(seed * 23) * 1.34f;
                var dir = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                var radius = (0.7f + age * (6 + i % 4)) * thrust + (1 - fade * fade) * 7;
                var pos = origin + dir * radius;
                var alpha = age * (1 - age) * thrust * fade;
                var size = 0.28f + age * 1.27f + (1 - fade);
                _mist.Mote(pos, new Vector2(size, size * 0.68f),
                    new Color(0.91f, 0.81f, 0.68f, alpha * 0.84f), angle, true, seed);
                if (i % 2 == 0)
                    _mist.Trail(pos, pos + dir * (0.19f + age * 0.39f), 0.043f,
                        new Color(1f, 0.76f, 0.4f, alpha * 1.86f));
            }
        }
    }

    // Follow the three entry fronts and final braking load, using
    // real vent positions on the visible deck. No gas is added to the room.
    private void DrawCondensation(in OverlayDrawArgs args)
    {
        var decks = entities.EntityQueryEnumerator<CMUSericaDeckComponent, TransformComponent>();
        while (decks.MoveNext(out var grid, out var deck, out var xform))
        {
            if (xform.MapID != args.MapId || deck.Phase != CMUSericaPhase.Descending)
                continue;
            var elapsed = (float)(time.CurTime - deck.ApproachStarted).TotalSeconds;
            var pulse = CMUSericaCabinOverlay.PressureAge(elapsed, Vector2.Zero);
            if (pulse is < -2 or > 4)
                continue;

            var view = args.WorldAABB.Enlarged(2);
            var vents = entities.EntityQueryEnumerator<CMULifeSupportVentComponent, TransformComponent>();
            while (vents.MoveNext(out _, out var vent))
            {
                if (vent.GridUid != grid)
                    continue;
                var p = vent.LocalPosition;
                var age = CMUSericaCabinOverlay.PressureAge(elapsed, p) / 1.8f;
                if (age is <= 0 or >= 1)
                    continue;
                var origin = _transform.GetWorldPosition(vent);
                if (!view.Contains(origin))
                    continue;
                _mist ??= new FighterParticleBatch();
                var braking = elapsed > 170;
                for (var i = 0; i < (braking ? 10 : 6); i++)
                {
                    var angle = p.X + i * 2.4f;
                    var drift = new Vector2(MathF.Cos(angle), MathF.Sin(angle) - 0.65f);
                    var size = (0.26f + age) * (0.56f + i * 0.09f);
                    var alpha = age * (1 - age);
                    var tint = braking
                        ? new Color(1f, 0.79f, 0.51f, alpha * 0.93f)
                        : new Color(0.76f, 0.89f, 1f, alpha * 0.84f);
                    _mist.Mote(origin + drift * (age * 0.95f), new Vector2(size, size * 0.68f),
                        tint, angle, true, p.Y + i);
                }
            }
        }
    }

    // Two samples per tile, linear filtered. Red is signed distance to the
    // outside edge, green is distance to the nearest thruster, blue is noise.
    // Bake once per approach so no hull or nozzle loops run in the fragment shader.
    internal static SixLabors.ImageSharp.Image<Rgba32> BuildMask(Box2i[] rows)
    {
        const int scale = 2;
        var w = (int)Extents.X * 2 * scale;
        var h = (int)Extents.Y * 2 * scale;
        var inside = new bool[w * h];
        foreach (var row in rows)
        {
            var left = Math.Clamp(w / 2 + row.Left * scale, 0, w);
            var right = Math.Clamp(w / 2 + row.Right * scale, 0, w);
            var top = Math.Max(0, h / 2 - row.Top * scale);
            var bottom = Math.Min(h, h / 2 - row.Bottom * scale);
            for (var y = top; y < bottom; y++)
                Array.Fill(inside, true, y * w + left, right - left);
        }

        // Two chamfer sweeps propagate distance from the border, including
        // recessed ramp mouths. Tile centers sit half a sample from the edge.
        var distance = new float[w * h];
        Array.Fill(distance, 16 * scale);
        for (var i = 0; i < distance.Length; i++)
            Propagate(i, 1);
        for (var i = distance.Length - 1; i >= 0; i--)
            Propagate(i, -1);

        void Propagate(int i, int direction)
        {
            var x = i % w;
            var y = i / w;
            if (x == 0 || x == w - 1 || y == 0 || y == h - 1)
                return;
            var a = i - direction;
            var b = i - direction * w;
            if (inside[i] != inside[a] || inside[i] != inside[b])
                distance[i] = 0.5f;
            else
                distance[i] = Math.Min(distance[i], Math.Min(1 + Math.Min(distance[a], distance[b]),
                    1.414214f + Math.Min(distance[b - 1], distance[b + 1])));
        }

        var map = new SixLabors.ImageSharp.Image<Rgba32>(w, h);
        var noise = new Random(1304);
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = y * w + x;
            var edge = distance[i] / scale * (inside[i] ? -1 : 1);
            var p = new Vector2(x + 0.5f - w / 2, h / 2 - y - 0.5f) / scale - new Vector2(0.5f);
            var jet = 16f * 16f;
            foreach (var offset in Nozzles)
                jet = Math.Min(jet, Vector2.DistanceSquared(p, offset));
            map[x, y] = new Rgba32(0.5f + edge / 32, MathF.Sqrt(jet) / 16, noise.NextSingle(), 1f);
        }
        return map;
    }

    public void Remove(EntityUid uid)
    {
        if (_masks.Remove(uid, out var mask))
            mask.Dispose();
    }

    protected override void DisposeBehavior()
    {
        foreach (var mask in _masks.Values)
            mask.Dispose();
        _masks.Clear();
        _mist?.Dispose();
        _shader?.Dispose();
        base.DisposeBehavior();
    }
}
