using System.Diagnostics;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

// Toolbar reveals change layout as they play. A second click reverses from
// the displayed position, and data refreshes leave the current run alone.
internal sealed class ToolbarReveal(Control owner, Action<double> render, int milliseconds = 200)
{
    private int _revision;
    public bool IsOpen { get; private set; }
    public double Progress { get; private set; }

    public void Set(bool open, bool animate = true)
    {
        if (IsOpen == open) return;
        IsOpen = open;
        var revision = ++_revision;
        var from = Progress;
        var to = open ? 1d : 0d;
        if (!animate || from == to || !owner.IsEffectivelyVisible ||
            TopLevel.GetTopLevel(owner) is not { } window || !AvaUtils.AnimationsEnabled())
        {
            Finish();
            return;
        }

        var start = Stopwatch.GetTimestamp();
        var duration = milliseconds * Math.Sqrt(Math.Abs(to - from));
        void Frame(TimeSpan _)
        {
            if (revision != _revision) return;
            var t = Stopwatch.GetElapsedTime(start).TotalMilliseconds / duration;
            if (t >= 1 || !owner.IsEffectivelyVisible)
            {
                Finish();
                return;
            }
            Progress = to + (from - to) * Math.Pow(1 - t, 3);
            render(Progress);
            window.RequestAnimationFrame(Frame);
        }
        render(from);
        window.RequestAnimationFrame(Frame);
    }

    public void Finish()
    {
        _revision++;
        Progress = IsOpen ? 1 : 0;
        render(Progress);
    }
}
