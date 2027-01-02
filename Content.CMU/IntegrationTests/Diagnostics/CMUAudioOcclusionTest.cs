using System.Numerics;
using Content.Client.CMU14.Audio;
using Content.IntegrationTests.Fixtures;
using Robust.Client.Audio;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Diagnostics;

public sealed class CMUAudioOcclusionTest : GameTest
{
    [Test]
    public async Task ReuseOnlyIdenticalRaysDuringOneStreamUpdate()
    {
        await Client.WaitAssertion(() =>
        {
            var map = Client.System<SharedMapSystem>().CreateMap(out var id, runMapInit: true);
            var cache = Client.System<CMUAudioOcclusionSystem>();
            try
            {
                var audio = Client.System<AudioSystem>();
                var listener = new MapCoordinates(Vector2.Zero, id);
                var direction = new Vector2(5f, 0f);
                var source = CEntMan.SpawnAtPosition(null, new EntityCoordinates(map, direction));
                cache.FinishStreams();
                var expected = audio.GetOcclusion(listener, direction, 5f, source);
                var before = cache.Counts;
                cache.FrameUpdate(0f);
                for (var i = 0; i < 128; i++)
                    Assert.That(audio.GetOcclusion(listener, direction, 5f, source), Is.EqualTo(expected));
                Assert.That(cache.Counts, Is.EqualTo((before.Traced + 1, before.Reused + 127)));
                audio.GetOcclusion(listener, direction, 5f, map);
                audio.GetOcclusion(listener, -direction, 5f, source);
                audio.GetOcclusion(new MapCoordinates(Vector2.One, id), direction, 5f, source);
                audio.GetOcclusion(listener, Vector2.Zero, 0f, source);
                audio.GetOcclusion(listener, direction, 5f);
                cache.FinishStreams();
                audio.GetOcclusion(listener, direction, 5f, source);
                Assert.That(cache.Counts, Is.EqualTo((before.Traced + 4, before.Reused + 127)));
                cache.FrameUpdate(0f);
                audio.GetOcclusion(listener, direction, 5f, source);
                Assert.That(cache.Counts, Is.EqualTo((before.Traced + 5, before.Reused + 127)));
            }
            finally
            {
                cache.FinishStreams();
                CEntMan.DeleteEntity(map);
            }
        });
    }
}
