using Content.Goobstation.Client.Audio;
using NUnit.Framework;

namespace Content.Tests.CMU.Audio;

[TestFixture]
public sealed class CMUZAudioEchoTest
{
    [TestCase(20f, 16f, 1f, 0)]
    [TestCase(30f, 22f, 4f, 0)]
    [TestCase(30f, 22f, 4.1f, 1)]
    [TestCase(30f, 12f, 4f, 2)]
    [TestCase(60f, 42f, 25f, 3)]
    [TestCase(12f, 4f, 4.1f, -1)]
    [TestCase(8f, 0f, 0f, 0)]
    [TestCase(8f, 0f, 0.01f, -1)]
    public void PresetIncludesEveryLegAndStopsAtTheRangeLimit(float original, float remaining, float listener, int band)
    {
        Assert.That(AreaEchoSystem.OpeningEchoBand(original, remaining, listener), Is.EqualTo(band));
    }
}
