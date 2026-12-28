using Android.Content;
using Android.Runtime;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using AndroidX.AppCompat.Widget;
using Microsoft.Maui.Handlers;
using System.Diagnostics.CodeAnalysis;
using Context = Android.Content.Context;
using Size = Microsoft.Maui.Graphics.Size;
using TextChangedEventArgs = Android.Text.TextChangedEventArgs;

#if NET9
using TView = AndroidX.AppCompat.Widget.AppCompatEditText;
#else
using TView = Microsoft.Maui.Platform.MauiAppCompatEditText;
#endif

namespace DrawnUi.Controls;
/*
public partial class MauiEditorHandler : EditorHandler
{
    AppCompatEditText _control;

    void ApplySettings()
    {
        if (_control != null)
        {
            _control.SetPadding(0, 0, 0, 0);
            _control.VerticalScrollBarEnabled = true;
            _control.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);

            _control.RequestLayout();
            _control.Invalidate();
        }
    }

    protected override void ConnectHandler(AppCompatEditText platformView)
    {
        base.ConnectHandler(platformView);

        _control = platformView;

        platformView.TextChanged += OnTextChanged;

        ApplySettings();

    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        Android.Graphics.Rect visibleRect = new();
        _control.GetLocalVisibleRect(visibleRect);

        //need this to apply our parent control new size to dynamic "Layout" property
        _control.RequestLayout();
        _control.Invalidate();


        if (_control.Layout != null)
        {
            Debug.WriteLine($"[LAYOUT] {_control.Layout.Width} {_control.Layout.Height}"); ;

            //var scrollAmount = _control.Layout.GetLineTop(_control.LineCount) - _control.Height;
            //if (scrollAmount > 0)
            //    _control.ScrollTo(0, scrollAmount);
            //else
            //    _control.ScrollTo(0, 0);


            int x = 0, y = 0;

            var scrollX = _control.ScrollX; // Current horizontal scroll position
            var contentWidth = _control.Layout.GetLineWidth(0); // Width of the content
            var controlWidth = _control.Width - _control.PaddingLeft - _control.PaddingRight; // Width of the control

            var scrollAmount = contentWidth - (controlWidth + scrollX);
            if (scrollAmount > 0)
            {
                x = (int)scrollAmount;
            }

            var scrollY = _control.Layout.GetLineTop(_control.LineCount) - _control.Height;
            // if there is no need to scroll, scrollAmount will be <=0
            if (scrollY > 0)
                y = scrollY;

            _control.ScrollTo(x, y);
        }
    }

    protected override void DisconnectHandler(AppCompatEditText platformView)
    {
        _control = null;

        platformView.TextChanged -= OnTextChanged;

        base.DisconnectHandler(platformView);
    }

}
*/

public partial class MauiEditorHandler : EditorHandler
{
    AppCompatEditText _control;

    protected override void ConnectHandler(TView platformView)
    {
        base.ConnectHandler(platformView);

        _control = platformView;

#if NET9

        platformView.TextChanged += OnTextChanged;

#endif

    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        Android.Graphics.Rect visibleRect = new();
        _control.GetLocalVisibleRect(visibleRect);

        _control.RequestLayout();
        _control.Invalidate();

        if (_control.Layout != null && !_isSingleLine) // a single line scrolls sideways with its caret
        {
            var scrollAmount = _control.Layout.GetLineTop(_control.LineCount) - _control.Height;
            // if there is no need to scroll, scrollAmount will be <=0
            if (scrollAmount > 0)
                _control.ScrollTo(0, scrollAmount);
            else
                _control.ScrollTo(0, 0);
        }
    }


    void ApplySettings()
    {
        if (_control != null)
        {
            if (_control is SubclassedAppCompatEditText custom)
            {
                custom.SetReturnType(Control.ReturnType);
            }

#if NET9

            _control.SetPadding(0, 0, 0, 0);

#endif

            _control.VerticalScrollBarEnabled = Control.MaxLines != 1;
            _control.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
            ApplyMaxLines();
        }
    }

    private bool _isSingleLine;

    private void ApplyMaxLines()
    {
        if (_control == null || Control == null)
            return;

        var single = Control.MaxLines == 1;
        if (single)
        {
            if (!_isSingleLine || (_control.InputType & Android.Text.InputTypes.TextFlagMultiLine) != 0)
                _control.SetSingleLine(true);
        }
        else if (_isSingleLine)
        {
            _control.SetSingleLine(false);
            _control.SetHorizontallyScrolling(false);
        }

        // only while it is a single line: a listener changes what Enter does
        if (single && !_isSingleLine)
            _control.EditorAction += OnEditorAction;
        else if (!single && _isSingleLine)
            _control.EditorAction -= OnEditorAction;

        _isSingleLine = single;
    }

    private void OnEditorAction(object sender, TextView.EditorActionEventArgs e)
    {
        e.Handled = true;
        if (e.Event?.Action != KeyEventActions.Down) // a hardware Enter comes twice, down and up
            Control?.SubmitLine();
    }

