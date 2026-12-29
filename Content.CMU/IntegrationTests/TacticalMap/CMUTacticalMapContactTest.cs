using Content.Client.CMU14.TacticalMap;
using Content.Client.CMU14.TacticalMap.Reconstruction;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.TacticalMap;
using Content.Shared.CMU14.TacticalMap.Reconstruction;
using Moq;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;

namespace Content.IntegrationTests.CMU14.TacticalMap;

[TestFixture]
public sealed class CMUTacticalMapContactTest : GameTest
{
    [Test]
    public async Task RelativeRoleIconAndBackgroundRenderAlongsideOtherContacts()
    {
        await Client.WaitAssertion(() =>
        {
            var relative = new ResPath("_RMC14/Interface/map_blips.rsi");
            var rooted = new ResPath("/Textures/_RMC14/Interface/map_blips.rsi");
            var atlas = Client.ResolveDependency<IResourceCache>().GetResource<RSIResource>(rooted).RSI;
            using var view = new CMUReconstructionControl();
            var size = new Vector2(640, 480);
            view.Measure(size);
            view.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
            view.SetScene(new CMUReconSnapshotMessage(1, Vector2i.Zero, 0, 1, [], [], false));
            var center = new Vector2i(CMUReconGeometry.Size / 2, CMUReconGeometry.Size / 2);
            view.TrackedContacts =
            [
                new(0, new TacticalMapBlip(center, new(relative, "synth"), Color.White,
                    TacticalMapBlipStatus.Alive, null, false)),
                new(0, new TacticalMapBlip(center + new Vector2i(4, 0), new(rooted, "enemy_blip"), Color.White,
                    TacticalMapBlipStatus.Alive, new(relative, "background_pmc"), false)),
            ];

            var drawn = new List<Texture>();
            var screen = new Mock<DrawingHandleScreen>(new object[] { null! });
            screen.Setup(s => s.DrawTextureRectRegion(It.IsAny<Texture>(), It.IsAny<UIBox2>(), null, It.IsAny<Color?>()))
                .Callback((Texture texture, UIBox2 _, UIBox2? _, Color? _) => drawn.Add(texture));

            view.DrawContacts(screen.Object);

            Assert.That(drawn, Does.Contain(atlas["synth"].Frame0));
            Assert.That(drawn, Does.Contain(atlas["background_pmc"].Frame0));
            Assert.That(drawn, Does.Contain(atlas["enemy_blip"].Frame0));
        });
    }

    [Test]
    public async Task RelativeAnimatedBlipMatchesRootedAnimation()
    {
        await Client.WaitAssertion(() =>
        {
            var sprites = Client.System<SpriteSystem>();
            var relative = new SpriteSpecifier.Rsi(new ResPath("_RMC14/Interface/map_blips.rsi"), "defibbable");
            var rooted = new SpriteSpecifier.Rsi(new ResPath("/Textures/_RMC14/Interface/map_blips.rsi"), "defibbable");
            var state = sprites.GetState(rooted);
            var time = TimeSpan.FromSeconds(state.GetDelay(0) + state.GetDelay(1) / 2);
            Assert.That(sprites.GetBlipFrame(relative, time), Is.SameAs(sprites.GetFrame(rooted, time)));
        });
    }
}
