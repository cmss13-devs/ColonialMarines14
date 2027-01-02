using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Content.Client.CMU14.ZLevels.Culling;
using Content.Client.Viewport;
using Content.Shared.CMU14.ZLevels.Core;
using NUnit.Framework;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Tests.CMU.ZLevels;

[TestFixture]
public sealed class CMUZRenderTest
{
    [Test]
    public void RotatedViewportDropsOnlyFullyOffscreenOpenings()
    {
        var size = new Vector2i(640, 480);
        var matrix = Matrix3x2.CreateRotation(MathF.PI / 4) *
                     Matrix3x2.CreateScale(32f) * Matrix3x2.CreateTranslation(size / 2f);
        var corner = new Box2(9, 9, 10, 10);
        var sliver = new Box2(5, 5, 6, 6);
        var center = new Box2(-1, -1, 1, 1);
        var openings = new List<Box2> { corner, sliver, center };
        CMUZOpeningVisibility.RemoveOffscreen(openings, matrix, size);
        Assert.That(openings, Is.EqualTo(new[] { sliver, center }));

        // Keep the filter fringe and fail open if the viewport has no projection.
        openings = [new Box2(-1.9f, 0, -1.5f, 1), new Box2(642.1f, 0, 644, 1)];
        CMUZOpeningVisibility.RemoveOffscreen(openings, default, size);
        Assert.That(openings, Has.Count.EqualTo(2));
        CMUZOpeningVisibility.RemoveOffscreen(openings, Matrix3x2.Identity, size);
        Assert.That(openings, Has.Count.EqualTo(1));
    }

    [TestCase(0)]
    [TestCase(45)]
    [TestCase(90)]
    [TestCase(180)]
    public void WholeOpeningMustBeBehindTheSameWallFace(int degrees)
    {
        var turn = Matrix3x2.CreateRotation(degrees * MathF.PI / 180f);
        var eye = new Vector2(50f, -35f);
        var a = Vector2.Transform(new Vector2(2f, 1f), turn);
        var b = Vector2.Transform(new Vector2(2f, -1f), turn);
        bool Hidden(float x, float y, float size) => CMUZOpeningVisibility.BehindEdge(
            Box2.CenteredAround(eye + Vector2.Transform(new Vector2(x, y), turn), new Vector2(size)), eye, a, b);
        Assert.That(Hidden(6, 0, 1), Is.True);
        Assert.That(Hidden(6, 2.9f, 1), Is.False, "An edge peeks past the wall.");
        Assert.That(Hidden(6, -3f, 1), Is.False);
        Assert.That(Hidden(1, 0, 0.25f), Is.False, "The opening is in front of the wall.");
        Assert.That(Hidden(2, 0, 1), Is.False, "The opening straddles the wall.");
        Assert.That(Hidden(-6, 0, 1), Is.False);
    }

    [Test]
    public void DefaultAndBalancedKeepMainViewportResolution()
    {
        Assert.That(CMUZGraphicsQuality.Default.Crowd, Is.Zero);
        Assert.That(CMUZGraphicsQuality.Balanced.Crowd, Is.Zero);
        Assert.That(CMUZGraphicsQuality.Default.Depth, Is.EqualTo(8));
        Assert.That(CMUZGraphicsQuality.Balanced.Depth, Is.EqualTo(3));
    }

    [Test]
    public void FinalFloorStaysSharpWhenLookUpHasNoUpperMap()
    {
        var eye = new ScalingViewport.ZEye { Depth = 0, BlurCurrentLevel = true, IsFinalPass = true };
        Assert.That(CMUZLevelBlurOverlay.ShouldBlurPass(eye), Is.False);
        eye.IsFinalPass = false;
        Assert.That(CMUZLevelBlurOverlay.ShouldBlurPass(eye), Is.True);
    }

