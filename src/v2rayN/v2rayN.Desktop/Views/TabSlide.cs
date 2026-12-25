using System.Diagnostics;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

// Two critically damped edges keep their velocity on retarget. The leading
// edge moves slightly faster. Both tab strips use the same frame clock.
internal sealed class TabSlide(Control owner, Action<Rect, Color> paint)
{
    private bool _queued;
    private long _lastFrame;
    private Rect _target;

    private void Paint() => paint(new Rect(_left.X, _target.Y,
        Math.Max(0, _right.X - _left.X), _target.Height), Color);

    private void QueueFrame()
    {
        if (_queued || TopLevel.GetTopLevel(owner) is not { } window) return;
        _queued = true;
        window.RequestAnimationFrame(_ =>
        {
            _queued = false;
            if (!owner.IsEffectivelyVisible) { Snap(); Paint(); return; }
            var now = Stopwatch.GetTimestamp();
            var moving = Advance(Stopwatch.GetElapsedTime(_lastFrame, now).TotalSeconds);
            _lastFrame = now;
            Paint();
            if (moving) QueueFrame();
        });
    }

    private sealed class Edge
    {
        public double X, Velocity, Target, Rate;
        public void Snap() { X = Target; Velocity = 0; }
        public void Step(double dt)
        {
            var gap = X - Target;
            var impulse = (Velocity + Rate * gap) * dt;
            var decay = Math.Exp(-Rate * dt);
            X = Target + (gap + impulse) * decay;
            Velocity = (Velocity - Rate * impulse) * decay;
        }
        public bool Done => Math.Abs(X - Target) < .12 && Math.Abs(Velocity) < 3;
    }

    private readonly Edge _left = new(), _right = new();
    private Color _from, _to;
    private double _elapsed, _fade;
    private Color Color { get; set; }

    public void MoveTo(Rect target, Color color, bool animate)
    {
        _target = target;
        _left.Target = target.X;
        _right.Target = target.Right;
        var delta = (_left.Target + _right.Target - _left.X - _right.X) / 2;
        var duration = .32 * (1 + .18 * Math.Clamp(Math.Abs(delta) / 60 - 1, 0, 1));
        _left.Rate = 6.64 / duration * (1 - .1 * Math.Sign(delta));
        _right.Rate = 6.64 / duration * (1 + .1 * Math.Sign(delta));
        _elapsed = 0;
        _fade = duration * .79;
        _from = Color;
        _to = color;
        if (animate && owner.IsEffectivelyVisible && TopLevel.GetTopLevel(owner) != null && AvaUtils.AnimationsEnabled())
        {
            _lastFrame = Stopwatch.GetTimestamp();
            QueueFrame();
        }
        else Snap();
        Paint();
    }

    private void Snap() { _left.Snap(); _right.Snap(); Color = _from = _to; }

    private bool Advance(double seconds)
    {
        _left.Step(seconds);
        _right.Step(seconds);
        _elapsed += seconds;
        if (_left.Done && _right.Done && _elapsed >= _fade) { Snap(); return false; }
        var mix = Ease(Math.Min(1, _elapsed / _fade));
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * mix);
        Color = Color.FromRgb(Channel(_from.R, _to.R), Channel(_from.G, _to.G), Channel(_from.B, _to.B));
        return true;
    }

    // Same cubic-bezier(.27,.1,.16,1) as the reviewed preview.
    private static double Ease(double x)
    {
        static double Curve(double t, double a, double b) =>
            3 * t * (1 - t) * (a * (1 - t) + b * t) + t * t * t;
        double low = 0, high = 1;
        for (var i = 0; i < 12; i++)
        {
            var t = (low + high) / 2;
            if (Curve(t, .27, .16) < x) low = t; else high = t;
        }
        return Curve((low + high) / 2, .1, 1);
    }
}
