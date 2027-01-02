using System.Diagnostics;
using System.Numerics;
using Content.Client.CMU14.Audio;
using Content.Client.CMU14.Diagnostics.Performance;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Robust.Client.Audio;
using Robust.Client.Graphics;
using Robust.Shared;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Profiling;
using IGameTiming = Robust.Shared.Timing.IGameTiming;

namespace Content.IntegrationTests.CMU14.Diagnostics;

public sealed class CMUAudioStreamTest : GameTest
{
    private const string Rifle = "/Audio/CMU14/Weapons/m41/gun_m41a_1f.ogg";

    // Twelve streams per variant stay below the default 16-slot file limit.
    private static string Variant(int slot) =>
        $"/Audio/CMU14/Weapons/m41/gun_m41a_{slot % 5 + 1}{(slot % 10 < 5 ? "f" : "")}.ogg";

    // The headless driver normally shares one dummy source between all sounds.
    // Keep each component's private dummy so state and writes are independent.
    private (EntityUid Uid, AudioComponent Audio, TransformComponent Transform) MakeStream(
        EntityUid map, Vector2 position, bool projected, float range = 18f, string file = Rifle)
    {
        var uid = CEntMan.CreateEntityUninitialized("Audio", new EntityCoordinates(map, position));
        var audio = CEntMan.AddComponent<AudioComponent>(uid);
        // The fixture supplies the initial state in place of the headless driver.
#pragma warning disable RA0002
        audio.Loaded = true;
        audio.FileName = file;
        audio.Params = AudioParams.Default.WithMaxDistance(range).WithVolume(-3f);
        audio.Playing = true;
#pragma warning restore RA0002
        SetRange(audio, range);
        if (projected)
            CEntMan.AddComponent<CMUZAudioProjectionComponent>(uid).SourceRange = 24f;
        CEntMan.InitializeAndStartEntity(uid);
        return (uid, audio, CEntMan.GetComponent<TransformComponent>(uid));
    }

    // Emulate the engine applying network parameters and the dummy backend
    // reporting the actual end or restart of an individual sample.
#pragma warning disable RA0002
    private void SetRange(AudioComponent audio, float range)
    {
        audio.Params = audio.Params.WithMaxDistance(range);
        audio.MaxDistance = Client.System<AudioSystem>().GetAudioDistance(range);
    }

    private static void SetPlaying(AudioComponent audio, bool playing) => audio.Playing = playing;
#pragma warning restore RA0002

