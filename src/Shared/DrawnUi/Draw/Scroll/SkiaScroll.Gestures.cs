using System.Numerics;

namespace DrawnUi.Draw;

public partial class SkiaScroll
{
    public bool ReverseGestures { get; set; }


    public override bool IsGestureForChild(SkiaControl child, SkiaGesturesParameters args)
    {
        if (lockHeader && child != Header)
        {
            return false;
        }

        var forChild = base.
            IsGestureForChild(child, args);
        if (!HeaderBehind && Header != null)
        {
            //block gestures for other children if from header got them
            if (child == this.Header && forChild)
            {
                lockHeader = true;
            }
        }

        return forChild;
    }

    public override bool IsGestureForChild(SkiaControlWithRect child, SKPoint point)
    {
        if (lockHeader && child.Control != Header)
        {
            return false;
        }

        var forChild = base.IsGestureForChild(child, point);
        if (!HeaderBehind && Header != null)
        {
            //block gestures for other children if from header got them
            if (child.Control == this.Header && forChild)
            {
                lockHeader = true;
            }
        }

        return forChild;
    }

    public override bool IsGestureForChild(ISkiaGestureListener listener, SKPoint point)
    {
        if (lockHeader && listener != Header)
        {
            return false;
        }

        var forChild = base.IsGestureForChild(listener, point);
        if (!HeaderBehind && Header != null)
        {
            //block gestures for other children if from header got them
            if (listener == this.Header && forChild)
            {
                lockHeader = true;
            }
        }

        return forChild;
    }

    public bool InContact { get; protected set; }

    protected bool LockGesturesUntilDown;

    bool _isPanning = false;
    bool _isFlinging = false;

    protected Vector2 _pannedOffset = Vector2.Zero;
    protected Vector2 _pannedVelocity = Vector2.Zero;
    protected Vector2 _pannedVelocityRemaining = Vector2.Zero;

    /// <summary>
    /// Had no panning just down+up with velocity more than threshold
    /// </summary>
    protected bool WasSwiping { get; set; }

    // this press moved the content (set when panning starts, cleared on Down)
    private bool _pannedThisPress;

    // this press landed on a list still flinging: it stops it and taps nothing, as native lists
    private bool _stoppedFlingThisPress;

    /// <summary>
    /// A press this scroll panned and let go faster than this, in points per second along the scroll's direction, is a
    /// swipe and taps no child; slower, it is a tap (a press that wobbled a pixel or two). Wobbling taps let go at a few
    /// tens of points per second, short flicks at several hundred.
    /// </summary>
    public static float TapMaxVelocity = 200f;

    /// <summary>The release of a press this scroll panned is faster than <see cref="TapMaxVelocity"/>: a swipe, not a tap.</summary>
    private bool ReleaseIsSwipe()
    {
        var velocity = SwipeVelocityAccumulator.CalculateFinalVelocity(MaxVelocity); // points per second
        var threshold = TapMaxVelocity;
        return Orientation switch
        {
            ScrollOrientation.Vertical => Math.Abs(velocity.Y) > threshold,
            ScrollOrientation.Horizontal => Math.Abs(velocity.X) > threshold,
            ScrollOrientation.Both => Math.Abs(velocity.X) > threshold || Math.Abs(velocity.Y) > threshold,
            _ => false,
        };
    }

    public bool IsUserFocused
    {
        get => isUserFocused;
        protected set
        {
            if (value == isUserFocused)
            {
                return;
            }

            isUserFocused = value;
            OnPropertyChanged();
        }
    }

    public bool IsUserPanning
    {
        get => isUserPanning;
        protected set
        {
            if (value == isUserPanning)
            {
                return;
            }

            isUserPanning = value;
            OnPropertyChanged();
        }
    }

    public bool HadDown { get; protected set; }

    protected void ResetOverscroll()
    {
        if (OverscrollDistance.X != 0)
        {
            ViewportOffsetX = 0;
        }
        if (OverscrollDistance.Y != 0)
        {
            ViewportOffsetY = 0;
        }
    }

    protected virtual void ResetPan()
    {
        //Trace.WriteLine("[SCROLL] Pan reset!");
        _pannedOffset = Vector2.Zero;
        _pannedVelocity = Vector2.Zero;
        _pannedVelocityRemaining = Vector2.Zero;

        ChildWasTapped = false;
        WasSwiping = false;
        IsUserFocused = true;
        IsUserPanning = false;
        ChildWasPanning = false;
        ChildWasTapped = false;

        StopScrolling();

        SwipeVelocityAccumulator.Clear();

        _panningLastDelta = Vector2.Zero;
        _panningStartOffsetPts = new(ViewportOffsetX, ViewportOffsetY);
        _panningCurrentOffsetPts =
        _panningStartOffsetPts; //new(InternalViewportOffset.Units.X, InternalViewportOffset.Units.Y);
    }

