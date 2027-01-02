using System.Numerics;
using Content.Client.CMU14.Overlays;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.UserInterface.Systems.Chat.Widgets;

/// <summary>
/// The chat log virtualizes rows, but the visible bodies can submit hundreds
/// of identical glyphs every frame. These labels receive one immutable message.
/// </summary>
internal sealed partial class CMUChatMessageLabel : RichTextLabel
{
    private CMUCachedDrawing? _drawing;
    private (Vector2i Size, float Scale, Color Modulate) _key;
    private int _stable;
    internal static (long Reused, long Built) Counts;

    private readonly bool _cacheable;

    public CMUChatMessageLabel(FormattedMessage message)
    {
        _cacheable = CanCache(message);
    }

    internal static bool CanCache(FormattedMessage message)
    {
        var length = 0;
        foreach (var node in message)
        {
            // Interactive children, scramble, icons, arbitrary font sizes and
            // any new markup must continue to draw via the original control.
            if (node.IsPlainText)
                length += node.Value.StringValue?.Length ?? 0;
            else if (node.Name is not ("color" or "bold" or "italic" or "bolditalic" or "mono"))
                return false;
        }

        return length >= 24;
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        _stable = 0;
        return base.MeasureOverride(availableSize);
    }

    protected override void StylePropertiesChanged()
    {
        _stable = 0;
        base.StylePropertiesChanged();
    }

    protected override void Draw(IRenderHandle render)
    {
        var handle = render.DrawingHandleScreen;
        if (!_cacheable)
        {
            base.Draw(handle);
            return;
        }

        var pad = (int) MathF.Ceiling(12 * UIScale);
        var size = PixelSize + new Vector2i(pad * 2, pad * 2);
        var modulate = handle.Modulate;
        var shader = handle.GetShader();
        if (ChildCount != 0 || shader != null || PixelSize.X < 1 || PixelSize.Y < 1 ||
            size.X > 2048 || size.Y > 1024 || (long) size.X * size.Y > 262144)
        {
            ReleaseDrawing();
            base.Draw(handle);
            return;
        }

        // Scrolling past a row or animating its opacity should cost no render target.
        if (_key != (size, UIScale, modulate))
        {
            _key = (size, UIScale, modulate);
            _stable = 0;
        }
        if (_stable < 2)
        {
            _stable++;
            base.Draw(handle);
            return;
        }

        if (_stable == 2)
        {
            _drawing ??= new CMUCachedDrawing(IoCManager.Resolve<IClyde>(), IoCManager.Resolve<IPrototypeManager>());
            _drawing.Update(render, size, modulate, DrawBody);
            _stable++;
            Counts.Built++;
        }
        else
            Counts.Reused++;

        try
        {
            handle.Modulate = Color.White;
            handle.UseShader(_drawing!.Shader);
            handle.DrawTexture(_drawing.Texture!, new Vector2(-pad));
        }
        finally
        {
            handle.Modulate = modulate;
            handle.UseShader(shader);
        }
    }

    private void DrawBody(DrawingHandleScreen handle)
    {
        // Preserve glyph overhang, accents and outlines outside the measured box.
        var pad = MathF.Ceiling(12 * UIScale);
        handle.SetTransform(Matrix3x2.CreateTranslation(pad, pad));
        base.Draw(handle);
    }

    private void ReleaseDrawing()
    {
        _stable = 0;
        _drawing?.Dispose();
        _drawing = null;
    }

    protected override void ExitedTree()
    {
        ReleaseDrawing();
        base.ExitedTree();
    }
}
