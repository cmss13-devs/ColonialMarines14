using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Content.Client.CMU14.ZLevels.Lighting;
using Content.Shared.CMU14.ZLevels.Core;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.Tests.CMU.ZLevels;

[TestFixture]
public sealed class CMUProjectedOpeningTest
{
    [Test]
    public void SamePortalIdentitiesAndOrderAsFullSort()
    {
        var scratch = new CMUZOpeningPortal[5];
        var random = new Random(142);
        foreach (var count in new[] { 0, 1, 4, 31, 32, 33, 65, 512 })
        foreach (var limit in new[] { 0, 1, 2, 3, 4, 5, 8, 64 })
        for (var run = 0; run < 16; run++)
        {
            var actual = new List<CMUZOpeningPortal>();
            for (var i = 0; i < count; i++)
            {
                var distance = run switch
                {
                    0 => i,
                    1 => count - i,
                    2 => 1,
                    3 => i == 4 ? 3 : i,
                    < 10 => random.Next(12),
                    _ => random.NextSingle() * 18f,
                };
                actual.Add(new CMUZOpeningPortal(new EntityUid(i + 1), new Vector2i(i, 1), new Vector2(i, 1), distance));
            }

            var reference = new List<CMUZOpeningPortal>(actual);
            FullSort(reference, limit);
            CMUZLevelProjectedLightingSystem.KeepNearestOpenings(actual, limit, scratch);
            Assert.That(actual, Is.EqualTo(reference), $"Count {count}, limit {limit}, sample {run}");
        }
    }

    [Test]
    public void DenseOpeningSelectionReusesScratch()
    {
        var source = new List<CMUZOpeningPortal>();
        for (var x = -8; x < 8; x++)
        for (var y = -8; y < 8; y++)
        {
            var center = new Vector2(x + 0.5f, y + 0.5f);
            source.Add(new CMUZOpeningPortal(new EntityUid(1), new Vector2i(x, y), center,
                Vector2.Distance(center, new Vector2(0.17f, 0.39f))));
        }
        var scratch = new CMUZOpeningPortal[5];
        var work = new List<CMUZOpeningPortal>(source.Count);
        long Run(bool optimized, int count)
        {
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < count; i++)
            {
                work.Clear();
                work.AddRange(source);
                if (optimized)
                    CMUZLevelProjectedLightingSystem.KeepNearestOpenings(work, 4, scratch);
                else
                    FullSort(work, 4);
            }
            return Stopwatch.GetTimestamp() - start;
        }

        Run(false, 256);
        var expected = work.ToArray();
        Run(true, 256);
        Assert.That(work, Is.EqualTo(expected));
        var before = GC.GetAllocatedBytesForCurrentThread();
        var optimized = Run(true, 2048);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var original = Run(false, 2048);
        TestContext.Out.WriteLine($"2048 selections of 4 from 256 portals, full sort {original * 1000d / Stopwatch.Frequency:F2} ms, " +
            $"bounded {optimized * 1000d / Stopwatch.Frequency:F2} ms, {allocated} bytes");
        Assert.That(allocated, Is.Zero);
    }

    private static void FullSort(List<CMUZOpeningPortal> list, int limit)
    {
        if (limit <= 0 || list.Count <= limit)
            return;
        list.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        list.RemoveRange(limit, list.Count - limit);
    }
}