    protected void StopVelocityPanning()
    {
        IsUserPanning = false;
        _pannedOffset = Vector2.Zero;
        _pannedVelocityRemaining = Vector2.Zero;
    }

    #region MOUSE WHEEL

    /// <summary>
    /// How many points (not pixels) we want to scroll for 1 wheel line
    /// </summary>
    public static float WheelLineSize = 150;

    /// <summary>
    /// Scroll "like in Windows" by lines. No bouncing here.
    /// Mouse wheel UP gives positive value, mouse wheel DOWN give negative.
    /// </summary>
    /// <param name="value">In point how much to scroll</param>
    /// <param name="position">Reserved</param>
    /// <param name="horizontal">The event is along the X axis (a tilting wheel, the sideways part of a two-finger
    /// touchpad swipe): a vertical scroll leaves it, a horizontal one takes both axes.</param>
    /// <returns>True when this scroll used the event.</returns>
    bool ApplyWheelScroll(float value, SKPoint position, bool horizontal)
    {
        if (horizontal && Orientation == ScrollOrientation.Vertical)
            return false;

        var offsetY = ViewportOffsetY;
        var offsetX = ViewportOffsetX;

        // The event's share of a notch where the head reports real units: a precision touchpad sends many
        // small events, each moves only its part of a line. Unknown units: one line per event.
        var perNotch = Superview?.WheelDeltaPerNotch ?? 0;
        var lines = perNotch > 0 ? value / perNotch : Math.Sign(value);

        // A notch arriving while the previous wheel scroll is still animating adds onto that scroll's
        // destination, not onto the barely-moved current offset: a fast spin travels N lines instead of
        // restarting from where the interrupted move got to (same rule as the React engine).
        if (this.Orientation == ScrollOrientation.Vertical)
        {
            var baseY = _scrollerY != null && _scrollerY.IsRunning ? (float)_scrollerY.mMaxValue : offsetY;
            offsetY = baseY + WheelLineSize * lines;
        }
        else if (this.Orientation == ScrollOrientation.Horizontal)
        {
            var baseX = _scrollerX != null && _scrollerX.IsRunning ? (float)_scrollerX.mMaxValue : offsetX;
            offsetX = baseX + WheelLineSize * lines;
        }

        var clamped = ClampOffsetHard(offsetX, offsetY);

        // An event under half a notch (a precision touchpad, a free-spinning or high-resolution wheel) moves at
        // once: easing each of a stream of small events kept the content behind the fingers, and SpringOut
        // overshot the end of a swipe. Only a notch glides (same rule as the React and Rust engines).
        var instant = perNotch > 0 && Math.Abs(value) < perNotch / 2;

        // A restarted glide starts at its first frame, drawn at progress 0: events arriving before every frame (a
        // fast trackpad swipe, a free-spinning wheel) restarted it each time, and the content stood still, then
        // jumped. Count a restarted glide from the last frame the previous one drew, so the next frame already
        // shows a frame of progress (same rule as DrawnUi.Rust dfe36fe).
        var scroller = Orientation == ScrollOrientation.Horizontal ? _scrollerX : _scrollerY;
        var lastTick = scroller != null && scroller.IsRunning ? scroller.LastFrameTimeNanos : 0;

        ScrollTo(clamped.X, clamped.Y, instant ? 0 : AutoScrollingSpeedMs, false);

        if (!instant && lastTick > 0 && scroller.IsRunning)
        {
            scroller.StartFrameTimeNanos = lastTick;
            scroller.LastFrameTimeNanos = lastTick;
        }

        return true;
    }

    /// <summary>
    /// "Just clamp". Currently used for wheel scroll.
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <returns></returns>
    protected virtual Vector2 ClampOffsetHard(float x, float y)
    {
        var clampedX = Math.Max(ContentOffsetBounds.Left, Math.Min(ContentOffsetBounds.Right, x));
        var clampedY = Math.Max(ContentOffsetBounds.Top, Math.Min(ContentOffsetBounds.Bottom, y));

        return new Vector2(clampedX, clampedY);
    }

    #endregion

