using System.Numerics;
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

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    protected override void Draw(in OverlayDrawArgs args)
    {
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
        _shader?.Dispose();
        base.DisposeBehavior();
    }
}
