using Content.Client.Parallax;
using Content.Client.Viewport;
using Content.Shared.CMU14.Ship.Serica;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Ship.Serica;

public sealed partial class CMUSericaReentrySystem : EntitySystem
{
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;
    [Dependency] private IGameTiming _time = default!;

    private CMUSericaLandingOverlay _ground = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(new ReentryOverlay(EntityManager, _prototypes, _time));
        _overlays.AddOverlay(new CMUSericaCabinOverlay(EntityManager, _prototypes, _time, _tiles));
        _ground = new CMUSericaLandingOverlay(EntityManager, _prototypes, _time, _clyde);
        _overlays.AddOverlay(_ground);
        SubscribeLocalEvent<CMUSericaLandingFieldComponent, ComponentShutdown>(OnFieldRemoved);
    }

    private void OnFieldRemoved(Entity<CMUSericaLandingFieldComponent> field, ref ComponentShutdown args)
        => _ground.Remove(field.Owner);

    public override void Shutdown()
    {
        _overlays.RemoveOverlay<ReentryOverlay>();
        _overlays.RemoveOverlay<CMUSericaCabinOverlay>();
        _overlays.RemoveOverlay<CMUSericaLandingOverlay>();
        base.Shutdown();
    }

    internal static readonly ProtoId<ShaderPrototype> Reentry = "CMUSericaReentry";

    internal static void SetSky(ShaderInstance shader, CMUSericaDeckComponent deck, float elapsed, bool cabin)
    {
        shader.SetParameter("elapsed", elapsed);
        shader.SetParameter("launch", new System.Numerics.Vector2(
            deck.LastLaunch is { } launch ? elapsed - launch : -1f, deck.PortLaunch ? -1f : 1f));
        shader.SetParameter("cabin", cabin ? 1f : 0f);
    }

    // Share the parallax pass. The hull, other decks, characters and window frames
    // are drawn afterwards, so this can only color exposed sky.
    private sealed class ReentryOverlay : Overlay
    {
        private readonly IEntityManager _entities;
        private readonly IPrototypeManager _prototypes;
        private readonly IGameTiming _time;
        private ShaderInstance? _shader;

        public ReentryOverlay(IEntityManager entities, IPrototypeManager prototypes, IGameTiming time)
        {
            _entities = entities;
            _prototypes = prototypes;
            _time = time;
            ZIndex = ParallaxSystem.ParallaxZIndex + 1;
        }

        public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowWorld;

        protected override void Draw(in OverlayDrawArgs args)
        {
            if (args.Viewport.Eye is ScalingViewport.ZEye eye && eye.LowestDepth != eye.Depth)
                return;

            var query = _entities.EntityQueryEnumerator<CMUSericaDeckComponent, TransformComponent>();
            while (query.MoveNext(out var deck, out var transform))
            {
                if (transform.MapID != args.MapId || deck.Phase != CMUSericaPhase.Descending)
                    continue;

                var elapsed = (float)(_time.CurTime - deck.ApproachStarted).TotalSeconds;
                if (elapsed <= 0 || elapsed > CMUSericaState.ApproachSeconds + 1)
                    return;

                var box = args.WorldAABB;
                _shader ??= _prototypes.Index(Reentry).InstanceUnique();
                SetSky(_shader, deck, elapsed, false);
                _shader.SetParameter("origin", box.BottomLeft);
                _shader.SetParameter("span", box.Size);
                args.WorldHandle.UseShader(_shader);
                args.WorldHandle.DrawTextureRect(Texture.White, box);
                args.WorldHandle.UseShader(null);
                return;
            }
        }

        protected override void DisposeBehavior()
        {
            _shader?.Dispose();
            base.DisposeBehavior();
        }
    }
}