    // Scroll chaining (a scroll inside another one on the same axis), decided once, when a drag starts: the scroll inside
    // that got this gesture's touch keeps the drag to its end unless it is already at its end in the drag's direction,
    // then the scroll around takes the whole drag. The same rule as DrawnUI for Rust and React.
    SkiaScroll _touchedInnerScroll;
    bool _dragDecided;
    bool _dragOwnedByInner;

    SkiaScroll FindScrollAround()
    {
        var parent = Parent as SkiaControl;
        while (parent != null)
        {
            if (parent is SkiaScroll scroll)
                return scroll;
            parent = parent.Parent as SkiaControl;
        }
        return null;
    }

    void SetTouchedInnerScroll(SkiaScroll inner) => _touchedInnerScroll = inner;

    /// <summary>
    /// The scroll inside that got this gesture's touch takes this drag: it moves on our axis, and it is not at its end
    /// in the drag's direction (at its start dragged back, at its end dragged on), or it pulls to refresh there.
    /// </summary>
    bool InnerScrollKeepsDrag(SkiaGesturesParameters args)
    {
        var inner = _touchedInnerScroll;
        if (inner == null || !inner.InContact || !inner.RespondsToGestures || inner.ScrollLocked || !inner.CanDraw)
            return false;

        bool vertical;
        if (Orientation == ScrollOrientation.Vertical && inner.Orientation == ScrollOrientation.Vertical)
            vertical = true;
        else if (Orientation == ScrollOrientation.Horizontal && inner.Orientation == ScrollOrientation.Horizontal)
            vertical = false;
        else
            return false; // same axis only

        // the scroll around must move on that axis, or the inner one keeps its own edge
        var around = ContentOffsetBounds;
        if ((vertical ? around.Height : around.Width) <= 0)
            return true;

        var delta = (vertical ? args.Event.Distance.Delta.Y : args.Event.Distance.Delta.X) * (inner.ReverseGestures ? -1 : 1);
        if (delta == 0)
            return true;

        var bounds = inner.ContentOffsetBounds;
        var offset = vertical ? inner.ViewportOffsetY : inner.ViewportOffsetX;
        var start = vertical ? bounds.Bottom : bounds.Right; // offset 0: the start, the content's top / left
        var end = vertical ? bounds.Top : bounds.Left;

        if (delta > 0) // dragged back, toward the start
            return offset < start - 0.5f || inner.RefreshEnabled;

        return offset > end + 0.5f; // dragged on, toward the end
    }

    // Wheel chaining, the same rule as the drags above and as browsers: a plain wheel over a scroll inside this one on
    // the same axis goes to that scroll while it can move that way; at its end this scroll moves. Decided once per wheel
    // gesture (events less than WheelGestureGapMs apart) and held for it: never a hand-over in the middle of a spin.
    // Only scrolls get it first; a zoomable view keeps zooming on Ctrl/Cmd + wheel or a pinch only.

    /// <summary>Wheel events closer than this (milliseconds) are one wheel gesture, which keeps the scroll it started on.</summary>
    public static double WheelGestureGapMs = 300;

    SkiaScroll _wheelOwner;
    long _lastWheelNanos;

    /// <summary>The scroll this wheel event goes to: a scroll inside this one under the pointer, or this one.</summary>
    SkiaScroll WheelTarget(SkiaGesturesParameters args)
    {
        var now = args.ArrivedTimeNanos != 0 ? args.ArrivedTimeNanos : Super.GetCurrentTimeNanos();
        var latched = _wheelOwner != null && now - _lastWheelNanos < WheelGestureGapMs * 1_000_000;
        _lastWheelNanos = now;
        if (latched)
            return _wheelOwner;

        _wheelOwner = this;
        var wheel = args.Event.Wheel;
        if (wheel == null || wheel.Delta == 0)
            return this;
        var vertical = !wheel.IsHorizontal;
        if (vertical ? Orientation != ScrollOrientation.Vertical : Orientation != ScrollOrientation.Horizontal)
            return this;

        var inner = FindInnerScrollAt(Content, new SKPoint(args.Event.Location.X, args.Event.Location.Y));
        if (inner != null && inner.Orientation == Orientation && inner.CanWheelMove(wheel.Delta, vertical))
            _wheelOwner = inner;
        return _wheelOwner;
    }

    /// <summary>The nearest scroll inside <paramref name="control"/> drawn under the point (canvas pixels).</summary>
    // ponytail: walks the children lists, so a scroll inside a recycled template cell is not found; walk the cells too
    // if lists of scrolling rows appear.
    static SkiaScroll FindInnerScrollAt(SkiaControl control, SKPoint point)
    {
        if (control == null || !control.CanDraw)
            return null;
        if (control is SkiaScroll scroll)
        {
            if (!scroll.RespondsToGestures || scroll.ScrollLocked || scroll.InputTransparent)
                return null;
            return scroll.GetAccessibilityPixelRect().Contains(point) ? scroll : null;
        }
        foreach (var child in control.Views)
        {
            var found = FindInnerScrollAt(child, point);
            if (found != null)
                return found;
        }
        return null;
    }

