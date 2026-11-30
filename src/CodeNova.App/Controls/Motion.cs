using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using CodeNova.App.Services;

namespace CodeNova.App.Controls;

/// <summary>Direction a panel comes in from.</summary>
public enum MotionFrom
{
    None,
    Below,
    Left,
    Right
}

/// <summary>
/// Short, GPU-cheap transitions for switching panels and tabs: fade + a few pixels of slide (opacity and render
/// transform only – no layout work per frame), and smooth sizing of the side bar and bottom panel. Everything is
/// skipped when "Smooth animations" is off in the settings.
/// <para>XAML: <c>ctl:Motion.Enter="Below"</c> plays the transition whenever the element becomes visible.</para>
/// </summary>
public static class Motion
{
    public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(140);
    public static readonly TimeSpan Normal = TimeSpan.FromMilliseconds(190);

    private static readonly ConditionalWeakTable<Visual, CancellationTokenSource> Running = new();
    private static readonly ConditionalWeakTable<object, CancellationTokenSource> Sizing = new();

    public static bool Enabled => AppHost.Settings.Animations;

    public static readonly AttachedProperty<MotionFrom> EnterProperty =
        AvaloniaProperty.RegisterAttached<Control, MotionFrom>("Enter", typeof(Motion));

    public static MotionFrom GetEnter(Control c) => c.GetValue(EnterProperty);

    public static void SetEnter(Control c, MotionFrom value) => c.SetValue(EnterProperty, value);

    static Motion()
    {
        Visual.IsVisibleProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            if (e.NewValue is true && c.GetValue(EnterProperty) is var from && from != MotionFrom.None) Play(c, from);
        });
    }

    /// <summary>Fades the element in and slides it the last few pixels (cancels a transition still running on it).</summary>
    /// <remarks>
    /// Driven by a frame timer that sets Opacity and the TranslateTransform directly: Avalonia's Animation.RunAsync
    /// cannot target a transform object (InvalidCastException "TranslateTransform to Visual" in 0.0.5 – 0.0.8).
    /// </remarks>
    public static void Play(Visual target, MotionFrom from = MotionFrom.None, TimeSpan? duration = null, double startOpacity = 0)
    {
        if (Running.TryGetValue(target, out var old))
        {
            old.Cancel();
            Running.Remove(target);
        }

        TranslateTransform? translate = null;
        if (from != MotionFrom.None)
        {
            if (target.RenderTransform is null) target.RenderTransform = new TranslateTransform();
            translate = target.RenderTransform as TranslateTransform;
        }

        if (!Enabled)
        {
            target.Opacity = 1;
            if (translate is not null) translate.X = translate.Y = 0;
            return;
        }

        var (dx, dy) = from switch
        {
            MotionFrom.Below => (0d, 10d),
            MotionFrom.Left => (-14d, 0d),
            MotionFrom.Right => (14d, 0d),
            _ => (0d, 0d)
        };
        var cts = new CancellationTokenSource();
        Running.Add(target, cts);
        var time = (duration ?? Normal).TotalMilliseconds;
        var easing = new CubicEaseOut();
        var watch = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(8) };

        void Apply(double t)
        {
            var e = easing.Ease(t);
            target.Opacity = startOpacity + (1 - startOpacity) * e;
            if (translate is null) return;
            translate.X = dx * (1 - e);
            translate.Y = dy * (1 - e);
        }

        Apply(0);
        timer.Tick += (_, _) =>
        {
            // Replaced by a newer transition on the same element: that one owns the values now.
            if (cts.IsCancellationRequested)
            {
                timer.Stop();
                return;
            }

            var t = Math.Min(1, watch.Elapsed.TotalMilliseconds / time);
            Apply(t);
            if (t < 1) return;
            timer.Stop();
            if (Running.TryGetValue(target, out var current) && current == cts) Running.Remove(target);
        };
        timer.Start();
    }

    /// <summary>
    /// Animates a size (grid column width / row height) from <paramref name="from"/> to <paramref name="to"/>.
    /// Calls <paramref name="apply"/> every frame and <paramref name="done"/> at the end; jumps right away when animations are off.
    /// </summary>
    public static void Size(object key, double from, double to, Action<double> apply, Action? done = null, TimeSpan? duration = null)
    {
        if (Sizing.TryGetValue(key, out var old))
        {
            old.Cancel();
            Sizing.Remove(key);
        }

        if (!Enabled || Math.Abs(to - from) < 1)
        {
            apply(to);
            done?.Invoke();
            return;
        }

        var cts = new CancellationTokenSource();
        Sizing.Add(key, cts);
        var time = (duration ?? Normal).TotalMilliseconds;
        var easing = new CubicEaseOut();
        var watch = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(8) };
        apply(from);
        timer.Tick += (_, _) =>
        {
            if (cts.IsCancellationRequested)
            {
                timer.Stop();
                return;
            }

            var t = Math.Min(1, watch.Elapsed.TotalMilliseconds / time);
            apply(from + (to - from) * easing.Ease(t));
            if (t < 1) return;
            timer.Stop();
            Sizing.Remove(key);
            done?.Invoke();
        };
        timer.Start();
    }
}