    [Test]
    public async Task MovingFightKeepsEveryAudibleStreamAndStopsWritingUnchangedSources()
    {
        string line = string.Empty;
        await Client.WaitAssertion(() =>
        {
            var map = Client.System<SharedMapSystem>().CreateMap(out var id, runMapInit: true);
            var system = Client.System<CMUAudioOcclusionSystem>();
            var xforms = Client.System<SharedTransformSystem>();
            var previous = system.FileCount(Rifle);
            var streams = new (EntityUid Uid, AudioComponent Audio, TransformComponent Transform)[120];
            system.CaptureStreams = true;
            system.TakeStreamCounts();
            try
            {
                // 40 local shots and 80 projections from two other floors.
                // Four streams share each of 20 openings on the listener's map.
                for (var i = 0; i < streams.Length; i++)
                {
                    var slot = i < 40 ? i : (i - 40) / 4;
                    var position = new Vector2(2 + slot % 8, 1 + slot / 8);
                    streams[i] = MakeStream(map, position, i >= 40, file: Variant(i));
                }

                CMUAudioOcclusionSystem.StreamCounts Process(Vector2 listener)
                {
                    system.FrameUpdate(1f / 30);
                    foreach (var (uid, audio, transform) in streams)
                        system.ProcessStream(uid, audio, transform, new MapCoordinates(listener, id));
                    system.FinishStreams();
                    return system.TakeStreamCounts();
                }

                Assert.That(system.FileCount(Rifle), Is.EqualTo(previous + 12));
                var initial = Process(Vector2.Zero);
                Assert.That(initial.Visits, Is.EqualTo(120));
                Assert.That(initial.Projections, Is.EqualTo(80));
                Assert.That(initial.Writes, Is.EqualTo(360));
                var rays = system.Counts;
                for (var i = 0; i < 40; i++)
                    xforms.SetLocalPosition(streams[i].Uid, streams[i].Transform.LocalPosition + Vector2.UnitX);
                var moving = Process(Vector2.One);
                Assert.That(moving.Position, Is.EqualTo(40));
                Assert.That(moving.Writes, Is.EqualTo(40));
                Assert.That(moving.PlaybackReads, Is.EqualTo(120));
                Assert.That(moving.RangeReads, Is.Zero);
                var current = system.Counts;
                Assert.That(current.Traced + current.Reused - rays.Traced - rays.Reused, Is.EqualTo(120),
                    "Moving the listener still reevaluates all live paths");
                Assert.That(current.Reused - rays.Reused, Is.GreaterThanOrEqualTo(60));
                foreach (var (_, audio, transform) in streams)
                {
                    Assert.That(audio.Position, Is.EqualTo(transform.LocalPosition));
                    Assert.That(audio.Volume, Is.EqualTo(-3f));
                }

                for (var i = 40; i < 100; i++)
                    SetPlaying(streams[i].Audio, false);
                var quiet = Process(Vector2.Zero);
                Assert.That(quiet.Finished, Is.EqualTo(60));
                Assert.That(quiet.Writes, Is.Zero);
                Assert.That(system.Counts.Traced + system.Counts.Reused - current.Traced - current.Reused, Is.EqualTo(60));
                Assert.That(system.FileCount(Rifle), Is.EqualTo(previous + 12), "Keep existing concurrency slots");
                SetPlaying(streams[40].Audio, true);
                var resumed = Process(Vector2.One);
                Assert.That(resumed.Finished, Is.EqualTo(59));
                Assert.That(resumed.Writes, Is.EqualTo(3));
                line = $"CMU client audio 120 streams, 80 projected, writes initial={initial.Writes} moving={moving.Writes} stationary={quiet.Writes} inactive={quiet.Finished}";
            }
            finally
            {
                system.FinishStreams();
                system.CaptureStreams = false;
                CEntMan.DeleteEntity(map);
            }
            Assert.That(system.FileCount(Rifle), Is.EqualTo(previous));
        });
        TestContext.Out.WriteLine(line);
    }

