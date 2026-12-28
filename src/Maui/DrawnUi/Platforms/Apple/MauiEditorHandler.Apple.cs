 using CoreGraphics;
using Microsoft.Maui.Handlers;
using Microsoft.Maui.Platform;
using UIKit;

namespace DrawnUi.Controls;

 /// <summary>
 /// The handler of the native multiline text field on iOS and Mac Catalyst.
 /// </summary>
public partial class MauiEditorHandler : EditorHandler
{
    MauiTextView _control;

    protected override MauiTextView CreatePlatformView()
    {
        return new EditorTextView
        {
            InputAccessoryView = base.CreatePlatformView().InputAccessoryView // the Done bar above the keyboard
        };
    }

    protected override void ConnectHandler(MauiTextView platformView)
    {
        base.ConnectHandler(platformView);

        _control = platformView;

        var inner = platformView.ShouldChangeText;
        platformView.ShouldChangeText = (view, range, text) =>
        {
            if (text == "\n" && VirtualView is MauiEditor { MaxLines: 1 } editor)
            {
                editor.SubmitLine();
                return false;
            }

            return inner?.Invoke(view, range, text) ?? true;
        };

        ApplySettings();
    }

    protected override void DisconnectHandler(MauiTextView platformView)
    {
        base.DisconnectHandler(platformView);

        if (platformView != null)
            platformView.ShouldChangeText = null;

        platformView?.Dispose();  //MAUI is not disposing PlatformView in base, avoid the leak
        _control = null;

    }

    public override void PlatformArrange(Rect frame)
    {
        base.PlatformArrange(frame);

        ApplySettings();
    }


    void ApplySettings()
    {
        if (_control != null)
        {
            _control.BackgroundColor = UIColor.FromRGBA(0, 0, 0, 0);
            ApplyMaxLines();
        }
    }

    private void ApplyMaxLines()
    {
        if (_control is EditorTextView view && VirtualView is MauiEditor editor)
            view.IsSingleLine = editor.MaxLines == 1;
    }

    /// <summary>
    /// A text view that can be a single line: the text never wraps and scrolls sideways with the caret. Never read its
    /// LayoutManager: that switches the view to TextKit 1, which draws the line only as far as the field is wide.
    /// </summary>
    internal sealed class EditorTextView : MauiTextView
    {
        private const float LineWidth = 100000;
        private const float CaretMargin = 8;

        private bool _isSingleLine;
        private bool _inLayout;
        private nfloat _width = -1;

        public EditorTextView()
        {
            Changed += static (sender, _) => ((EditorTextView)sender).OnTextTyped();
            SelectionChanged += static (sender, _) => ((EditorTextView)sender).ScrollToCaret();
        }

        public bool IsSingleLine
        {
            get => _isSingleLine;
            set
            {
                if (_isSingleLine == value)
                    return;

                _isSingleLine = value;
                ApplyLines();
            }
        }

        public override string Text
        {
            get => base.Text;
            set
            {
                base.Text = value;
                if (_isSingleLine)
                    ApplyLines();
            }
        }

        private void OnTextTyped()
        {
            if (!_isSingleLine)
                return;

            SetNeedsLayout();
            LayoutIfNeeded();
            ScrollToCaret();
        }

        private void ApplyLines()
        {
            var container = TextContainer;
            container.WidthTracksTextView = !_isSingleLine;
            container.MaximumNumberOfLines = _isSingleLine ? (nuint)1 : 0;
            container.LineBreakMode = _isSingleLine ? UILineBreakMode.Clip : UILineBreakMode.WordWrap;
            container.Size = new CGSize(
                _isSingleLine ? LineWidth : Bounds.Width - TextContainerInset.Left - TextContainerInset.Right,
                nfloat.MaxValue);
            if (!_isSingleLine)
                ContentOffset = CGPoint.Empty;
            LayoutTextAgain();
            LayoutIfNeeded();
            ScrollToCaret();
        }

        private void LayoutTextAgain()
        {
            if (OperatingSystem.IsIOSVersionAtLeast(16) && TextLayoutManager is { } manager)
            {
                manager.InvalidateLayout(manager.DocumentRange);
                manager.EnsureLayout(manager.DocumentRange);
                manager.TextViewportLayoutController.LayoutViewport();
            }

            SetNeedsLayout();
            SetNeedsDisplay();
        }

        private CGRect TextBounds =>
            OperatingSystem.IsIOSVersionAtLeast(16) && TextLayoutManager is { } manager
                ? manager.UsageBoundsForTextContainer
                : new CGRect(CGPoint.Empty, AttributedText?.Size ?? CGSize.Empty); // iOS 15 has no layout manager to ask

        public override void LayoutSubviews()
        {
            base.LayoutSubviews();

            if (!_isSingleLine || _inLayout)
                return;

            _inLayout = true;

            // UITextView gives the container its own width again when its bounds change
            if (TextContainer.Size.Width != LineWidth)
            {
                TextContainer.Size = new CGSize(LineWidth, nfloat.MaxValue);
                LayoutTextAgain();
            }

            var width = TextBounds.Right + TextContainerInset.Left + TextContainerInset.Right + CaretMargin;
            var size = new CGSize(nfloat.Max(Bounds.Width, width), Bounds.Height);
            if (ContentSize != size)
                ContentSize = size;

            if (_width != Bounds.Width)
            {
                _width = Bounds.Width;
                ScrollToCaret();
            }

            _inLayout = false;
        }

        public override bool BecomeFirstResponder()
        {
            var became = base.BecomeFirstResponder();
            BeginInvokeOnMainThread(ScrollToCaret); // a tap sets the caret right after the focus
            return became;
        }

        public override bool ResignFirstResponder()
        {
            var resigned = base.ResignFirstResponder();
            ScrollToCaret();
            return resigned;
        }

        // without the focus the start of the text shows, as in a UITextField
        private void ScrollToCaret()
        {
            if (!_isSingleLine)
                return;

            var last = nfloat.Max(0, ContentSize.Width - Bounds.Width);
            var x = TextBounds.Left > Bounds.Width ? last : 0; // right-to-left text stands at the far end of the line
            if (IsFirstResponder && SelectedTextRange is { } selection)
            {
                var caret = GetCaretRectForPosition(selection.End);
                if (nfloat.IsInfinity(caret.X) || nfloat.IsNaN(caret.X))
                    return;

                x = ContentOffset.X;
                if (caret.Right + CaretMargin > x + Bounds.Width)
                    x = caret.Right + CaretMargin - Bounds.Width;
                if (caret.Left - CaretMargin < x)
                    x = caret.Left - CaretMargin;
                x = nfloat.Max(0, nfloat.Min(x, last));
            }

            if (x != ContentOffset.X || ContentOffset.Y != 0)
                SetContentOffset(new CGPoint(x, 0), false);
        }
    }

}

