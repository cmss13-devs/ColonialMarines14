using System.Diagnostics;
using Content.Shared.CMU14.ZLevels.Core.Components;

namespace Content.Client.CMU14.Audio;

public sealed partial class CMUAudioOcclusionSystem
{
    [Flags]
    private enum StreamWork : byte
    {
        None = 0,
        Volume = 1,
        Occlusion = 2,
        Position = 4,
        Velocity = 8,
        RangeRead = 16,
        PlaybackRead = 32,
        Quiet = 64,
        Muted = 128,
    }

    internal struct StreamCounts
    {
        public int Updates;
        public int Visits;
        public int Projections;
        public int Finished;
        public int Muted;
        public int Volume;
        public int Occlusion;
        public int Position;
        public int Velocity;
        public int RangeReads;
        public int PlaybackReads;
        public long LongestCallback;
        public long LongestSpan;
        public readonly double MaxCallbackMs => LongestCallback * 1000.0 / Stopwatch.Frequency;
        public readonly double MaxSpanMs => LongestSpan * 1000.0 / Stopwatch.Frequency;
        public readonly int Writes => Volume + Occlusion + Position + Velocity;
    }

    [Dependency] private Robust.Shared.Timing.IGameTiming _timing = default!;

    // The profiler reads up to eight completed frames on its next update.
    // Match by engine frame so a slow dispatch can't get paired with the
    // source count from an unrelated busy tick in the same report.
    internal readonly record struct AudioPass(long Frame, int Visits, int Projections, int Inactive,
        int Submitted, double CallbackMs, double SpanMs, double FinishMs);
    private readonly AudioPass[] _passes = new AudioPass[16];

    internal AudioPass GetPass(long frame)
    {
        var pass = _passes[frame & 15];
        return pass.Frame == frame ? pass : default;
    }

    internal bool CaptureStreams;
    private StreamCounts _work;

    internal StreamCounts TakeStreamCounts()
    {
        var counts = _work;
        _work = default;
        return counts;
    }

    internal void FinishStreams()
    {
        var capture = CaptureStreams && _processing;
        _processing = false;
        if (_pending != 0 || capture)
            SubmitSources(capture);
        if (_refreshFiles != 0)
            RefreshFiles();
    }

    private void SubmitSources(bool capture)
    {
        var start = capture ? Stopwatch.GetTimestamp() : 0;
        var before = _work;
        var first = long.MaxValue;
        var last = long.MinValue;
        var longest = 0L;
        var submitted = 0;
        _pending = 0;
        foreach (var (uid, stream) in _streams)
        {
            if (stream.Pending is { } pending)
            {
                stream.Pending = null;
                submitted++;
                try
                {
                    stream.Work = UpdateSource(stream, pending.Audio, pending.Transform, pending.Listener, pending.Spatial);
                }
                catch (Exception e)
                {
                    // Match the engine's worker isolation. One broken source
                    // must not prevent the other voices from being submitted.
                    stream.Valid = stream.RangeKnown = stream.Quiet = stream.Muted = false;
                    stream.Work = StreamWork.None;
                    Log.Error($"Could not update audio source {uid}: {e}");
                }
            }

            if (!capture || stream.Batch != _batch)
                continue;

            first = Math.Min(first, stream.Begin);
            last = Math.Max(last, stream.End);
            longest = Math.Max(longest, stream.End - stream.Begin);
            CountSource(uid, stream.Work);
        }

        var visits = _work.Visits - before.Visits;
        if (!capture || visits == 0)
            return;

        _work.Updates++;
        _work.LongestCallback = Math.Max(_work.LongestCallback, longest);
        _work.LongestSpan = Math.Max(_work.LongestSpan, last - first);
        var frame = (long) _timing.CurFrame;
        const double ms = 1000d;
        _passes[frame & 15] = new AudioPass(frame, visits, _work.Projections - before.Projections,
            _work.Finished - before.Finished, submitted, longest * ms / Stopwatch.Frequency,
            (last - first) * ms / Stopwatch.Frequency, (Stopwatch.GetTimestamp() - start) * ms / Stopwatch.Frequency);
    }

    private void CountSource(EntityUid uid, StreamWork work)
    {
        _work.Visits++;
        if (HasComp<CMUZAudioProjectionComponent>(uid))
            _work.Projections++;
        if ((work & StreamWork.Quiet) != 0)
            _work.Finished++;
        if ((work & StreamWork.Muted) != 0)
            _work.Muted++;
        if ((work & StreamWork.Volume) != 0)
            _work.Volume++;
        if ((work & StreamWork.Occlusion) != 0)
            _work.Occlusion++;
        if ((work & StreamWork.Position) != 0)
            _work.Position++;
        if ((work & StreamWork.Velocity) != 0)
            _work.Velocity++;
        if ((work & StreamWork.RangeRead) != 0)
            _work.RangeReads++;
        if ((work & StreamWork.PlaybackRead) != 0)
            _work.PlaybackReads++;
    }
}