    [Test]
    public async Task WorkerResultsReachTheDeviceInTheSameFrameAndMatchTheProfiler()
    {
        await Client.WaitAssertion(() =>
        {
            var system = Client.System<CMUAudioOcclusionSystem>();
            var engine = Client.System<AudioSystem>();
            var eyes = Client.ResolveDependency<IEyeManager>();
            var timing = Client.ResolveDependency<IGameTiming>();
            var profiler = Client.ResolveDependency<ProfManager>();
            var config = Client.ResolveDependency<IConfigurationManager>();
            var original = eyes.CurrentEye;
            var enabled = config.GetCVar(CVars.ProfEnabled);
            var map = Client.System<SharedMapSystem>().CreateMap(out var id, runMapInit: true);
            try
            {
                eyes.CurrentEye = new Eye { Position = new MapCoordinates(Vector2.Zero, id) };
                var local = MakeStream(map, new Vector2(1, 0), false);
                var projected = MakeStream(map, new Vector2(3, 0), true);
                for (var i = 0; i < 6; i++)
                    MakeStream(map, new Vector2(2, i), true);

                config.SetCVar(CVars.ProfEnabled, true);
                var reader = new CMUClientProfileReader(profiler.Buffer.IndexWriteOffset, system);
                system.CaptureStreams = true;
                system.TakeStreamCounts();
                var frame = (long) timing.CurFrame;
                var marker = profiler.WriteValue("Start Frame", frame);
                using (profiler.Group("Frame"))
                using (profiler.Group("Update"))
                using (profiler.Group("Entity"))
                {
                    system.FrameUpdate(0.1f);
                    // Mid-tick predicted calls still apply immediately.
                    system.ProcessStream(local.Uid, local.Audio, local.Transform, eyes.CurrentEye.Position);
                    Assert.That(local.Audio.Position, Is.EqualTo(local.Transform.LocalPosition));
                    using (profiler.Value("AudioSystem"))
                        engine.FrameUpdate(0.1f);
                    Assert.That(projected.Audio.Position, Is.Not.EqualTo(projected.Transform.LocalPosition));
                    system.FinishStreams();
                    Assert.That(projected.Audio.Position, Is.EqualTo(projected.Transform.LocalPosition));
                }
                profiler.MarkIndex(marker, ProfIndexType.Frame);

                reader.Read(profiler, -1);
                Assert.That(reader.PeakAudioFrame, Is.EqualTo(frame));
                Assert.That(reader.PeakAudioMs, Is.Positive);
                Assert.That(reader.PeakPass.Frame, Is.EqualTo(frame));
                Assert.That(reader.PeakPass.Submitted, Is.GreaterThanOrEqualTo(8));
                Assert.That(reader.PeakPass.Projections, Is.GreaterThanOrEqualTo(7));
                Assert.That(reader.PeakPass.FinishMs, Is.Positive);
                Assert.That(reader.PeakPass.SpanMs, Is.GreaterThanOrEqualTo(reader.PeakPass.CallbackMs));
                reader.ResetWindow();
                Assert.That(reader.PeakAudioFrame, Is.EqualTo(-1));

                // Removing a source between systems must discard its pending
                // submission, including when the state is reused immediately.
                system.CaptureStreams = false;
                system.FrameUpdate(0.1f);
                engine.FrameUpdate(0.1f);
                var oldPosition = projected.Transform.LocalPosition;
                CEntMan.DeleteEntity(projected.Uid);
                var next = MakeStream(map, new Vector2(8, 0), true);
                system.FinishStreams();
                Assert.That(next.Audio.Position, Is.Not.EqualTo(oldPosition));
                system.FrameUpdate(0.1f);
                engine.FrameUpdate(0.1f);
                system.FinishStreams();
                Assert.That(next.Audio.Position, Is.EqualTo(next.Transform.LocalPosition));
            }
            finally
            {
                system.FinishStreams();
                system.CaptureStreams = false;
                config.SetCVar(CVars.ProfEnabled, enabled);
                eyes.CurrentEye = original;
                CEntMan.DeleteEntity(map);
            }
        });
    }

