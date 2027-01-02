using System.Numerics;
using Content.Client.Light;
using Content.Client.Light.EntitySystems;
using Moq;
using NUnit.Framework;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Tests.CMU.Light;

[TestFixture]
public sealed class CMUOcclusionFrameTest
{
    private static readonly CMUOcclusionFrame.Input Input = new(
        new MapId(1), new Vector2i(2688, 1920), new Vector2(4), Vector2.One, 1f, 0.01f, Matrix3x2.Identity);

    [Test]
    public void TwoDecksKeepTheirOwnFinishedTexturesAndShareScratch()
    {
        using var cache = new CMUOcclusionTargets();
        var a = new MapId(2);
        var b = new MapId(3);
        var size = Input.ViewSize;
        var first = new Mock<IRenderTexture>();
        var second = new Mock<IRenderTexture>();
        var scratch = new Mock<IRenderTexture>();
        cache.Select(a, size).AOTarget = first.Object;
        cache.Select(b, size).AOTarget = second.Object;
        cache.AOBlurBuffer = scratch.Object;
        var builds = 0;
        Vector2[] polygon = [Vector2.Zero, Vector2.UnitX, Vector2.One, Vector2.UnitY];
        bool Draw(MapId map, float shift = 0f)
        {
            var frame = cache.Select(map, size).Frame;
            frame.Begin(Input with { Map = map }, false);
            frame.Add(polygon, Matrix3x2.CreateTranslation(shift, 0));
            if (frame.CanReuse())
                return true;
            builds++;
            frame.Commit();
            return false;
        }

        for (var frame = 0; frame < 744; frame++)
        {
            Draw(a);
            Draw(b);
        }
        Assert.That(builds, Is.EqualTo(2));
        Assert.That(cache.Select(a, size).AOTarget, Is.SameAs(first.Object));
        Assert.That(cache.Select(b, size).AOTarget, Is.SameAs(second.Object));
        Assert.That(Draw(a, 0.25f), Is.False);
        Assert.That(Draw(b), Is.True);
        Assert.That(Draw(a, 0.25f), Is.True);

        var third = new MapId(4);
        Assert.That(Draw(third), Is.False);
        Assert.That(cache.Select(third, size).AOTarget, Is.SameAs(second.Object));
        Assert.That(Draw(a, 0.25f), Is.True);
        Assert.That(Draw(b), Is.False);
        Assert.That(cache.AOBlurBuffer, Is.SameAs(scratch.Object));
        Assert.That(cache.Select(a, size / 2).AOTarget, Is.Null);
        Assert.That(cache.AOBlurBuffer, Is.Null);
        cache.Dispose();
        first.Verify(t => t.Dispose(), Times.Once);
        second.Verify(t => t.Dispose(), Times.Once);
        scratch.Verify(t => t.Dispose(), Times.Once);
    }

    [Test]
    public void UnchangedGeometryCanReuseButMotionAndInPlaceEditsInvalidate()
    {
        var frame = new CMUOcclusionFrame();
        Vector2[] polygon = [Vector2.Zero, Vector2.UnitY, Vector2.One, Vector2.UnitX];
        void Collect(CMUOcclusionFrame.Input input, bool resized = false, float shift = 0, int count = 545)
        {
            frame.Begin(input, resized);
            for (var i = 0; i < count; i++)
                frame.Add(polygon, Matrix3x2.CreateTranslation(i % 32, i / 32 + shift));
        }
        Collect(Input);
        Assert.That(frame.CanReuse(), Is.False);
        frame.Commit();
        for (var i = 0; i < 100; i++)
        {
            Collect(Input);
            Assert.That(frame.CanReuse(), Is.True);
        }
        Collect(Input, shift: 0.001f);
        Assert.That(frame.CanReuse(), Is.False);
        Collect(Input, count: 544);
        Assert.That(frame.CanReuse(), Is.False);
        polygon[0] = new Vector2(0.001f, 0);
        Collect(Input);
        Assert.That(frame.CanReuse(), Is.False);
        polygon[0] = Vector2.Zero;
        Collect(Input with { WorldToTarget = Matrix3x2.CreateTranslation(0.0001f, 0) });
        Assert.That(frame.CanReuse(), Is.False);
        Collect(Input with { Zoom = new Vector2(0.5f) });
        Assert.That(frame.CanReuse(), Is.False);
        Collect(Input with { Expansion = 0 });
        Assert.That(frame.CanReuse(), Is.False);
        Collect(Input with { BlurFactor = 0 });
        Assert.That(frame.CanReuse(), Is.False);
        Collect(Input with { Map = new MapId(2) });
        Assert.That(frame.CanReuse(), Is.False);
        Collect(Input, resized: true);
        Assert.That(frame.CanReuse(), Is.False);
        Collect(Input);
        Assert.That(frame.CanReuse(), Is.False, "A replacement target still needs a completed draw");
        frame.Commit();
        Collect(Input, count: 16385);
        Assert.That(frame.Vertices.Count, Is.EqualTo(65540), "The snapshot must preserve multiple GPU batches");
    }

    [Test]
    public void FloorMaskPreservesHolesAndGridBoundaries()
    {
        var mask = new CMUGridMask();
        void Collect(bool hole = false)
        {
            mask.Begin();
            mask.BeginGrid(Matrix3x2.Identity);
            for (var x = 0; x < 48; x++)
            for (var y = 0; y < 34; y++)
            {
                if (!hole || x != 20 || y != 10)
                    mask.Add(new Box2(x, y, x + 1, y + 1));
            }
        }
        Collect();
        Assert.That(mask.Rectangles.Count, Is.EqualTo(48));
        Assert.That(mask.CanReuse(), Is.False);
        mask.Commit();
        Collect();
        Assert.That(mask.CanReuse(), Is.True);
        Collect(true);
        Assert.That(mask.CanReuse(), Is.False);
        Assert.That(mask.Rectangles.Count, Is.EqualTo(49));
        foreach (var rect in mask.Rectangles)
            Assert.That(rect.Rect.Contains(new Vector2(20.5f, 10.5f)), Is.False);

        mask.Begin();
        mask.BeginGrid(Matrix3x2.Identity);
        mask.Add(new Box2(0, 0, 1, 1));
        mask.BeginGrid(Matrix3x2.Identity);
        mask.Add(new Box2(0, 1, 1, 2));
        Assert.That(mask.Rectangles.Count, Is.EqualTo(2));
        mask.Commit();
        mask.Begin();
        mask.BeginGrid(Matrix3x2.Identity);
        mask.Add(new Box2(0, 0, 1, 1));
        mask.BeginGrid(Matrix3x2.CreateRotation(0.001f));
        mask.Add(new Box2(0, 1, 1, 2));
        Assert.That(mask.CanReuse(), Is.False);
    }
}
