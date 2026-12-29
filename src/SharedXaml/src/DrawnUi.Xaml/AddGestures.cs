using System.Runtime.CompilerServices;
using System.Windows.Input;
using AppoMobi.Gestures;
using AppoMobi.Specials;
using DrawnUi.Draw;

namespace DrawnUi.Xaml.Draw;

/// <summary>
/// The attached properties of DrawnUI's MAUI AddGestures on top of the web control's own Tapped and LongPressing:
/// a control with a command is also a button for the keyboard and for screen readers.
/// </summary>
public static class AddGestures
{
    /// <summary>Lets the ripple start before the command does its work, as on MAUI.</summary>
    public static int CommandDelayMs = 6;

    static readonly ConditionalWeakTable<SkiaControl, Attached> All = new();

    public static readonly BindableProperty CommandTappedProperty = Create("CommandTapped", typeof(ICommand));

    public static readonly BindableProperty CommandTappedParameterProperty = Create("CommandTappedParameter", typeof(object));

    public static readonly BindableProperty CommandLongPressingProperty = Create("CommandLongPressing", typeof(ICommand));

    public static readonly BindableProperty CommandLongPressingParameterProperty = Create("CommandLongPressingParameter", typeof(object));

    public static readonly BindableProperty CommandPressedProperty = Create("CommandPressed", typeof(ICommand));

    public static readonly BindableProperty AnimationTappedProperty = Create("AnimationTapped", typeof(SkiaTouchAnimation), SkiaTouchAnimation.None);

    public static readonly BindableProperty AnimationPressedProperty = Create("AnimationPressed", typeof(SkiaTouchAnimation), SkiaTouchAnimation.None);

    public static readonly BindableProperty TouchEffectColorProperty = Create("TouchEffectColor", typeof(Color), Colors.White);

    public static ICommand GetCommandTapped(BindableObject view) => (ICommand)view.GetValue(CommandTappedProperty);

    public static void SetCommandTapped(BindableObject view, ICommand value) => view.SetValue(CommandTappedProperty, value);

    public static object GetCommandTappedParameter(BindableObject view) => view.GetValue(CommandTappedParameterProperty);

    public static void SetCommandTappedParameter(BindableObject view, object value) => view.SetValue(CommandTappedParameterProperty, value);

    public static ICommand GetCommandLongPressing(BindableObject view) => (ICommand)view.GetValue(CommandLongPressingProperty);

    public static void SetCommandLongPressing(BindableObject view, ICommand value) => view.SetValue(CommandLongPressingProperty, value);

    public static object GetCommandLongPressingParameter(BindableObject view) => view.GetValue(CommandLongPressingParameterProperty);

    public static void SetCommandLongPressingParameter(BindableObject view, object value) => view.SetValue(CommandLongPressingParameterProperty, value);

    public static ICommand GetCommandPressed(BindableObject view) => (ICommand)view.GetValue(CommandPressedProperty);

    public static void SetCommandPressed(BindableObject view, ICommand value) => view.SetValue(CommandPressedProperty, value);

    public static SkiaTouchAnimation GetAnimationTapped(BindableObject view) => (SkiaTouchAnimation)view.GetValue(AnimationTappedProperty);

    public static void SetAnimationTapped(BindableObject view, SkiaTouchAnimation value) => view.SetValue(AnimationTappedProperty, value);

    public static SkiaTouchAnimation GetAnimationPressed(BindableObject view) => (SkiaTouchAnimation)view.GetValue(AnimationPressedProperty);

    public static void SetAnimationPressed(BindableObject view, SkiaTouchAnimation value) => view.SetValue(AnimationPressedProperty, value);

    public static Color GetTouchEffectColor(BindableObject view) => (Color)view.GetValue(TouchEffectColorProperty);

    public static void SetTouchEffectColor(BindableObject view, Color value) => view.SetValue(TouchEffectColorProperty, value);

