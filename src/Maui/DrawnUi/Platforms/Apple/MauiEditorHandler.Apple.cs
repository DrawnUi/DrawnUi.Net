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

    protected override void ConnectHandler(MauiTextView platformView)
    {
        base.ConnectHandler(platformView);

        _control = platformView;

        var inner = platformView.ShouldChangeText;
        platformView.ShouldChangeText = (view, range, text) =>
        {
            if (text == "\n" && VirtualView is MauiEditor { MaxLines: 1 } editor)
            {
                ((IEditor)editor).Completed();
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
        if (_control == null || VirtualView is not MauiEditor editor)
            return;

        var single = editor.MaxLines == 1;
        var container = _control.TextContainer;
        if (container.WidthTracksTextView != single)
            return; // already so

        // one line as wide as its text: the field scrolls sideways with the caret
        container.WidthTracksTextView = !single;
        container.MaximumNumberOfLines = single ? (nuint)1 : 0;
        container.Size = new CoreGraphics.CGSize(single ? 10000 : _control.Bounds.Width, nfloat.MaxValue);
    }

}

