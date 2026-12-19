using System.Diagnostics;

namespace MCintoSM64.Core.Render;

/// <summary>
/// Frame-rate limit (60, 30 or none) and a meter of the frames that reached the
/// screen. A renderer time of 2 ms says nothing about smoothness: the editor
/// only draws when something changes. <see cref="Fps"/> measures the time
/// between two frames that were really shown.
/// </summary>
public sealed class FrameRate
{
    private readonly Queue<double> _shown = new();
    private double _lastShown = -1;

    public FrameRate(int limit = 60) => Limit = limit;

    /// <summary>0 = no limit; otherwise 30 or 60 frames per second.</summary>
    public int Limit { get; set; }

    /// <summary>Time between two frames for a limit, in ms (0 = no limit).</summary>
    public static double TargetMsFor(int limit) => limit <= 0 ? 0 : 1000.0 / limit;

    /// <summary>Time between two frames for the current limit, in ms.</summary>
    public double TargetMs => TargetMsFor(Limit);

    /// <summary>Monotonic clock, in ms.</summary>
    public static double NowMs => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    /// <summary>How long the next frame must still wait, in ms.</summary>
    public double WaitMs(double nowMs)
    {
        double target = TargetMs;
        if (target <= 0 || _lastShown < 0)
        {
            return 0;
        }

        return Math.Max(0, _lastShown + target - nowMs);
    }

    /// <summary>Frames per second over the frames of the last second (0 = too few).</summary>
    public double Fps
    {
        get
        {
            if (_shown.Count < 2)
            {
                return 0;
            }

            double span = _lastShown - _shown.Peek();
            return span <= 0 ? 0 : (_shown.Count - 1) * 1000.0 / span;
        }
    }

    /// <summary>Number of frames kept by the meter.</summary>
    public int Frames => _shown.Count;

    /// <summary>Note a frame that is now on the screen.</summary>
    public void Record(double nowMs)
    {
        _lastShown = nowMs;
        _shown.Enqueue(nowMs);
        while (_shown.Count > 1 && nowMs - _shown.Peek() > 1000)
        {
            _shown.Dequeue();
        }
    }

    public void Reset()
    {
        _shown.Clear();
        _lastShown = -1;
    }
}