    public override void PlatformArrange(Rect frame)
    {
        base.PlatformArrange(frame);

        ApplySettings();
    }

    protected override void DisconnectHandler(TView platformView)
    {
        _control = null;

        platformView.TextChanged -= OnTextChanged;
        if (_isSingleLine)
            platformView.EditorAction -= OnEditorAction;

        base.DisconnectHandler(platformView);

        platformView?.Dispose();
    }

    private MauiEditor Control;

    protected override TView CreatePlatformView()
    {
        //var native = base.CreatePlatformView();
        Control = this.VirtualView as MauiEditor;

        var editText = new SubclassedAppCompatEditText(Context)
        {
            ImeOptions = ImeAction.Done,
            Gravity = GravityFlags.Top,
            TextAlignment = Android.Views.TextAlignment.ViewStart,
        };

        editText.SetSingleLine(false);
        editText.SetHorizontallyScrolling(false);

        return editText;

        //return base.CreatePlatformView();
    }

    //public override Size GetDesiredSize(double widthConstraint, double heightConstraint)
    //{
    //    return base.GetDesiredSize(widthConstraint, heightConstraint);
    //}

    private bool once;

    public override void SetVirtualView(IView view)
    {
        base.SetVirtualView(view);

        // not before the text and the keyboard are mapped: a switch to a single line sets the native text again
        ApplySettings();

        // TODO: NET8 issoto - Remove the casting once we can set the TPlatformView generic type as MauiAppCompatEditText
        if (!once && PlatformView is SubclassedAppCompatEditText editText)
            editText.SelectionChanged += MyOnSelectionChanged;

        once = true;
    }

    private void MyOnSelectionChanged(object? sender, EventArgs e)
    {
        var cursorPosition = GetCursorPosition(PlatformView);
        var selectedTextLength = GetSelectedTextLength(PlatformView);

        if (VirtualView.CursorPosition != cursorPosition) 
            VirtualView.CursorPosition = cursorPosition;

        if (VirtualView.SelectionLength != selectedTextLength)
            VirtualView.SelectionLength = selectedTextLength;
    }

    int GetCursorPosition(EditText editText, int cursorOffset = 0)
    {
        var newCursorPosition = editText.SelectionStart + cursorOffset;
        return Math.Max(0, newCursorPosition);
    }

    int GetSelectedTextLength(EditText editText)
    {
        var selectedLength = editText.SelectionEnd - editText.SelectionStart;
        return Math.Max(0, selectedLength);
    }

    public class SubclassedAppCompatEditText : TView
    {

        public void SetReturnType(ReturnType returnType)
        {
            ImeAction imeOptions;

            switch (returnType)
            {
            case ReturnType.Done:
            imeOptions = ImeAction.Done;
            break;
            case ReturnType.Go:
            imeOptions = ImeAction.Go;
            break;
            case ReturnType.Next:
            imeOptions = ImeAction.Next;
            break;
            case ReturnType.Search:
            imeOptions = ImeAction.Search;
            break;
            case ReturnType.Send:
            imeOptions = ImeAction.Send;
            break;
            default:
            imeOptions = ImeAction.Unspecified;
            break;
            }

            ImeOptions = imeOptions;

            RequestLayout();
        }

        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
        }

        // DrawnUI places this view, so nobody else finishes a layout the view asks for itself (its text changed), and
        // while one is pending Android does not scroll to the caret
        public override bool OnPreDraw()
        {
            if (IsLayoutRequested && Width > 0)
            {
                Measure(
                    MeasureSpec.MakeMeasureSpec(Width, MeasureSpecMode.Exactly),
                    MeasureSpec.MakeMeasureSpec(Height, MeasureSpecMode.Exactly));
                Layout(Left, Top, Right, Bottom);
            }

            return base.OnPreDraw();
        }

        protected override void OnSelectionChanged(int selStart, int selEnd)
        {
            base.OnSelectionChanged(selStart, selEnd);

            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        public new event EventHandler? SelectionChanged;

#if NET9
        protected SubclassedAppCompatEditText(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
        { }

        public SubclassedAppCompatEditText([NotNull] Context context) : base(context)
        { }

        public SubclassedAppCompatEditText([NotNull] Context context, IAttributeSet attrs) : base(context, attrs)
        { }

        public SubclassedAppCompatEditText([NotNull] Context context, IAttributeSet attrs, int defStyleAttr) : base(context, attrs, defStyleAttr)
        { }
#else

        public SubclassedAppCompatEditText([NotNull] Context context) : base(context)
        { }


#endif



        public override IInputConnection OnCreateInputConnection(EditorInfo outAttrs)
        {
            RequestLayout();

            Invalidate();

            var conn = base.OnCreateInputConnection(outAttrs);

            if (ImeOptions != ImeAction.Unspecified)
            {
                outAttrs.ImeOptions &= ~Android.Views.InputMethods.ImeFlags.NoEnterAction;
            }

            return conn;
        }
    }
}