    [TestCase(0, 1f)]
    [TestCase(28, 0.75f)]
    [TestCase(-90, 0.5f)]
    public void DeepCropKeepsTheParentPixelGrid(int degrees, float scale)
    {
        var size = new Vector2i(1921, 1081);
        var renderScale = new Vector2(2f);
        var eye = new Eye
        {
            Position = new MapCoordinates(12, -8, MapId.Nullspace),
            Offset = new Vector2(0.34f, -0.9f),
            Scale = new Vector2(1.2f, 0.95f),
            Rotation = Angle.FromDegrees(degrees),
        };
        var parent = CMUZRenderRegion.Full(size, scale);
        var opening = new Box2(353, 190, 421, 281);
        var deep = CMUZRenderRegion.FitDeep(parent.Target, opening, default);
        Assert.That(deep.Pixels * 2, Is.LessThanOrEqualTo(parent.Pixels));
        Assert.That(deep.Scale, Is.EqualTo(Vector2.One));
        Assert.That(new Box2(deep.Origin, deep.Origin + deep.Extent).Contains(opening.Enlarged(32f)));
        var pixels = renderScale * parent.Scale;
        var expected = ScalingViewport.ProjectViewportLocalToMap(opening.TopRight, parent.Target, pixels, eye);
        eye.Offset += deep.CameraShift(eye, pixels, parent.Target);
        var actual = ScalingViewport.ProjectViewportLocalToMap(opening.TopRight - deep.Origin, deep.Target, pixels, eye);
        Assert.That(Vector2.Distance(expected.Position, actual.Position), Is.LessThan(0.0001f));
        Assert.That(CMUZRenderRegion.FitDeep(parent.Target, new Box2(Vector2.Zero, parent.Target), deep.Extent).Target,
            Is.EqualTo(parent.Target));
    }

    [Test]
    public void SplitRequiresSeparatedPaddedTargetsAndSufficientSavings()
    {
        var size = new Vector2i(1920, 1080);
        var single = CMUZRenderRegion.Full(size, 0.75f);
        Box2[] holes = [new(48, 78, 80, 110), new(76, 130, 108, 162), new(1700, 810, 1732, 842)];
        var planner = new CMUZRegionPlanner();
        Assert.That(planner.Plan(size, 0.75f, Matrix3x2.Identity, holes, 40, default), Is.EqualTo(2));
        var a = planner[0];
        var b = planner[1];
        Assert.That(a.Pixels + b.Pixels, Is.LessThan(single.Pixels / 2));
        Assert.That(a.Origin.X + a.Extent.X <= b.Origin.X || a.Origin.Y + a.Extent.Y <= b.Origin.Y);
        foreach (var hole in holes)
        {
            var padded = hole.Enlarged(40);
            Assert.That(new Box2(a.Origin, a.Origin + a.Extent).Contains(padded) ||
                new Box2(b.Origin, b.Origin + b.Extent).Contains(padded));
        }

        Assert.That(planner.Plan(size, 0.75f, Matrix3x2.Identity, holes[..2], 40, default), Is.EqualTo(1));
        Assert.That(planner.Plan(size, 0.75f, Matrix3x2.Identity,
            [new Box2(25, 22, 1875, 510), new Box2(25, 670, 1875, 1050)], 40, default), Is.EqualTo(1));
    }

    [Test]
    public void FourShaftsTrimBothStripsWithoutChangingResolution()
    {
        var size = new Vector2i(1920, 1080);
        var matrix = Matrix3x2.Identity;
        Box2[] holes = [new(64, 64, 96, 96), new(64, 984, 96, 1016),
            new(1824, 64, 1856, 96), new(1824, 984, 1856, 1016)];
        CMUZRenderRegion Fit(Box2[] subset) => CMUZRenderRegion.Fit(size, 0.75f, matrix, subset, 40, default);
        var oldPair = Fit(holes[..2]).Pixels + Fit(holes[2..]).Pixels;
        var planner = new CMUZRegionPlanner();
        var count = planner.Plan(size, 0.75f, matrix, holes, 40, default);
        Assert.That(count, Is.EqualTo(4));
        long pixels = 0;
        for (var i = 0; i < count; i++)
        {
            var region = planner[i];
            pixels += region.Pixels;
            Assert.That(region.Scale, Is.EqualTo(new Vector2(0.75f)));
            Assert.That(holes.Count(h => new Box2(region.Origin, region.Origin + region.Extent)
                .Contains(h.Enlarged(40))), Is.EqualTo(1));
        }
        Assert.That(pixels * 3, Is.LessThan(oldPair));
        TestContext.Out.WriteLine($"Four shafts at 1920x1080. Two targets {oldPair}, four targets {pixels} pixels per floor.");
    }

