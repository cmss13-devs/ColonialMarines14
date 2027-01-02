namespace Content.Client.Light;

public sealed partial class BeforeLightTargetOverlay
{
    // Cumulative across viewports. No per-frame strings or timers.
    internal long Reused { get; private set; }
    internal long Rebuilt { get; private set; }
    internal long Replaced { get; private set; }
    internal long TilesSubmitted { get; private set; }
    internal long RectanglesDrawn { get; private set; }

    internal bool SkipAmbientDraw(CachedResources resources)
    {
        if (resources.SkipAmbient)
        {
            Replaced++;
            return true;
        }
        var frame = resources.Frame;
        TilesSubmitted += frame.RoofTiles;
        if (frame.CanReuse())
        {
            Reused++;
            return true;
        }
        Rebuilt++;
        RectanglesDrawn += frame.Rectangles.Count;
        return false;
    }
}
