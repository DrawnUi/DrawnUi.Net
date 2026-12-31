using AppoMobi.Gestures;

namespace DrawnUi.Views;

public partial class Canvas
{
    public HashSet<ISkiaGestureListener> ReceivedInput { get; } = new();

    public Dictionary<Guid, ISkiaGestureListener> HadInput { get; } = new();

    // FocusedChild as of the last Down — detects focus claimed during the current gesture.
    private ISkiaGestureListener _focusedChildAtDown;

    public event EventHandler? Tapped;

    protected bool IsSavedGesture(TouchActionResult type)
    {
        return type == TouchActionResult.Panning || type == TouchActionResult.Wheel || type == TouchActionResult.Up;
    }

    /// <summary>
    /// Not used in pur .NET yet
    /// </summary>
    public GesturesMode Gestures { get; set; }

    /// <summary>
    /// The listener that consumed the last event of this gesture: it owns the gesture and is offered the next event
    /// first. An earlier consumer, such as a page root that only blocked gestures below it, dispatches again by hit
    /// test, so asked first it gave a scroll's moves to whatever lay under the finger once it left the scroll.
    /// </summary>
    private ISkiaGestureListener? _gestureOwner;

    /// <summary>
    /// The owner already takes the moves of this gesture. A long press or context menu reported on the way goes to its
    /// own consumer and leaves the drag with the owner.
    /// </summary>
    private bool _gestureOwnerPans;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AddHadInput(ISkiaGestureListener consumed, SkiaGesturesParameters args)
    {
        HadInput.TryAdd(consumed.Uid, consumed);
        if (_gestureOwner != null && _gestureOwnerPans
                                  && args.Type is (TouchActionResult.LongPressing or TouchActionResult.ContextMenu))
            return;

        _gestureOwner = consumed;
        _gestureOwnerPans = args.Type == TouchActionResult.Panning;
    }

    /// <inheritdoc/>
    protected override void OnGestureListenerUnregistered(ISkiaGestureListener gestureListener)
    {
        lock (LockIterateListeners)
        {
            HadInput.Remove(gestureListener.Uid);
            if (ReferenceEquals(_gestureOwner, gestureListener))
                _gestureOwner = null;
        }
    }

    /// <summary>
    /// Whether a control used the last processed gesture (consumed it and is not only a BlockGesturesBelow layer).
    /// The web head reads it to decide if the browser may still scroll the page with that wheel.
    /// </summary>
    public bool LastInputUsed { get; private set; }

    /// <summary>The hover check: the last mouse position goes through the same pass as a real mouse move.</summary>
    protected override void OnHoverCheck(SkiaGesturesParameters pointer)
    {
        ProcessNetGestures(pointer);
    }