    [Test]
    public void StationaryPlanRechecksInputEvenWhenOpeningCountAndOuterBoundsMatch()
    {
        var planner = new CMUZRegionPlanner();
        var size = new Vector2i(1920, 1080);
        Box2[] holes = [new(64, 64, 96, 96), new(64, 984, 96, 1016),
            new(1824, 64, 1856, 96), new(1824, 984, 1856, 1016)];
        int Plan() => planner.Plan(size, 1f, Matrix3x2.Identity, holes, 40, default);
        Assert.That(Plan(), Is.EqualTo(4));
        var regions = Enumerable.Range(0, 4).Select(i => planner[i]).ToArray();
        Assert.That(Plan(), Is.EqualTo(4));
        Assert.That(Enumerable.Range(0, 4).Select(i => planner[i]), Is.EqualTo(regions));

        holes[1] = new Box2(96, 64, 128, 96);
        Assert.That(Plan(), Is.EqualTo(3));
        Assert.That(planner.Plan(size, 1f, Matrix3x2.Identity, holes[..1], 40, default), Is.EqualTo(1));
        Assert.That(Plan(), Is.EqualTo(3));
        Assert.That(planner.Plan(size, 0.5f, Matrix3x2.Identity, holes, 40, default), Is.EqualTo(2));
        Assert.That(planner[0].Scale, Is.EqualTo(new Vector2(0.5f)));
        Assert.That(planner.Plan(size, 1f, Matrix3x2.Identity, holes, 512, default), Is.EqualTo(1));
        Assert.That(Plan(), Is.EqualTo(3));
    }

    [Test]
    public void PanningAndRotationKeepEveryPaddedOpeningInOneDisjointTarget()
    {
        var size = new Vector2i(2560, 1440);
        var planner = new CMUZRegionPlanner();
        var random = new Random(48219);
        var openings = new List<Box2>();
        var splitFrames = 0;
        for (var frame = 0; frame < 128; frame++)
        {
            openings.Clear();
            var projection = Matrix3x2.CreateRotation((frame - 64) * 0.003f) *
                Matrix3x2.CreateTranslation(size / 2f + new Vector2(frame - 64, 5));
            for (var i = 0; i < 100; i++)
            {
                var center = new Vector2(i % 2 == 0 ? -930 : 930, i % 4 < 2 ? -380 : 380);
                center += new Vector2(random.Next(-56, 57), random.Next(-56, 57));
                openings.Add(Box2.CenteredAround(center, new Vector2(18)));
            }
            var count = planner.Plan(size, 1f, projection, openings, 44, default);
            if (count > 2)
                splitFrames++;
            var rects = Enumerable.Range(0, count).Select(i =>
                new Box2(planner[i].Origin, planner[i].Origin + planner[i].Extent)).ToArray();
            for (var i = 0; i < count; i++)
            for (var j = i + 1; j < count; j++)
                Assert.That(rects[i].Enlarged(-0.01f).Intersects(rects[j]), Is.False);

            Assert.That(openings.All(hole =>
                rects.Count(rect => rect.Contains(projection.TransformBox(hole).Enlarged(44))) == 1), Is.True);
        }
        Assert.That(splitFrames, Is.GreaterThan(64));
    }

    [TestCase(-1, 16, 17)]
    [TestCase(-2, 66, 67)]
    [TestCase(-3, 66, 67)]
    [TestCase(-8, 66, 67)]
    public void AdaptiveRefreshOnlyReusesWithinItsDeadline(int depth, int before, int after)
    {
        var moving = new ScalingViewport.CMUZSceneStamp(default, 1, 2, false);
        var scenery = moving with { Static = true };
        var age = TimeSpan.FromMilliseconds(before);
        Assert.That(moving.Fresh(depth, true, true, false, age));
        Assert.That(moving.Fresh(depth, true, true, false, TimeSpan.FromMilliseconds(after)), Is.False);
        Assert.That(moving.Fresh(depth, false, true, true, age), Is.False);
        Assert.That(scenery.Fresh(depth, false, true, false, age), Is.False);
        Assert.That(scenery.Fresh(depth, false, true, true, TimeSpan.FromMilliseconds(8)));
        Assert.That(scenery.Fresh(depth, false, false, true, age), Is.False);
        Assert.That(scenery.Fresh(depth, true, true, false, TimeSpan.FromMilliseconds(100)), Is.False);
        Assert.That(scenery.Fresh(depth, true, true, true, TimeSpan.FromMilliseconds(-1)), Is.False);
    }

    [Test]
    public void SolidRectangleMergesAcrossNegativeChunkSeamsBeforeApplyingBudget()
    {
        var runs = new CMUZLevelOpeningCache.OpeningRuns();
        var rectangles = new List<Box2>();
        var chunks = new List<ulong> { ulong.MaxValue, ulong.MaxValue, ulong.MaxValue };
        for (var y = -8; y <= 8; y += 8)
        {
            Assert.That(runs.Append(chunks, -8, y, -7, -6, 12, 13, 1,
                Matrix3x2.Identity, 2, rectangles), Is.True);
        }

        Assert.That(rectangles, Is.EqualTo(new[] { new Box2(-7, -6, 13, 14) }));
        runs.Reset();
        Assert.That(runs.Append(chunks, -8, 24, -7, 24, 12, 30, 1,
            Matrix3x2.Identity, 2, rectangles), Is.False, "Return a sentinel when the budget is exceeded");
        Assert.That(rectangles.Count, Is.EqualTo(2));
    }