    static BindableProperty Create(string name, Type type, object defaultValue = null)
        => BindableProperty.CreateAttached(name, type, typeof(AddGestures), defaultValue, propertyChanged: OnChanged);

    static void OnChanged(BindableObject view, object oldValue, object newValue)
    {
        if (view is SkiaControl control)
            All.GetValue(control, _ => new Attached()).Update(control);
    }

    static void Run(ICommand command, object parameter, SkiaControl control)
        => Tasks.StartDelayed(TimeSpan.FromMilliseconds(CommandDelayMs), () => OnUiThread(() => command.Execute(parameter ?? control.BindingContext)));

#if DESKTOP

    // the delay ends on a pool thread, a command may touch native controls
    static void OnUiThread(Action action) => MainThread.BeginInvokeOnMainThread(action);

#else

    // the browser has one thread
    static void OnUiThread(Action action) => action();

#endif

    static void Play(SkiaControl control, SkiaTouchAnimation animation, SkiaGesturesParameters args, GestureEventProcessingInfo apply)
    {
        if (animation == SkiaTouchAnimation.None || !SkiaControl.IsPrimaryPointer(args))
            return;

        if (animation == SkiaTouchAnimation.Ripple)
        {
            var point = control.GetOffsetInsideControlInPoints(new System.Drawing.PointF(apply.MappedLocation.X, apply.MappedLocation.Y), apply.ChildOffset);
            control.PlayRippleAnimation(GetTouchEffectColor(control), point.X, point.Y);
        }
        else if (animation == SkiaTouchAnimation.Shimmer)
        {
            control.PlayShimmerAnimation(GetTouchEffectColor(control), 150, 33, 500);
        }
    }

    /// <summary>Which events of one control are used now: a control without a command must let taps through.</summary>
    sealed class Attached
    {
        bool _tapped;
        bool _longPressing;
        bool _gestures;

        public void Update(SkiaControl control)
        {
            if (_tapped != (GetCommandTapped(control) != null))
            {
                _tapped = !_tapped;
                if (_tapped)
                    control.Tapped += OnTapped;
                else
                    control.Tapped -= OnTapped;
            }

            if (_longPressing != (GetCommandLongPressing(control) != null))
            {
                _longPressing = !_longPressing;
                if (_longPressing)
                    control.LongPressing += OnLongPressing;
                else
                    control.LongPressing -= OnLongPressing;
            }

            var gestures = GetCommandPressed(control) != null
                || GetAnimationPressed(control) != SkiaTouchAnimation.None
                || GetAnimationTapped(control) != SkiaTouchAnimation.None;

            if (_gestures != gestures)
            {
                _gestures = gestures;
                if (_gestures)
                    control.ConsumeGestures += OnGestures;
                else
                    control.ConsumeGestures -= OnGestures;
            }
        }

        static void OnTapped(object sender, ControlTappedEventArgs e)
        {
            var control = (SkiaControl)sender;
            if (GetCommandTapped(control) is not { } command)
                return;

            Play(control, GetAnimationTapped(control), e.Parameters, e.ProcessingInfo);
            Run(command, GetCommandTappedParameter(control), control);
        }

        static void OnLongPressing(object sender, ControlTappedEventArgs e)
        {
            var control = (SkiaControl)sender;
            if (GetCommandLongPressing(control) is { } command)
                Run(command, GetCommandLongPressingParameter(control), control);
        }

        // never consumes: children and the control itself still get the gesture
        static void OnGestures(object sender, SkiaGesturesInfo e)
        {
            var control = (SkiaControl)sender;

            if (e.Args.Type == TouchActionResult.Down)
            {
                Play(control, GetAnimationPressed(control), e.Args, e.Info);
                GetCommandPressed(control)?.Execute(control.BindingContext);
            }
            else if (e.Args.Type == TouchActionResult.Tapped && GetCommandTapped(control) == null)
            {
                Play(control, GetAnimationTapped(control), e.Args, e.Info);
            }
        }
    }
}
