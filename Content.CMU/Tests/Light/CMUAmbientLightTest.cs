using System.Numerics;
using Content.Client.Light;
using NUnit.Framework;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Tests.CMU.Light;

[TestFixture]
public sealed class CMUAmbientLightTest
{
    private static readonly CMUAmbientLightFrame.Input Input =
        new(new MapId(1), new Vector2i(2688, 1920), new Vector2(4), Vector2.One, 1f, Color.Black);

    [Test]
    public void ContiguousRoofIsBatchedAndOnlyIdenticalFramesSkipBlur()
    {
        var frame = new CMUAmbientLightFrame();
        var matrix = Matrix3x2.CreateRotation(0.7f) * Matrix3x2.CreateScale(64, -64);
        const int width = 48;
        const int height = 34;
        void Collect(Matrix3x2 transform)
        {
            for (var x = 0; x < width; x++)
            for (var y = 0; y < height; y++)
                frame.Roof(transform, new Box2(x, y, x + 1, y + 1), Color.Black);
        }

        frame.Begin(Input, true);
        Collect(matrix);
        Assert.That(frame.Rectangles.Count, Is.EqualTo(width));
        for (var x = 0; x < width; x++)
        {
            Assert.That(frame.Rectangles[x].Matrix, Is.EqualTo(matrix));
            Assert.That(frame.Rectangles[x].Bounds, Is.EqualTo(new Box2(x, 0, x + 1, height)));
        }
        Assert.That(frame.CanReuse(), Is.False);
        frame.Commit();
        for (var i = 0; i < 100; i++)
        {
            frame.Begin(Input, false);
            Collect(matrix);
            Assert.That(frame.CanReuse(), Is.True);
        }

        frame.Begin(Input, false);
        Collect(matrix * Matrix3x2.CreateTranslation(0.01f, 0));
        Assert.That(frame.CanReuse(), Is.False);
        frame.Begin(Input, true);
        Collect(matrix);
        Assert.That(frame.CanReuse(), Is.False);
    }

    [Test]
    public void ColorGapsAndOverlappingLightSourcesKeepExactOrdering()
    {
        var frame = new CMUAmbientLightFrame();
        var m = Matrix3x2.Identity;
        var tile = new Box2(-1, -1, 0, 0);
        void Collect(Color color, bool reverse = false)
        {
            frame.Roof(m, tile, color);
            frame.Roof(m, new Box2(-1, 1, 0, 2), color);
            frame.Roof(m, new Box2(-1, 2, 0, 3), Color.White);
            frame.Emission(m, tile, reverse ? Color.Red : Color.Blue);
            frame.Emission(m, tile, reverse ? Color.Blue : Color.Red);
        }
        frame.Begin(Input, true);
        Collect(Color.Black);
        Assert.That(frame.Rectangles, Has.Count.EqualTo(5));
        frame.Commit();
        frame.Begin(Input, false);
        Collect(Color.Black, true);
        Assert.That(frame.CanReuse(), Is.False);
        frame.Begin(Input, false);
        Collect(Color.Red);
        Assert.That(frame.CanReuse(), Is.False);
        frame.Begin(Input, false);
        Assert.That(frame.CanReuse(), Is.False);
    }

    [Test]
    public void EmptyViewsStillRespectAmbientColorZoomAndTargetChanges()
    {
        var frame = new CMUAmbientLightFrame();
        frame.Begin(Input, false);
        Assert.That(frame.CanReuse(), Is.False);
        frame.Commit();
        frame.Begin(Input, false);
        Assert.That(frame.CanReuse(), Is.True);
        foreach (var input in new[]
                 {
                     Input with { Map = new MapId(2) }, Input with { BlurFactor = 2f },
                     Input with { Scale = Vector2.One }, Input with { Zoom = new Vector2(1.4f) },
                     Input with { Clear = Color.Red }, Input with { Size = new Vector2i(640, 480) }
                 })
        {
            frame.Begin(input, false);
            Assert.That(frame.CanReuse(), Is.False);
        }
    }
}