    [Test]
    public void MergedCoverageMatchesEveryOriginalTileIncludingGapsAndDisconnectedIslands()
    {
        var random = new Random(17);
        var runs = new CMUZLevelOpeningCache.OpeningRuns();
        var boxes = new List<Box2>();
        for (var sample = 0; sample < 100; sample++)
        {
            runs.Reset();
            boxes.Clear();
            var tiles = new bool[24, 16];
            for (var row = 0; row < 2; row++)
            {
                var masks = new List<ulong> { 0, 0, 0 };
                for (var x = 0; x < 24; x++)
                for (var y = 0; y < 8; y++)
                {
                    if (random.Next(100) < sample)
                    {
                        masks[x / 8] |= 1UL << (8 * y + x % 8);
                        tiles[x, row * 8 + y] = true;
                    }
                }

                runs.Append(masks, -8, row * 8 - 8, -5, -6, 13, 5, 1, Matrix3x2.Identity, 513, boxes);
            }

            for (var x = -8; x < 16; x++)
            for (var y = -8; y < 8; y++)
            {
                var open = x is >= -5 and <= 13 && y is >= -6 and <= 5 && tiles[x + 8, y + 8];
                if (boxes.Count(box => box.Contains(new Vector2(x + 0.5f, y + 0.5f))) != (open ? 1 : 0))
                    Assert.Fail($"Wrong coverage in sample {sample} at ({x}, {y})");
            }
        }
    }

    [Test]
    public void RotatedGridRetainsPerTileBounds()
    {
        var boxes = new List<Box2>();
        var rotation = Matrix3x2.CreateRotation(0.4f);
        new CMUZLevelOpeningCache.OpeningRuns().Append(new List<ulong> { 0x0303 }, 0, 0,
            0, 0, 7, 7, 2f, rotation, 5, boxes);
        Assert.That(boxes, Has.Count.EqualTo(4));
        Assert.That(boxes[3], Is.EqualTo(rotation.TransformBox(new Box2(2, 2, 4, 4))));
    }

    [Test]
    public void OnlyOverlappingOpeningsReachTheNextLevel()
    {
        var mask = new CMUZVisibilityMask();
        var view = new Box2(0, 0, 30, 20);
        mask.SetOpenings(default, view, new[] { new Box2(0, 0, 1, 20), new Box2(1, 0, 30, 1) }, true);
        Assert.That(mask.WorthCulling(view), Is.True);
        Assert.That(mask.WorthCulling(new Box2(0, 0, 1, 10)), Is.False);
        Assert.That(mask.WorthTestingCandidates(3), Is.False);
        Assert.That(mask.WorthTestingCandidates(300), Is.True);
        var deeper = new[] { new Box2(4, 4, 8, 8) };
        Assert.That(mask.IntersectOpenings(deeper, false, 512), Is.False);
        Assert.That(mask.Bounds, Has.Count.EqualTo(2));
        Assert.That(mask.IntersectOpenings(deeper, true, 512), Is.True);
        Assert.That(mask.Visibility, Is.EqualTo(CMUZVisibility.Hidden));

        mask.SetOpenings(default, view, deeper, false);
        Assert.That(mask.WorthCulling(view), Is.False);
        Assert.That(mask.CoversWorldBounds, Is.True);
        mask.SetOpenings(default, view, deeper, true, dynamicOnly: false);
        Assert.That(mask.WorthTestingCandidates(1), Is.True);
        mask.SetOpenings(default, view, Enumerable.Repeat(deeper[0], 65).ToArray(), true);
        Assert.That(mask.WorthCulling(view), Is.False);
    }