    /// <summary>This scroll can move with a wheel of this sign on that axis (up / left = toward the start).</summary>
    bool CanWheelMove(float delta, bool vertical)
    {
        var bounds = ContentOffsetBounds;
        var offset = vertical ? ViewportOffsetY : ViewportOffsetX;
        var start = vertical ? bounds.Bottom : bounds.Right; // offset 0: the content's top / left
        var end = vertical ? bounds.Top : bounds.Left;
        return delta > 0 ? offset < start - 0.5f : offset > end + 0.5f;
    }

    public override ISkiaGestureListener ProcessGestures(SkiaGesturesParameters args, GestureEventProcessingInfo apply)
    {
        if (TouchEffect.LogEnabled)
        {
            Super.Log($"[SCROLL] {this.Tag} Got {args.Type} touches {args.Event.NumberOfTouches} {VelocityY}..");
        }

        if (ShowScrollBarsOnHover)
            CheckPointerOver(args);

        var consumedDefault = BlockGesturesBelow ? this : null;

        if (LockGesturesUntilDown)
        {
            if (args.Type != TouchActionResult.Down)
                return consumedDefault;

            LockGesturesUntilDown = false;
        }

        if (ProcessScrollBarGestures(args, apply))
            return this;

        //todo use number of gestures !!!
        if (args.Type == TouchActionResult.Down)
        {
            lockHeader = false;
            InContact = true;
            HadDown = true;

            // scroll chaining: a new gesture, decided again when it starts to drag
            _touchedInnerScroll = null;
            _pannedThisPress = false;
            _stoppedFlingThisPress = _animatorFlingY?.IsRunning == true || _animatorFlingX?.IsRunning == true;
            _dragDecided = false;
            _dragOwnedByInner = false;
            if (RespondsToGestures)
                FindScrollAround()?.SetTouchedInnerScroll(this);
        }
        else if (args.Type == TouchActionResult.Up)
        {
            lockHeader = false;
            HadDown = false;
            InContact = false;
        }

        var preciseStop = false;
        ContentGesturesHit = false;
        var thisOffset = TranslateInputCoords(apply.ChildOffset);
        if (Content != null && Header != null)
        {
            var x = args.Event.Location.X + thisOffset.X;
            var y = args.Event.Location.Y + thisOffset.Y;

            ContentGesturesHit = Content.HitIsInside(x, y);
        }


        if (args.Type == TouchActionResult.Down && RespondsToGestures)
        {
            // User touch takes over: cancel a pending ordered scroll-to-index. The order can now be
            // HELD across frames waiting for the target to be really measured (MeasureVisible gate in
            // ExecuteScrollToIndexOrder) — without this it would resolve later and yank the viewport
            // out from under the finger.
            ClearOrderedScrollToIndex();
            ResetPan();
        }

        bool passedToChildren = false;

        ISkiaGestureListener PassToChildren()
        {
            passedToChildren = true;

            // Virtual scrolls (wheel pickers) draw their own cells and do not route gestures into a
            // child tile/cell tree; scrolling/snapping is handled by the scroll itself upstream.
            if (UseVirtual)
            {
                return null;
            }

            return base.ProcessGestures(args, apply);
        }


        if (_dragOwnedByInner && args.Type == TouchActionResult.Panning)
        {
            // the scroll inside keeps the drag to its end: never a hand-over in the middle of a drag
            var inner = PassToChildren();
            return inner == this ? consumedDefault : inner ?? consumedDefault;
        }

        if (args.Type == TouchActionResult.Wheel && args.Event.Wheel?.IsZoom != true
            && !KeyboardManager.IsControlPressed && !KeyboardManager.IsMetaPressed
            && WheelTarget(args) is var wheelTarget && wheelTarget != this)
        {
            // ponytail: handed straight to the scroll inside, not through the controls between (none of them may take
            // a plain wheel before it); its wheel never uses the dispatch offsets.
            wheelTarget.ProcessGestures(args, apply);
            return this; // this scroll keeps the wheel gesture: its next events are decided here again
        }

        if (args.Type == TouchActionResult.Wheel
            && (args.Event.Wheel?.IsZoom == true || KeyboardManager.IsControlPressed || KeyboardManager.IsMetaPressed))
        {
            // Ctrl/Cmd + wheel, or a touchpad pinch (IsZoom), asks for zoom: the control under the pointer gets it
            // first (a zoomable view zooms and the scroll stays still); when no child takes it, the scroll handles it
            // as any wheel.
            var child = PassToChildren();
            if (child != null && child != this)
                return child;
        }

        bool wrongDirection = false;
        var velocityDirection = ReverseGestures ? -1 : 1;

        if (args.Type == TouchActionResult.Panning)
        {
            if (args.Event.Manipulation != null && !ZoomLocked) //todo not only panning?
            {
                IsUserFocused = true;
                var scale = args.Event.Manipulation.Scale + this.ViewportZoom;
                Debug.WriteLine($"Scale: {scale}");
                var zoomed = SetZoom(scale);
            }

            if (IgnoreWrongDirection)
            {
                var panDirection = DirectionType.Vertical;
                if (Math.Abs(args.Event.Distance.Delta.X) > Math.Abs(args.Event.Distance.Delta.Y))
                {
                    panDirection = DirectionType.Horizontal;
                }

                if (Orientation == ScrollOrientation.Vertical && panDirection != DirectionType.Vertical)
                {
                    wrongDirection = true;
                }

                if (Orientation == ScrollOrientation.Horizontal && panDirection != DirectionType.Horizontal)
                {
                    wrongDirection = true;
                }
            }
        }

        // A tap (the gesture layer sends it for a press that moved less than its tap distance) is dropped when the press
        // was a swipe: it stopped a fling, or this scroll panned and the release flings (or flung, when Tapped arrives
        // after Up: Android sends its own Tapped after Up for a press it saw as a micro-pan). A press that wobbled a
        // pixel or two and was let go slowly is a tap, also when the scroll panned for it: drags still start at once.
        var droppedTap = args.Type == TouchActionResult.Tapped
                         && (_stoppedFlingThisPress || WasSwiping || _pannedThisPress && ReleaseIsSwipe());
        var tapDuringPan = args.Type == TouchActionResult.Tapped && !droppedTap && IsUserPanning;
        if (tapDuringPan)
            IsUserPanning = false; // the press ends as a tap: Up neither flings nor keeps panning

        if (args.Type == TouchActionResult.Up ||
            !IsUserPanning && !droppedTap && (wrongDirection
                               || args.Type == TouchActionResult.Tapped || !RespondsToGestures))
        {
            var childConsumed = PassToChildren();
            if (childConsumed == this)
            {
                //BlockGesturesBelow fired
                childConsumed = null;
            }
            if (childConsumed != null)
            {
                if (args.Type == TouchActionResult.Panning)
                {
                    ChildWasPanning = true;
                }
                else if (args.Type == TouchActionResult.Tapped && HadDown)
                {
                    ChildWasTapped = true;
                }

                if (args.Type != TouchActionResult.Up)
                    return childConsumed;
            }
            else
            {
                ChildWasPanning = false;
            }
        }

        ISkiaGestureListener consumed = null;

        if (Orientation == ScrollOrientation.Vertical || Orientation == ScrollOrientation.Both)
        {
            VelocityY = (float)(args.Event.Distance.Velocity.Y / RenderingScale * velocityDirection);
        }

        if (Orientation == ScrollOrientation.Horizontal || Orientation == ScrollOrientation.Both)
        {
            VelocityX = (float)(args.Event.Distance.Velocity.X / RenderingScale * velocityDirection);
        }

        var hadNumberOfTouches = lastNumberOfTouches;
        lastNumberOfTouches = args.Event.NumberOfTouches;

        if (args.Type == TouchActionResult.Wheel && !ZoomLocked && args.Event.Wheel?.IsHorizontal != true)
        {
            IsUserFocused = true;
            //Debug.WriteLine($"Wheel: {args.Event.Wheel.Scale}");
            var zoomed = SetZoom(args.Event.Wheel.Scale);
            consumed = this;
        }
        else if (args.Event.NumberOfTouches < 2 && hadNumberOfTouches < 2)
        {
            switch (args.Type)
            {
                case TouchActionResult.Tapped:
                    //case TouchActionResult.LongPressing:
                    if (!passedToChildren && !IsUserPanning && !droppedTap)
                    {
                        ResetPan();
                        //_panningStartOffsetPts = new(InternalViewportOffset.Units.X, InternalViewportOffset.Units.Y);
                        consumed = PassToChildren();
                        if (consumed == this)
                        {
                            //BlockGesturesBelow fired
                            consumed = null;
                        }
                    }

                    break;

                case TouchActionResult.Panning when RespondsToGestures:

                    if (ChildWasTapped)
                        break;

                    bool canPan = !ScrollLocked && Orientation != ScrollOrientation.Neither;

                    if (!IsUserPanning)
                    {
                        if (Orientation == ScrollOrientation.Vertical)
                        {
                            canPan &= Math.Abs(VelocityY) > ScrollVelocityThreshold;
                        }
                        else if (Orientation == ScrollOrientation.Horizontal)
                        {
                            canPan &= Math.Abs(VelocityX) > ScrollVelocityThreshold;
                        }
                        else if (Orientation == ScrollOrientation.Both)
                        {
                            canPan &= Math.Abs(VelocityX) > ScrollVelocityThreshold ||
                                      Math.Abs(VelocityY) > ScrollVelocityThreshold;
                        }
                    }

                    if (lockHeader && !CanScrollUsingHeader || !HadDown)
                    {
                        canPan = false;
                    }

                    if (canPan && !IsUserPanning && !_dragDecided)
                    {
                        _dragDecided = true;
                        if (InnerScrollKeepsDrag(args))
                        {
                            _dragOwnedByInner = true;
                            ChildWasPanning = true;
                            var inner = PassToChildren();
                            return inner == this ? consumedDefault : inner ?? consumedDefault;
                        }
                    }

                    if (canPan)
                    {
                        bool checkOverscroll = true;

                        if (!IsUserFocused)
                        {
                            ResetPan();
                            checkOverscroll = false;
                        }

                        if (!IsUserPanning)
                        {
                            if (IgnoreWrongDirection && wrongDirection)
                            {
                                IsUserFocused = false;
                                return consumedDefault;
                            }
                        }

                        // panning already: the gesture is ours until Up. A move the other way is still consumed and
                        // applied along our axis; dropping it handed it to a parent (a side drawer slid away mid-scroll)
                        IsUserPanning = true;
                        _pannedThisPress = true;

                        // arrival time, NOT now: a burst drained after a long frame must age out instead of
                        // seeding a fling from a flick that ended seconds ago
                        SwipeVelocityAccumulator.CaptureVelocity(new(VelocityX, VelocityY), args.ArrivedTimeNanos);

                        var movedPtsX = (args.Event.Distance.Delta.X / RenderingScale) * ChangeDistancePanned *
                                        velocityDirection;
                        var movedPtsY = (args.Event.Distance.Delta.Y / RenderingScale) * ChangeDistancePanned *
                                        velocityDirection;

                        var interpolatedMoveToX = _panningLastDelta.X + (movedPtsX - _panningLastDelta.X) * 0.85f;
                        var interpolatedMoveToY = _panningLastDelta.Y + (movedPtsY - _panningLastDelta.Y) * 0.85f;

                        _panningLastDelta = new Vector2(interpolatedMoveToX, interpolatedMoveToY);

                        var moveTo = new Vector2(
                            (float)(_panningCurrentOffsetPts.X + interpolatedMoveToX),
                            (float)(_panningCurrentOffsetPts.Y + interpolatedMoveToY));

                        _panningCurrentOffsetPts = moveTo;

                        var clamped = ClampOffset(moveTo.X, moveTo.Y, ContentOffsetBounds);

                        if (!Bounces && checkOverscroll)
                        {
                            if (!AreEqual(clamped.X, moveTo.X, 0.5) && !AreEqual(clamped.Y, moveTo.Y, 0.5))
                            {
                                return consumedDefault;
                            }
                        }

                        consumed = this;
                        IsUserPanning = true;
                        _pannedOffset = clamped; //will be applied once when drawing by ApplyPannedOffsetWithVelocity

                        if (!devUseVelocityPanning)
                        {
                            if (Orientation == ScrollOrientation.Vertical)
                            {
                                ViewportOffsetY = clamped.Y;
                            }
                            else
                            if (Orientation == ScrollOrientation.Horizontal)
                            {
                                ViewportOffsetX = clamped.X;
                            }
                            else
                            {
                                ViewportOffsetY = clamped.Y;
                                ViewportOffsetX = clamped.X;
                            }
                        }
                        else
                        {
                            _pannedVelocity = _pannedVelocity + new Vector2(VelocityX, VelocityY);
                            Repaint();
                        }
                    }

                    break;

                case TouchActionResult.Up when RespondsToGestures:
                    if ((!ChildWasTapped || OverScrolled) && (!ChildWasPanning || IsUserPanning))
                    {
                        StopVelocityPanning();

                        if (apply.AlreadyConsumed != null)
                        {
                            //if (CheckNeedToSnap())
                            //    Snap(SystemAnimationTimeSecs);
                            return consumedDefault;
                        }

                        bool canSwipe = true;
                        if (lockHeader && !CanScrollUsingHeader)
                        {
                            canSwipe = false;
                        }

                        if (!ScrollLocked && canSwipe && Orientation != ScrollOrientation.Neither)
                        {
                            var finalVelocity = SwipeVelocityAccumulator.CalculateFinalVelocity(this.MaxVelocity);

                            // a cancelled pointer (a parent or the browser took the pan to scroll itself) settles in
                            // place: flinging from the few moves that arrived before the cancel scrolls both at once
                            if (args.Event.Type == TouchActionType.Cancelled)
                            {
                                finalVelocity = default;
                            }

                            bool fling = false;
                            bool swipe = false;

                            if (!OverScrolled || Orientation == ScrollOrientation.Both)
                            {
                                var mainDirection = GetDirectionType(new Vector2(finalVelocity.X, finalVelocity.Y),
                                    DirectionType.None, 0.9f);

                                if (Orientation != ScrollOrientation.Both && !IsUserPanning)
                                {
                                    if (IgnoreWrongDirection)
                                    {
                                        if (Orientation == ScrollOrientation.Vertical &&
                                            mainDirection != DirectionType.Vertical)
                                        {
                                            Repaint();
                                            return consumedDefault;
                                        }

                                        if (Orientation == ScrollOrientation.Horizontal &&
                                            mainDirection != DirectionType.Horizontal)
                                        {
                                            Repaint();
                                            return consumedDefault;
                                        }
                                    }
                                }

                                var swipeThreshold = ThesholdSwipeOnUp * RenderingScale;
                                if ((Orientation == ScrollOrientation.Both
                                     || (Orientation == ScrollOrientation.Vertical &&
                                         mainDirection == DirectionType.Vertical)
                                     || (Orientation == ScrollOrientation.Horizontal &&
                                         mainDirection == DirectionType.Horizontal))
                                    && (Math.Abs(finalVelocity.X) > swipeThreshold ||
                                        Math.Abs(finalVelocity.Y) > swipeThreshold))
                                {
                                    swipe = true;
                                }
                            }

                            if (OverScrolled || swipe)
                            {
                                IsUserPanning = false;

                                bool bounceX = false, bounceY = false;
                                if (OverScrolled)
                                {
                                    var clamped = ClampOffset((float)InternalViewportOffset.Units.X, (float)InternalViewportOffset.Units.Y, ContentOffsetBounds, true);
                                    var closestPoint = new SKPoint(clamped.X, clamped.Y);

                                    var axis = new Vector2(closestPoint.X, closestPoint.Y);

                                    var velocityY = finalVelocity.Y * ChangeVelocityScrolled;
                                    var velocityX = finalVelocity.X * ChangeVelocityScrolled;

                                    if (Math.Abs(velocityX) > MaxBounceVelocity)
                                    {
                                        velocityX = Math.Sign(velocityX) * MaxBounceVelocity;
                                    }

                                    if (Math.Abs(velocityY) > MaxBounceVelocity)
                                    {
                                        velocityY = Math.Sign(velocityY) * MaxBounceVelocity;
                                    }

                                    if (OverscrollDistance.Y != 0)
                                    {
                                        bounceY = true;
                                        BounceY(InternalViewportOffset.Units.Y,
                                            axis.Y, velocityY);
                                    }

                                    if (OverscrollDistance.X != 0)
                                    {
                                        bounceX = true;
                                        BounceX(InternalViewportOffset.Units.X,
                                            axis.X, velocityX);
                                    }

                                    fling = true;
                                }

                                if (Orientation != ScrollOrientation.Neither)
                                {
                                    if (!Bounces)
                                    {
                                        if (Orientation == ScrollOrientation.Vertical && !bounceY)
                                        {
                                            if ((AreEqual(InternalViewportOffset.Pixels.Y, ContentOffsetBounds.Bottom,
                                                    1) && finalVelocity.Y > 0) ||
                                                (AreEqual(InternalViewportOffset.Pixels.Y, ContentOffsetBounds.Top,
                                                    1) && finalVelocity.Y < 0))
                                                return consumedDefault;
                                        }

                                        if (Orientation == ScrollOrientation.Horizontal && !bounceX)
                                        {
                                            if ((AreEqual(InternalViewportOffset.Pixels.X, ContentOffsetBounds.Right,
                                                    1) && finalVelocity.X > 0) ||
                                                (AreEqual(InternalViewportOffset.Pixels.X, ContentOffsetBounds.Left,
                                                    1) && finalVelocity.X < 0))
                                                return consumedDefault;
                                        }
                                    }

                                    var velocityY = finalVelocity.Y * ChangeVelocityScrolled;
                                    var velocityX = finalVelocity.X * ChangeVelocityScrolled;

                                    if (Math.Abs(velocityX) > _minVelocity && !bounceX)
                                    {
                                        IsUserFocused = false;
                                        _vectorAnimatorBounceX.Stop();
                                        fling = StartToFlingFrom(_animatorFlingX, ViewportOffsetX, velocityX);
                                    }

                                    if (Math.Abs(velocityY) > _minVelocity && !bounceY)
                                    {
                                        IsUserFocused = false;
                                        _vectorAnimatorBounceY.Stop();
                                        fling = StartToFlingFrom(_animatorFlingY, ViewportOffsetY, velocityY);
                                    }
                                }

                                if (fling)
                                {
                                    WasSwiping = true;
                                    consumed = this;
                                    passedToChildren = true;
                                }
                            }

                            IsUserFocused = false;
                            IsUserPanning = false;
                            Repaint(); //need to repaint again for snapping to work on next frame

                            if (!fling)
                            {
                                ResetOverscroll();
                            }
                        }

                        break;
                    }

                    break;

                case TouchActionResult.Wheel:

                    if (Orientation == ScrollOrientation.Neither)
                    {
                        break;
                    }

                    //Debug.WriteLine($"Wheel {args.Event.Wheel.Delta}");

                    //just in case you might want to know where is the mouse cursor
                    var point = TranslateInputOffsetToPixels(args.Event.Wheel.Center, apply.ChildOffset);
                    var position = new SKPoint((point.X - DrawingRect.Left) / RenderingScale,
                        (point.Y - DrawingRect.Top) / RenderingScale);

                    if (ApplyWheelScroll(args.Event.Wheel.Delta, position, args.Event.Wheel.IsHorizontal))
                    {
                        consumed = this;
                    }
                    break;
            }
        }

        if (consumed != null || IsUserPanning)
        {
            if (consumed == null && args.Type != TouchActionResult.Up)
            {
                return this;
            }

            return consumed;
        }

        if (!passedToChildren && !droppedTap) //will not pass when panning
        {
            return PassToChildren();
        }

        return consumedDefault;
    }