    protected virtual void ProcessNetGestures(SkiaGesturesParameters args)
    {
        lock (LockIterateListeners)
        {
            if (args.Type == TouchActionResult.Down)
            {
                if (HadInput.Count > 0)
                {
                    HadInput.Clear();
                    _gestureOwner = null;
                }
                // Focus state at gesture start: if a control claims focus DURING this gesture (editor
                // self-focusing on Down -> keyboard spacer relayout shifts the layout), the completed
                // Tapped must not override that fresh claim.
                _focusedChildAtDown = FocusedChild;
            }

            // a mouse drag selecting page text keeps its moves: no scroll under it scrolls
            if (PreviewTextSelectionGesture(args))
                return;

            _checkHover = args.Type == TouchActionResult.Pointer;
            if (!_checkHover)
                CloseTooltipOnInput(); // a press, the wheel: the tooltip closes
            PreviewInputForPopups(args);
            ISkiaGestureListener? consumed = null;
            ISkiaGestureListener? alreadyConsumed = null;

            IsHiddenInViewTree = false;
            var manageChildFocus = false;
            var touchLocation = new SKPoint(args.Event.Location.X, args.Event.Location.Y);
            var secondPass = true;

            if (HadInput.Count > 0 && IsSavedGesture(args.Type))
            {
                var adjust = new GestureEventProcessingInfo(touchLocation, SKPoint.Empty, SKPoint.Empty, null);

                // true when the event stays with this listener
                bool Offer(ISkiaGestureListener hadInput)
                {
                    if (!hadInput.CanDraw || hadInput.InputTransparent || hadInput.GestureListenerRegistrationTime == null)
                    {
                        return false;
                    }

                    consumed = hadInput.OnSkiaGestureEvent(args, adjust);
                    if (consumed != null)
                    {
                        alreadyConsumed ??= consumed;
                        if (args.Type != TouchActionResult.Up)
                        {
                            secondPass = false;
                            AddHadInput(consumed, args);
                            return true;
                        }
                    }

                    return false;
                }

                // the gesture's owner first, then the others that had input
                var owner = _gestureOwner;
                if (owner == null || !HadInput.ContainsKey(owner.Uid) || !Offer(owner))
                {
                    foreach (var hadInput in HadInput.Values)
                    {
                        if (hadInput != owner && Offer(hadInput))
                        {
                            break;
                        }
                    }
                }
            }

            if (secondPass)
            {
                var adjust = new GestureEventProcessingInfo(touchLocation, SKPoint.Empty, SKPoint.Empty, alreadyConsumed);

                foreach (var listener in GestureListeners.GetListeners())
                {
                    if (listener == null || !listener.CanDraw || listener.InputTransparent)
                    {
                        continue;
                    }

                    if (HadInput.ContainsKey(listener.Uid) && IsSavedGesture(args.Type))
                    {
                        continue;
                    }

                    if (listener == FocusedChild)
                    {
                        manageChildFocus = true;
                    }

                    var forChild = true;
                    if (args.Type != TouchActionResult.Up)
                    {
                        var hitPoint = args.Type == TouchActionResult.Pointer
                            ? args.Event.Location
                            : args.Event.StartingLocation;

                        forChild = ((SkiaControl)listener).HitIsInside(hitPoint.X, hitPoint.Y) ||
                                   listener == FocusedChild;
                        }

                    if (!forChild)
                    {
                        continue;
                    }

                    if (manageChildFocus && listener == FocusedChild)
                    {
                        manageChildFocus = false;
                    }

                    var maybeConsumed = listener.OnSkiaGestureEvent(args, adjust);
                    if (maybeConsumed != null)
                    {
                        consumed = maybeConsumed;
                    }

                    if (consumed != null)
                    {
                        // a mouse move (hover) never takes the gesture: a focused field under the pointer kept every later wheel
                        if (args.Type != TouchActionResult.Up && args.Type != TouchActionResult.Pointer)
                        {
                            AddHadInput(consumed, args);
                        }

                        break;
                    }
                }
            }

            // shared with the page (Gestures="Enabled" on the web head): whether a control USED this input, not a
            // BlockGesturesBelow layer merely keeping it from the controls below
            LastInputUsed = consumed != null
                            && (args.Event.Handled || consumed is not SkiaControl { BlockGesturesBelow: true });

            if (args.Type == TouchActionResult.Up && HadInput.Count > 0)
            {
                HadInput.Clear();
                _gestureOwner = null;
            }

            AfterTextSelectionDown(args, consumed);

            if (args.Type != TouchActionResult.Pointer)
            {
                // FOCUS RULES. Controls CLAIM focus themselves (editor self-focuses on its Down); the
                // canvas only decides on the COMPLETED tap. Down/Panning/Up never change focus here —
                // clearing focus on Down closed the keyboard mid-gesture, the spacer relayout moved the
                // send button away from under the pointer and its Tapped never fired (text not sent).
                // On Tapped: move focus to the consumer (ReportFocus keeps the current focus when the
                // consumer does not accept it — tapping a button must not steal the editor's keyboard),
                // or clear it on a tap over nothing = the outside-tap keyboard dismiss. Skip both when
                // focus was claimed during THIS gesture (FocusedChild changed since Down): the claim is
                // fresher than the tap's landing spot, which a keyboard relayout may have invalidated.
                if (manageChildFocus)
                {
                    FocusedChild = consumed;
                }
                else if (args.Type == TouchActionResult.Tapped
                         && FocusedChild != null && consumed != FocusedChild
                         && !FocusedChild.LockFocus
                         && FocusedChild == _focusedChildAtDown)
                {
                    FocusedChild = consumed;
                }
            }

            if (ReceivedInput.Count > 0)
            {
                ReceivedInput.Clear();
            }

            if (_checkHover)
            {
                // hover is decided after the whole pass: every control that reported itself is hovered
                CommitHover(args);
                CommitPointerOver();
            }
        }
    }

    private bool SignalNetInput(ISkiaGestureListener listener, TouchActionResult gestureType)
    {
        if (ReceivedInput.Contains(listener))
            return false;

        if (IsSavedGesture(gestureType))
        {
            ReceivedInput.Add(listener);
        }

        return true;
    }

    private void HandleNetGestureEvent(TouchActionType type, TouchActionEventArgs args1, TouchActionResult touchAction)
    {
        if (SkiaControl.IsSecondaryTap(touchAction, args1))
            return; // taps react to the primary button only; its Down, Up and context menu still came through

        if (!CanDraw)
        {
            NeedCheckParentVisibility = true;
            Repaint();
            return;
        }

        if (touchAction == TouchActionResult.Tapped)
        {
            Tapped?.Invoke(this, EventArgs.Empty);
        }

        if (touchAction == TouchActionResult.Down)
            KeyboardFocusNode = null; // the pointer takes over from keyboard navigation, as on MAUI

        // one context menu per touch long press (drawnui-cross 6cb)
        if (SkipRepeatedTouchContextMenu(touchAction, args1, press => OnGestureEvent(TouchActionType.Pressed, press, TouchActionResult.LongPressing)))
            return;

        var args = SkiaGesturesParameters.Create(touchAction, args1, RenderingScale);

        try
        {
            ProcessNetGestures(args);
        }
        catch (Exception e)
        {
            Super.Log(e);
        }

        // ContextMenu: a control that took the request marked the (possibly rescaled) event Handled;
        // the host reads the original args to decide preventDefault
        if (touchAction == TouchActionResult.ContextMenu && args.Event != null && args.Event != args1)
        {
            args1.Handled = args.Event.Handled;
        }

        AfterTouchGesture(touchAction, args1, menu => OnGestureEvent(TouchActionType.ContextMenu, menu, TouchActionResult.ContextMenu));

        Repaint();
    }
}