    [TestCase(0, 1f)]
    [TestCase(28, 0.75f)]
    [TestCase(-90, 0.5f)]
    [TestCase(175, 0.75f)]
    public void CroppedSecondaryViewMapsBackToTheSameWorldPixels(int degrees, float scale)
    {
        var size = new Vector2i(1921, 1081);
        var renderScale = new Vector2(2, 2);
        var eye = new Eye
        {
            Position = new MapCoordinates(12, -8, MapId.Nullspace),
            Offset = new Vector2(0.34f, -0.9f),
            Scale = new Vector2(1.2f, 0.95f),
            Rotation = Angle.FromDegrees(degrees),
        };
        eye.GetViewMatrix(out var matrix, renderScale * new Vector2(1, -1) * EyeManager.PixelsPerMeter);
        matrix.Translation += size / 2f;
        var center = ScalingViewport.ProjectViewportLocalToMap(new Vector2(403, 826), size, renderScale, eye).Position;
        var aperture = Box2.CenteredAround(center, new Vector2(1.1f, 2.3f));
        var region = CMUZRenderRegion.Fit(size, scale, matrix, new[] { aperture }, 40, default);
        Assert.That(region.Pixels, Is.LessThan((long) size.X * size.Y / 8));
        var destination = region.Destination(UIBox2.FromDimensions(new Vector2(13, 22), size / 2f), size);
        var offset = eye.Offset;
        var shift = region.CameraShift(eye, renderScale, size);
        foreach (var corner in new[] { aperture.BottomLeft, aperture.TopRight, aperture.TopLeft, aperture.BottomRight })
        {
            var screen = Vector2.Transform(corner, matrix);
            var relative = screen - region.Origin;
            Assert.That(relative.X, Is.InRange(39.99f, region.Extent.X - 39.99f));
            Assert.That(relative.Y, Is.InRange(39.99f, region.Extent.Y - 39.99f));
            var texel = relative * region.Scale;
            eye.Offset = offset + shift;
            var actual = ScalingViewport.ProjectViewportLocalToMap(texel, region.Target, renderScale * region.Scale, eye);
            Assert.That(Vector2.Distance(actual.Position, corner), Is.LessThan(0.0001f));
            var composite = destination.TopLeft + texel / region.Target * destination.Size;
            Assert.That(Vector2.Distance(composite, new Vector2(13, 22) + screen / 2), Is.LessThan(0.001f));
        }
    }

    [Test]
    public void SecondaryTargetsKeepSizeDuringPansAndFallBackForLargeOrUnknownViews()
    {
        var size = new Vector2i(1920, 1080);
        var full = CMUZRenderRegion.Full(size, 0.75f);
        Assert.That(full.Target, Is.EqualTo(new Vector2i(1440, 810)));
        Assert.That(CMUZRenderRegion.Full(size, float.NaN).Target, Is.EqualTo(size));
        Assert.That(CMUZRenderRegion.Fit(size, 0.75f, Matrix3x2.Identity,
            Array.Empty<Box2>(), 32, default), Is.EqualTo(full));
        Assert.That(CMUZRenderRegion.Fit(size, 0.75f, Matrix3x2.Identity,
            new[] { new Box2(0, 0, 1, 1), new Box2(1918, 1078, 1919, 1079) }, 32, default), Is.EqualTo(full));

        var last = Vector2i.Zero;
        for (var i = 0; i <= 1888; i++)
        {
            var region = CMUZRenderRegion.Fit(size, 0.75f, Matrix3x2.Identity,
                new[] { new Box2(i, 500, i + 32, 532) }, 38, last);
            Assert.That(region.Target, Is.EqualTo(new Vector2i(96, 96)));
            Assert.That(region.Origin.X, Is.InRange(0, 1792));
            last = region.Extent;
        }
    }

    [Test]
    public void StairBroadPhaseNeverRejectsAnAdmittedPoint()
    {
        var view = new Box2(-10, -9, 10, 9);
        var offset = new Vector2(0.75f, -0.62f);
        var stair = new Vector2(0.12f, 0.23f);
        for (var degrees = 0; degrees < 360; degrees += 5)
        {
            var viewer = stair - Angle.FromDegrees(degrees).ToWorldVec() * 2f;
            var found = CMUZLevelStairPreviewVisibility.TrySearchBounds(viewer, stair, offset, view, out var search);
            for (var x = -10; x <= 10; x++)
            for (var y = -9; y <= 9; y++)
            {
                var p = new Vector2(x, y);
                if (CMUZLevelStairPreviewVisibility.IsInFrontOfStair(viewer, stair, p - offset) &&
                    (!found || !search.Contains(p)))
                    Assert.Fail($"Missing {p} facing {degrees} degrees");
            }
        }

        Assert.That(CMUZLevelStairPreviewVisibility.TrySearchBounds(stair, stair, offset, view, out var all), Is.True);
        Assert.That(all, Is.EqualTo(view));
        Assert.That(CMUZLevelStairPreviewVisibility.TrySearchBounds(stair - Vector2.UnitX, stair,
            offset, view, out var front), Is.True);
        Assert.That(front.Width, Is.LessThan(view.Width / 2));
    }
}
