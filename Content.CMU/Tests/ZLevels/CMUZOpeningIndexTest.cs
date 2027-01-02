using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests.CMU.ZLevels;

[TestFixture]
public sealed class CMUZOpeningIndexTest
{
    [Test]
    public void IndexedCandidatesKeepExactHitsInOrderAcrossResizesAndSharedEdges()
    {
        var index = new CMUZOpeningIndex();
        var world = new Box2(-20, -12, 20, 12);
        var random = new Random(329);
        Box2 Rectangle()
        {
            var min = new Vector2(random.Next(-110, 111) / 4f, random.Next(-72, 73) / 4f);
            return new Box2(min, min + new Vector2(random.Next(1, 62), random.Next(1, 51)) / 4f);
        }

        // Cross word boundaries in both directions, including a large
        // unindexed pass followed by a smaller indexed one.
        foreach (var count in new[] { 31, 32, 63, 64, 65, 511, 512, 1024, 1025, 129, 64, 1, 0 })
        {
            var boxes = Enumerable.Range(0, count).Select(_ => Rectangle()).ToList();
            index.Build(boxes, world);
            for (var j = 0; j < 64; j++)
            {
                var area = Rectangle();
                if (j % 2 == 0 && count > 0)
                {
                    var edge = boxes[j % count].TopRight;
                    area = new Box2(edge, edge);
                }
                var matches = new List<int>();
                var candidates = index.Query(area);
                while (candidates.MoveNext(out var i))
                {
                    if (boxes[i].Intersects(area))
                        matches.Add(i);
                }
                var expected = Enumerable.Range(0, count).Where(i => boxes[i].Intersects(area));
                Assert.That(matches, Is.EqualTo(expected), $"Pass with {count} rectangles, query {area}");
            }
        }
    }

    [Test]
    public void DeepCheckerboardClipsGapsAndRetainsPreviousMaskOnFragmentOverflow()
    {
        var world = new Box2(-16, -16, 16, 16);
        var upper = new List<Box2>();
        var lower = new List<Box2>();
        var expected = new List<Box2>();
        for (var y = -16; y < 16; y++)
        for (var x = -16; x < 16; x++)
        {
            if ((x + y) % 2 != 0)
                continue;
            upper.Add(new Box2(x, y, x + 1, y + 1));
            lower.Add(new Box2(x + 0.25f, y, x + 1.25f, y + 1));
            expected.Add(new Box2(x + 0.25f, y, x + 1, y + 1));
        }

        var mask = new CMUZVisibilityMask();
        mask.SetOpenings(default, world, upper, true);
        Assert.That(mask.IntersectOpenings(lower, true, expected.Count - 1), Is.False);
        Assert.That(mask.Bounds, Is.EqualTo(upper));
        Assert.That(mask.IntersectOpenings(lower, true, expected.Count), Is.True);
        Assert.That(mask.Bounds, Is.EqualTo(expected));
        Assert.That(mask.ClassifyBounds(new Box2(0.01f, 0.1f, 0.2f, 0.9f)), Is.EqualTo(CMUZVisibility.Hidden));

        var index = new CMUZOpeningIndex();
        index.Build(lower, world);
        var examined = 0;
        foreach (var rect in upper)
        {
            var candidates = index.Query(rect);
            while (candidates.MoveNext(out _))
                examined++;
        }
        Assert.That(examined, Is.LessThan(upper.Count * lower.Count));
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < 128; i++)
        {
            mask.SetOpenings(default, world, upper, true);
            mask.IntersectOpenings(lower, true, expected.Count);
        }
        var duration = Stopwatch.GetElapsedTime(start);
        TestContext.Out.WriteLine($"Checkerboard intersections per floor. {examined} candidates from " +
            $"{upper.Count * lower.Count} pairs, {mask.Bounds.Count} retained. 128 clips in {duration.TotalMilliseconds:F2} ms.");
        Assert.That(mask.Bounds, Is.EqualTo(expected));
    }
}
