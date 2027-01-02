using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Server.CMU14.ZLevels.Core;
using NUnit.Framework;

namespace Content.Tests.CMU.ZLevels;

[TestFixture]
public sealed class CMUAudioPathsTest
{
    [Test]
    public void ListenersOnOppositeSidesChooseDifferentExitsFromTheSameSound()
    {
        var paths = new CMUAudioPaths();
        paths.Add(new Vector2(-3, 0), 3);
        paths.Add(new Vector2(5, 0), 5);
        paths.Add(new Vector2(5, 0), 5);
        Assert.That(paths.Count, Is.EqualTo(2));
        Assert.That(paths.TryBest(new Vector2(-7, 0), 7f, out var left, out _), Is.True);
        Assert.That(left.Position.X, Is.EqualTo(-3));
        Assert.That(paths.TryBest(new Vector2(7, 0), 7f, out var right, out _), Is.True);
        Assert.That(right.Position.X, Is.EqualTo(5));
        Assert.That(paths.TryBest(new Vector2(7, 0), 6.99f, out _, out _), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MultiDeckSearchMatchesEveryRouteForOneHundredMovingListeners(bool deferExits)
    {
        // Deliberately include repeated, offset, and diagonal openings.
        var origin = new Vector2(-1.3f, 2.7f);
        var first = new CMUAudioPaths();
        var second = new CMUAudioPaths();
        var a = new List<Vector2>();
        var b = new List<Vector2>();
        for (var x = -4; x <= 4; x++)
        for (var y = -3; y <= 3; y++)
        {
            var p = new Vector2(x * 2, y * 2);
            a.Add(p);
            b.Add(p + (x % 3 == 0 ? Vector2.Zero : new Vector2(1.25f, -0.5f)));
            first.Add(p, Vector2.Distance(origin, p));
        }

        if (deferExits)
            second.PrepareExits(first, 30f);
        foreach (var q in b)
        {
            if (deferExits)
                second.AddExit(q, Vector2.Distance(origin, q));
            else
            {
                Assert.That(first.TryTravelTo(q, 30f, out var travel), Is.True);
                second.Add(q, travel);
            }
        }

        for (var i = 0; i < 100; i++)
        {
            var listener = new Vector2(i / 5f - 10f, 11f * MathF.Sin(i));
            var best = float.PositiveInfinity;
            foreach (var p in a)
            foreach (var q in b)
            {
                var cost = Vector2.Distance(origin, p) + Vector2.Distance(p, q) + Vector2.Distance(q, listener);
                best = MathF.Min(best, cost);
            }

            Assert.That(second.TryBest(listener, best, out var exit, out var shortest), Is.True);
            Assert.That(shortest, Is.EqualTo(best).Within(0.00001f));
            Assert.That(exit.Travel + Vector2.Distance(exit.Position, listener), Is.EqualTo(best).Within(0.00001f));
            Assert.That(second.TryBest(listener, best - 0.01f, out _, out _), Is.False);
        }

        second.Clear();
        Assert.That(second.TryBest(origin, 30f, out _, out _), Is.False);
    }

    [Test]
    public void AFailedLastLegCannotRuleOutAnExitForACloserListener()
    {
        var previous = new CMUAudioPaths();
        previous.Add(new Vector2(0, 3), 3);
        var final = new CMUAudioPaths();
        final.PrepareExits(previous, 10f);
        final.AddExit(new Vector2(4, 0), 4);
        Assert.That(final.TryBest(new Vector2(7, 0), 10f, out _, out _), Is.False);
        Assert.That(final.TryBest(new Vector2(6, 0), 10f, out _, out var distance), Is.True);
        Assert.That(distance, Is.EqualTo(10f));
    }
}