    [Test]
    public async Task StockWorkerPassKeepsTheSameSpatialOutputsForMovingListeners()
    {
        var report = new List<string>();
        await Client.WaitAssertion(() =>
        {
            var map = Client.System<SharedMapSystem>().CreateMap(out var id, runMapInit: true);
            var eyes = Client.ResolveDependency<IEyeManager>();
            var original = eyes.CurrentEye;
            var eye = new Eye();
            var system = Client.System<CMUAudioOcclusionSystem>();
            var engine = Client.System<AudioSystem>();
            var xforms = Client.System<SharedTransformSystem>();
            var sources = new (EntityUid Uid, AudioComponent Audio, TransformComponent Transform)[120];
            var outputs = new (float Volume, float Obstruction, Vector2 Position, Vector2 Velocity)[sources.Length];
            var actors = new EntityUid[120];
            var stock = new long[31];
            var changed = new long[stock.Length];
            try
            {
                eyes.CurrentEye = eye;
                for (var i = 0; i < actors.Length; i++)
                {
                    actors[i] = CEntMan.SpawnAtPosition(i % 2 == 0 ? "CMMobHuman" : "CMXenoDrone",
                        new EntityCoordinates(map, new Vector2(1 + i % 12, i / 12 - 2)));
                }
                for (var i = 0; i < sources.Length; i++)
                {
                    var slot = i < 40 ? i : (i - 40) / 4;
                    sources[i] = MakeStream(map, new Vector2(2 + slot % 8, 1 + slot / 8), i >= 40, file: Variant(i));
                }

                foreach (var inactive in new[] { 0, 60 })
                {
                    for (var i = 40; i < 40 + inactive; i++)
                        SetPlaying(sources[i].Audio, false);
                    for (var sample = -6; sample < stock.Length; sample++)
                    {
                        eye.Position = new MapCoordinates(new Vector2(sample * 0.02f, 0.1f), id);
                        for (var i = 0; i < actors.Length; i++)
                        {
                            var shift = sample * (i % 2 == 0 ? 0.02f : -0.02f);
                            xforms.SetLocalPosition(actors[i], new Vector2(1 + i % 12 + shift, i / 12 - 2));
                        }
                        for (var i = 0; i < 40; i++)
                        {
                            var p = new Vector2(2 + i % 8 + 0.03f * sample, 1 + i / 8);
                            xforms.SetLocalPosition(sources[i].Uid, p);
                        }

                        for (var pass = 0; pass < 2; pass++)
                        {
                            var baseline = (sample + pass) % 2 == 0;
                            if (baseline)
                                engine.ProcessStreamOverride -= system.ProcessStream;
                            try
                            {
                                // Outside the batch the occlusion hook calls
                                // stock physics directly, without any reuse.
                                if (!baseline)
                                    system.FrameUpdate(0.1f);
                                var start = Stopwatch.GetTimestamp();
                                engine.FrameUpdate(0.1f);
                                system.FinishStreams();
                                var elapsed = Stopwatch.GetTimestamp() - start;
                                if (sample >= 0)
                                    (baseline ? stock : changed)[sample] = elapsed;
                            }
                            finally
                            {
                                if (baseline)
                                    engine.ProcessStreamOverride += system.ProcessStream;
                                system.FinishStreams();
                            }

                            for (var i = 0; i < sources.Length; i++)
                            {
                                var audio = sources[i].Audio;
                                if (!audio.Playing)
                                    continue;
                                var output = (audio.Volume, audio.Occlusion, audio.Position, audio.Velocity);
                                if (pass == 0)
                                    outputs[i] = output;
                                else if (outputs[i] != output)
                                    Assert.Fail($"Audio output changed on stream {i}, sample {sample}");
                            }
                        }
                    }

                    Array.Sort(stock);
                    Array.Sort(changed);
                    report.Add(FormattableString.Invariant(
                        $"CMU client audio workers 120 actors 120 streams inactive={inactive} stockMs={stock[15] * 1000d / Stopwatch.Frequency:F3} contentMs={changed[15] * 1000d / Stopwatch.Frequency:F3}"));
                }
            }
            finally
            {
                eyes.CurrentEye = original;
                CEntMan.DeleteEntity(map);
            }
        });
        foreach (var line in report)
            TestContext.Out.WriteLine(line);
    }

