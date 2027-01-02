using Content.Client._RMC14.Flora;
using Content.Client._RMC14.VentCrawl;
using Content.Client.CMU14.Dropship.TacticalLand;
using Content.Client.Decals;
using Content.Client.Decals.Overlays;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Flora;
using Content.Shared.CMU14.Dropship.TacticalLand;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.IntegrationTests.CMU14.Performance;

[TestFixture]
public sealed class CMUSpriteBatchTest : GameTest
{
    [Test]
    public async Task EmptyOverlaysLeaveTheBatchAndRejoinOnDemand()
    {
        await Client.WaitAssertion(() =>
        {
            var overlays = Client.ResolveDependency<IOverlayManager>();
            var roof = overlays.GetOverlay<MohawkApproachRoofOverlay>();
            var border = overlays.GetOverlay<MohawkLandingBorderOverlay>();
            var hover = overlays.GetOverlay<DropshipTacticalHoverOverlay>();
            var grass = overlays.GetOverlay<TallGrassOcclusionOverlay>();
            var preview = overlays.GetOverlay<DecalPlacementOverlay>();
            var vents = overlays.GetOverlay<VentCrawlIconOverlay>();
            Overlay[] idle = [roof, border, hover, grass, preview, vents];
            Assert.That(idle.Select(o => o.Space), Is.All.EqualTo(OverlaySpace.None));

            var map = Client.System<SharedMapSystem>().CreateMap(out _, runMapInit: true);
            var placement = Client.System<DecalPlacementSystem>();
            try
            {
                var uid = CEntMan.SpawnAtPosition(null, new EntityCoordinates(map, Vector2.Zero));
                CEntMan.AddComponent<MohawkLandingBorderComponent>(uid);
                Assert.That(roof.Space, Is.EqualTo(OverlaySpace.WorldSpaceEntities));
                Assert.That(border.Space, Is.EqualTo(OverlaySpace.WorldSpaceEntities));
                Assert.That(hover.Space, Is.EqualTo(OverlaySpace.None));
                CEntMan.AddComponent<DropshipTacticalHoverShadowComponent>(uid);
                Assert.That(hover.Space, Is.EqualTo(OverlaySpace.WorldSpaceEntities));
                CEntMan.AddComponent<DropshipTacticalHoverDownwashComponent>(uid);
                CEntMan.RemoveComponent<DropshipTacticalHoverShadowComponent>(uid);
                Assert.That(hover.Space, Is.EqualTo(OverlaySpace.WorldSpaceEntities));
                CEntMan.AddComponent<TallGrassOcclusionComponent>(uid);
                Assert.That(grass.Space, Is.EqualTo(OverlaySpace.WorldSpaceEntities));
                placement.UpdateDecalInfo("Test", Color.White, 0, true, 0, true);
                Assert.That(preview.Space, Is.EqualTo(OverlaySpace.None));
                placement.SetActive(true);
                Assert.That(preview.Space, Is.EqualTo(OverlaySpace.WorldSpaceEntities));
                placement.ClearDecal();
                Assert.That(preview.Space, Is.EqualTo(OverlaySpace.None));
            }
            finally
            {
                placement.SetActive(false);
                CEntMan.DeleteEntity(map);
            }
            Assert.That(idle.Select(o => o.Space), Is.All.EqualTo(OverlaySpace.None));
        });
    }
}
