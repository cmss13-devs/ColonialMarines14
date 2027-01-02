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
        // Only inspect worker output after the stock AudioSystem joins, and
        // only when someone requested a capture. No atomic counters per write.
        if (CaptureStreams && _processing)
        {
            var before = _work.Visits;
            var first = long.MaxValue;
            var last = long.MinValue;
            foreach (var (uid, stream) in _streams)
            {
                if (stream.Batch != _batch)
                    continue;

                var work = stream.Work;
                first = Math.Min(first, stream.Begin);
                last = Math.Max(last, stream.End);
                _work.LongestCallback = Math.Max(_work.LongestCallback, stream.End - stream.Begin);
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

            if (before != _work.Visits)
            {
                _work.Updates++;
                _work.LongestSpan = Math.Max(_work.LongestSpan, last - first);
            }
        }

        _processing = false;
        if (_refreshFiles != 0)
            RefreshFiles();
    }
}