    [Test]
    public async Task WallAndVelocityChangesReachAnAlreadyPlayingSource()
    {
        await Client.WaitAssertion(() =>
        {
            var maps = Client.System<SharedMapSystem>();
            var physics = Client.System<SharedPhysicsSystem>();
            var system = Client.System<CMUAudioOcclusionSystem>();
            var map = maps.CreateMap(out var id, runMapInit: true);
            var grid = maps.CreateGridEntity(id);
            try
            {
                var floor = new Tile(Client.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
                for (var i = 0; i < 8; i++)
                    maps.SetTile(grid, new Vector2i(i, 0), floor);
                CEntMan.EnsureComponent<PhysicsComponent>(grid.Owner);
                physics.SetBodyType(grid.Owner, BodyType.Dynamic);
                var (uid, audio, transform) = MakeStream(grid.Owner, new Vector2(6.5f, 0.5f), true);
                Assert.That(transform.ParentUid, Is.EqualTo(grid.Owner));
                var listener = new MapCoordinates(new Vector2(0.5f), id);
                void Tick()
                {
                    system.FrameUpdate(1f / 30);
                    system.ProcessStream(uid, audio, transform, listener);
                    system.FinishStreams();
                }

                Tick();
                Assert.That(audio.Occlusion, Is.Zero);
                var wall = CEntMan.SpawnAtPosition("CMWallMetalAlmayer",
                    new EntityCoordinates(grid.Owner, new Vector2(3.5f, 0.5f)));
                Assert.That(physics.SetLinearVelocity(grid.Owner, new Vector2(0, 3), wakeBody: false), Is.True);
                Tick();
                Assert.That(audio.Occlusion, Is.Positive, "New cover should immediately muffle a stationary sound");
                Assert.That(audio.Velocity, Is.EqualTo(new Vector2(0, 3)));
                CEntMan.DeleteEntity(wall);
                Assert.That(physics.SetLinearVelocity(grid.Owner, new Vector2(0, -2), wakeBody: false), Is.True);
                Tick();
                Assert.That(audio.Occlusion, Is.Zero);
                Assert.That(audio.Velocity, Is.EqualTo(new Vector2(0, -2)));
            }
            finally
            {
                system.FinishStreams();
                CEntMan.DeleteEntity(map);
            }
        });
    }

    [Test]
    public async Task MuteReentryVolumeNearFieldAndFilterChangesTakeEffectImmediately()
    {
        await Client.WaitAssertion(() =>
        {
            var map = Client.System<SharedMapSystem>().CreateMap(out var id, runMapInit: true);
            var system = Client.System<CMUAudioOcclusionSystem>();
            var engine = Client.System<AudioSystem>();
            var (uid, audio, transform) = MakeStream(map, new Vector2(5, 0), true, 5f);
            system.CaptureStreams = true;
            system.TakeStreamCounts();
            try
            {
                CMUAudioOcclusionSystem.StreamCounts Process(MapCoordinates listener)
                {
                    system.FrameUpdate(1f / 30);
                    system.ProcessStream(uid, audio, transform, listener);
                    system.FinishStreams();
                    return system.TakeStreamCounts();
                }

                var origin = new MapCoordinates(Vector2.Zero, id);
                Assert.That(Process(origin).Writes, Is.EqualTo(3));
                Assert.That(Process(origin).Writes, Is.Zero);
                Assert.That(Process(MapCoordinates.Nullspace).Muted, Is.EqualTo(1));
                Assert.That(audio.Gain, Is.Zero);
                Assert.That(Process(MapCoordinates.Nullspace).Writes, Is.Zero);
                engine.SetVolume(uid, -6f, audio);
                Assert.That(Process(MapCoordinates.Nullspace).Volume, Is.EqualTo(1));
                Assert.That(Process(origin).Writes, Is.EqualTo(3));

                SetRange(audio, 4f);
                Assert.That(Process(origin).Muted, Is.EqualTo(1));
                Assert.That(Process(origin).RangeReads, Is.Zero);
                var near = new MapCoordinates(new Vector2(4.995f, 0), id);
                Assert.That(Process(near).Muted, Is.Zero);
                Assert.That(audio.Position, Is.EqualTo(near.Position));
                engine.SetVolume(uid, -12f, audio);
                Assert.That(Process(near).Occlusion, Is.EqualTo(1));
                Assert.That(audio.Volume, Is.EqualTo(-12f));
                audio.Occlusion = 1f;
                audio.Flags = AudioFlags.NoOcclusion;
                Assert.That(Process(near).Occlusion, Is.EqualTo(1));
                Assert.That(audio.Occlusion, Is.Zero);
            }
            finally
            {
                system.FinishStreams();
                system.CaptureStreams = false;
                CEntMan.DeleteEntity(map);
            }
        });
    }
}