    private long _lastVelocitySetTime = 0;
    private static long logLine;

    float _dragFriction = 0.9f;
    private bool isUserFocused;
    private bool isUserPanning;


    /// <summary>
    /// Applies panning on draw every frame, to be able to smoothly animate frames between panning changes.
    /// </summary>
    /// <param name="ctx"></param>
    protected virtual void ApplyPannedOffsetWithVelocity(SkiaDrawingContext ctx)
    {
        if (!IsAnimating
            && (_pannedOffset != Vector2.Zero
                || !CompareVectors(_pannedVelocityRemaining, Vector2.Zero, 0.00001f)))
        {
            if (_pannedOffset != Vector2.Zero)
            {
                ViewportOffsetX = _pannedOffset.X;
                ViewportOffsetY = _pannedOffset.Y;


                _pannedVelocityRemaining = _pannedVelocity;
                _pannedOffset = Vector2.Zero;
                _pannedVelocity = Vector2.Zero;
            }
            //else
            //{
            //    var deltaSeconds = (ctx.FrameTimeNanos - _lastVelocitySetTime) / 1000000000.0f;
            //    _pannedVelocityRemaining *= _dragFriction;
            //    var movedPtsX = (_pannedVelocityRemaining.X * deltaSeconds) * ChangeDistancePanned;
            //    var movedPtsY = (_pannedVelocityRemaining.Y * deltaSeconds) * ChangeDistancePanned;
            //    if (movedPtsY != 0 || movedPtsX != 0)
            //    {
            //        _panningCurrentOffsetPts = new(
            //            _panningCurrentOffsetPts.X + movedPtsX,
            //            _panningCurrentOffsetPts.Y + movedPtsY);
            //        var clamped = ClampOffset(_panningCurrentOffsetPts.X, _panningCurrentOffsetPts.Y, ContentOffsetBounds);
            //        ViewportOffsetX = clamped.X;
            //        ViewportOffsetY = clamped.Y;
            //    }
            //}

            _lastVelocitySetTime = ctx.FrameTimeNanos;
        }
    }


}
