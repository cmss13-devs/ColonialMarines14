using System.Numerics;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.IntegrationTests.Fixtures;
using Moq;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Maths;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.CMU14.Chat;

public sealed class CMUChatDrawingTest : GameTest
{
    [Test]
    public async Task SteadyTextReusesItsDrawingAndRebuildsOnReflowOrColorChange()
    {
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var render = new Mock<IRenderHandle>();
            var screen = new Mock<DrawingHandleScreen>(new object[] { null! });
            render.SetupGet(h => h.DrawingHandleScreen).Returns(screen.Object);
            var built = 0;
            screen.Setup(h => h.RenderInRenderTarget(It.IsAny<IRenderTarget>(), It.IsAny<Action>(), It.IsAny<Color?>()))
                .Callback((IRenderTarget _, Action draw, Color? _) =>
                {
                    built++;
                    draw();
                });
            var text = FormattedMessage.FromUnformatted("Charlie squad has landed at the southern landing zone.");
            // Headless fonts can measure zero pixels high and a recycled UI
            // may have rendering disabled. Supply a real viewport-sized row.
            var label = new CMUChatMessageLabel(text)
            {
                AlwaysRender = true,
                VerticalAlignment = Control.VAlignment.Stretch,
            };
            label.SetMessage(text);
            Assert.That(CMUChatMessageLabel.CanCache(text), Is.True);
            Assert.That(label.ChildCount, Is.Zero);
            var counts = CMUChatMessageLabel.Counts;
            void Draw(int width, int frames)
            {
                label.Measure(new Vector2(width, 200));
                label.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(width, 200)));
                Assert.That(label.PixelSize, Is.EqualTo(new Vector2i(width, 200)));
                for (var i = 0; i < frames; i++)
                    ui.RenderControl(render.Object, label, Vector2i.Zero);
            }
            Draw(400, 12);
            screen.Verify(s => s.GetShader(), Times.AtLeast(12));
            Assert.That(built, Is.EqualTo(1));
            Assert.That(CMUChatMessageLabel.Counts.Reused - counts.Reused, Is.EqualTo(9));
            Draw(160, 4);
            Assert.That(built, Is.EqualTo(2));
            label.Modulate = Color.Cyan;
            Draw(160, 4);
            Assert.That(built, Is.EqualTo(3));
            label.AddChild(new Control());
            Draw(160, 4);
            Assert.That(built, Is.EqualTo(3), "Interactive text stays on the live drawing path");
        });
    }
}
