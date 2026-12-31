using System.Numerics;
using System.Runtime.CompilerServices;

namespace DrawnUi.Draw;

public partial class SkiaScroll
{
    /// <summary>
    /// Keeps visible content pinned when content above the viewport changes size (e.g. a virtualizing
    /// layout removes/inserts items above the viewport and re-flows the rest). Shifts the vertical
    /// viewport offset by <paramref name="deltaPoints"/>. Called by the content layout after it
    /// resolves the new position of the anchored (first-visible) item. No-op for tiny deltas.
    /// </summary>
    public void OffsetVisibleAnchorY(float deltaPoints)
    {
        if (Math.Abs(deltaPoints) < 0.01f)
            return;

        ViewportOffsetY += deltaPoints;

        // Panning is incremental over _panningCurrentOffsetPts; without shifting that baseline the
        // next pan move would compute from the stale base and revert the anchor correction.
        _panningCurrentOffsetPts.Y += deltaPoints;

        // A running fling/scroll animator writes ViewportOffsetY every frame from its own trajectory and
        // would instantly revert the anchor correction. Translate the active trajectory by the same delta
        // so it keeps targeting the same content after the window shifted.
        if (_animatorFlingY != null && _animatorFlingY.IsRunning)
        {
            _animatorFlingY.Shift(deltaPoints);

            // A fast fling gets its duration CUT to stop exactly at the content edge
            // (PrepareToFlingAfterInitialized). The content just grew past that edge, so the cut
            // trajectory would race at full speed and slam-stop at the OLD edge's content position.
            // Re-plan it with the remaining velocity once this frame's bounds are refreshed.
            if (_changeSpeed != null)
            {
                _replanFlingY = true;
                _replanVelocityY = _animatorFlingY.CurrentVelocity;
            }
        }

        // The direct range scroller (wheel steps, ScrollToY, snaps) also rewrites ViewportOffsetY per
        // frame from its own start/end range. Untranslated it overwrites this compensation with stale
        // pre-shift values: for one+ frames the viewport points outside the translated content — a
        // BLANK frame that makes the adapter release every in-use view, then mass-rebind + re-bake
        // next frame (the "cut lag" / "cells 11/24 -> 0/24" collapse).
        if (_scrollerY != null && _scrollerY.IsRunning)
            _scrollerY.Shift(deltaPoints);

        if (_vectorAnimatorBounceY != null && _vectorAnimatorBounceY.IsRunning)
            _vectorAnimatorBounceY.Stop(); // bounce target is stale after a content shift; let it re-evaluate
    }

    /// <summary>
    /// Set when a duration-cut fling must be re-planned against refreshed content bounds
    /// (content grew during the fling, e.g. backward LoadMore prepend). Consumed in Draw.
    /// </summary>
    protected bool _replanFlingY;

    /// <summary>
    /// Velocity captured when <see cref="_replanFlingY"/> was raised, used if the cut fling already
    /// self-finished by the time the replan is consumed.
    /// </summary>
    protected float _replanVelocityY;

    /// <summary>
    /// The content end a duration-cut vertical fling was planned against. When the content grows or shrinks
    /// while that fling runs (LoadMore appends rows), the fling is re-planned against the new end.
    /// </summary>
    protected float _flingCutEdgeY;


    public float ViewportOffsetY
    {
        get { return _viewportOffsetY; }

        set
        {
            if (_viewportOffsetY != value)
            {
                _viewportOffsetY = value;
                Update();
                //OnPropertyChanged();
            }
        }
    }

    protected float _viewportOffsetY;

    public float ViewportOffsetX
    {
        get { return _viewportOffsetX; }

        set
        {
            if (_viewportOffsetX != value)
            {
                _viewportOffsetX = value;
                Update();
                //OnPropertyChanged();
            }
        }
    }

    protected float _viewportOffsetX;

    /// <summary>
    /// 0.0 - 1.0
    /// </summary>
    public double ScrollProgressY
    {
        get
        {
            if (ContentOffsetBounds.Height == 0)
            {
                return 0;
            }

            // ContentOffsetBounds is in POINTS (GetContentOffsetBounds builds it from Units) — the offset
            // must be POINTS too. Using Pixels here inflated progress by RenderingScale, pinning the
            // scrollbar thumb at the end for the bottom (1 - 1/scale) of the range on any scale > 1
            // ("thumb stuck at end after LoadMore" — content grew but progress stayed clamped at 1).
            return 1 - (ContentOffsetBounds.Height + InternalViewportOffset.Units.Y) / ContentOffsetBounds.Height;
        }
    }

    /// <summary>
    /// 0.0 - 1.0
    /// </summary>
    public double ScrollProgressX
    {
        get
        {
            if (ContentOffsetBounds.Width == 0)
            {
                return 0;
            }

            // POINTS, not Pixels — see ScrollProgressY.
            return 1 - (ContentOffsetBounds.Width + InternalViewportOffset.Units.X) / ContentOffsetBounds.Width;
        }
    }

    private SKRect _lastContentBounds = new SKRect();

    protected virtual void InitializeViewport(float scale)
    {
        // A measure pass can arrive UNCONSTRAINED on the scrolling axis: a Fill scroll inside an
        // auto-sizing stack is asked for its desired size before it is handed a real height, and with an
        // infinite constraint it measures as tall as its own content. Every viewport-relative conclusion
        // drawn from such a pass is wrong — content minus viewport comes out zero, so the scroll decides
        // "everything fits, nothing to scroll" and resets the offset to the top. Latching that reset a
        // scrolled list back to 0 whenever ANY sibling changed size (device 2026-09-08: dropping a
        // dragged row wrote a status label, and the list jumped away from the drop). Wait for a pass that
        // actually constrains the axis; ApplyContentSize will call again when the real size arrives.
        var axisConstrained = Orientation switch
        {
            ScrollOrientation.Horizontal => float.IsFinite(Viewport.Units.Width),
            ScrollOrientation.Vertical => float.IsFinite(Viewport.Units.Height),
            ScrollOrientation.Both => float.IsFinite(Viewport.Units.Width) && float.IsFinite(Viewport.Units.Height),
            _ => true,
        };

        if (!axisConstrained)
            return;

        _loadMoreBottomTriggeredAt = 0;
        _loadMoreTopTriggeredAt = 0;

        _lastContentBounds = ContentOffsetBounds;

        ContentOffsetBounds = GetContentOffsetBounds();

        // the page asked by LoadMore landed: its trip time sizes how far ahead the next fling asks
        if (_loadMoreAskedTicks != 0 && ContentOffsetBounds != _lastContentBounds)
        {
            _loadMorePageMs = (float)Stopwatch.GetElapsedTime(_loadMoreAskedTicks).TotalMilliseconds;
            _loadMoreAskedTicks = 0;
        }

        HasContentToScroll = ptsContentHeight > Viewport.Units.Height || ptsContentWidth > Viewport.Units.Width;

        // "Nothing to scroll" is NOT decided here. This runs from the measure pass, and a parent may
        // measure this scroll provisionally: a grid measures its star row at the full height before
        // subtracting the Auto rows, so for that pass the viewport is taller than the content and the
        // bounds say "everything fits". Snapping the offset home on that pass threw a scrolled list back
        // to 0 whenever anything re-measured during a child's own gesture (device 2026-09-24, DrawnCamera
        // Adjust: dragging a slider below the fold updated its value label, the list jumped to the top and
        // the slider left the screen; nothing guarded it because the SCROLL was not the one panning).
        // Earlier the same snap wrote 0 into a running bounce after a Split grid append (2026-09-12).
        // The bounds are set here; the offset is pulled inside them on the next DRAW, against the final
        // measure (ClampOffsetToBoundsIfPending): content that really fits lands on 0 there.
        _scrollMinX = ContentOffsetBounds.Left;
        _scrollMaxX = 0;

        _scrollMinY = ContentOffsetBounds.Top;
        _scrollMaxY = 0;

        // Pull an offset the new bounds no longer contain back inside them - but on the next DRAW, not here.
        // This runs from the measure pass, and a parent may measure this scroll more than once with
        // different sizes: a grid measures a star row provisionally before subtracting its Auto rows, so
        // the viewport is transiently taller and the bounds shorter. Clamping against those moved the
        // offset for good (a list sitting at its end jumped up by the other rows' height, device
        // 2026-09-19, DrawnCamera filter list). By the draw the final measure has set the final bounds.
        _clampOffsetToBoundsPending = true;

        IsViewportReady = true;
        onceAfterInitializeViewport = true;
    }

    bool _clampOffsetToBoundsPending;

    /// <summary>
    /// Called on draw after the bounds changed (see InitializeViewport).
    /// The draw path's content-size clamp does not cover this: SetMeasured already copies the content
    /// size into _lastContentSize during the measure pass, so after any re-measure the draw never sees a
    /// change. Shrinking content (fewer items) then left the viewport parked past its end forever with
    /// nothing on screen (device 2026-09-10, FiltersCamera looks strip: 38 looks -> 14, offset -1890
    /// against a max of -1791). Guards: settled measurement (MeasureVisible extents are transient
    /// mid-flight), and no clamp under a live gesture, fling/bounce or pull-to-refresh, where being past
    /// the edge is intentional.
    /// </summary>
    protected virtual void ClampOffsetToBoundsIfPending()
    {
        if (!_clampOffsetToBoundsPending)
            return;
        _clampOffsetToBoundsPending = false;

        AimBounceAtBounds();

        if (IsContentMeasured && !IsUserPanning && !IsScrolling && !IsRefreshing)
        {
            var overscroll = CalculateOverscrollDistance((float)ViewportOffsetX, (float)ViewportOffsetY);
            if (overscroll.X != 0)
            {
                ViewportOffsetX -= overscroll.X;
                _panningCurrentOffsetPts.X -= overscroll.X;
            }

            if (overscroll.Y != 0)
            {
                OffsetVisibleAnchorY(-overscroll.Y);
            }
        }
    }

    // the edges the running bounces return to
    float _bounceToX, _bounceToY;

    /// <summary>
    /// A bounce goes on when the scroll is measured again on the way. When its edge moved, it returns to the new one,
    /// or ends when the content now reaches past the offset.
    /// </summary>
    void AimBounceAtBounds()
    {
        static bool Moved(float to, float min, float max) => Math.Abs(to - max) > 0.5f && Math.Abs(to - min) > 0.5f;

        if (_vectorAnimatorBounceY is { IsRunning: true } && Moved(_bounceToY, _scrollMinY, _scrollMaxY))
        {
            _vectorAnimatorBounceY.Stop();
            var y = (float)ViewportOffsetY;
            BounceY(y, y - CalculateOverscrollDistance(0, y).Y, 0);
        }

        if (_vectorAnimatorBounceX is { IsRunning: true } && Moved(_bounceToX, _scrollMinX, _scrollMaxX))
        {
            _vectorAnimatorBounceX.Stop();
            var x = (float)ViewportOffsetX;
            BounceX(x, x - CalculateOverscrollDistance(x, 0).X, 0);
        }
    }

    bool onceAfterInitializeViewport;

    /// <summary>
    /// False while a MeasureVisible list still measures its rows in the background: the content's extent is a guess
    /// then, so an offset cut to it is for the frame only and never written back.
    /// </summary>
    bool IsContentMeasured => !(Content is SkiaLayout list && list.IsTemplated
                                && list.MeasureItemsStrategy == MeasuringStrategy.MeasureVisible
                                && list.LastMeasuredIndexLocal < (list.EffectiveItemsSource?.Count ?? 0) - 1);

    public bool IsViewportReady { get; protected set; }

    public LinearDirectionType ScrollingDirection { get; protected set; }

    protected virtual void CheckAndSetIsStillAnimating()
    {
        if (!_animatorFlingY.IsRunning
            && !_animatorFlingX.IsRunning
            && !_vectorAnimatorBounceY.IsRunning
            && !_vectorAnimatorBounceX.IsRunning)
        {
            IsAnimating = false;
            Repaint(); //we need this for after scrolling events
        }
    }

    protected virtual void InitializeScroller(float scale)
    {
        if (_vectorAnimatorBounceY == null)
        {
            _vectorAnimatorBounceY = new(this)
            {
                OnStart = () => { IsAnimating = true; },
                OnStop = () =>
                {
                    UpdateLoadingLock(false);
                    IsSnapping = false;
                    if (_vectorAnimatorBounceY.WasStarted)
                    {
                        CheckAndSetIsStillAnimating();
                    }
                },
                OnUpdated = (value) =>
                {
                    ViewportOffsetY = (float)value; //not clamped
                }
            };

            _vectorAnimatorBounceX = new(this)
            {
                OnStart = () => { IsAnimating = true; },
                OnStop = () =>
                {
                    UpdateLoadingLock(false);
                    IsSnapping = false;
                    if (_vectorAnimatorBounceX.WasStarted)
                    {
                        CheckAndSetIsStillAnimating();
                    }
                },
                OnUpdated = (value) =>
                {
                    ViewportOffsetX = (float)value; //not clamped
                }
            };

            _animatorFlingX = new(this)
            {
                UseInterpolator = true,
                OnStart = () =>
                {
                    //_isSnapping = false;
                    IsAnimating = true;
                    OnScrollerStarted();
                },
                OnStop = () =>
                {
                    if (_animatorFlingX.WasStarted)
                    {
                        OnScrollerStopped();
                        CheckAndSetIsStillAnimating();
                    }
                },
                OnUpdated = (value) =>
                {
                    var clamped = ClampOffset((float)value, 0, ContentOffsetBounds);
                    ViewportOffsetX = clamped.X;

                    OnScrollerUpdated();
                }
            };

            _animatorFlingY = new(this)
            {
                UseInterpolator = true,
                OnStart = () =>
                {
                    IsAnimating = true;
                    //_isSnapping = false;
                    OnScrollerStarted();
                },
                OnStop = () =>
                {
                    if (_animatorFlingY.WasStarted)
                    {
                        OnScrollerStopped();
                        CheckAndSetIsStillAnimating();
                    }
                },
                OnUpdated = (value) =>
                {
                    var clamped = ClampOffset(0, (float)value, ContentOffsetBounds);
                    ViewportOffsetY = clamped.Y;

                    OnScrollerUpdated();
                }
            };

            _scrollerX = new(this)
            {
                OnStart = () => { IsAnimating = true; },
                OnStop = () =>
                {
                    IsSnapping = false;
                    if (_scrollerX.WasStarted)
                    {
                        CheckAndSetIsStillAnimating();
                    }
                    //SkiaImageLoadingManager.Instance.IsLoadingLocked = false;
                }
            };

            _scrollerY = new(this)
            {
                OnStart = () => { IsAnimating = true; },
                OnStop = () =>
                {
                    IsSnapping = false;
                    if (_scrollerY.WasStarted)
                    {
                        CheckAndSetIsStillAnimating();
                    }
                }
            };
        }

        SetDetectIndexChildPoint(TrackIndexPosition);

        this.UpdateVisibleIndex();

        // a parent may measure this scroll at several sizes before the final one: an index order waits for Draw, which
        // runs it every frame on the final layout
        if (!OrderedScrollToIndex.IsSet)
            ExecuteDelayedScrollOrders();

        if (CheckNeedToSnap())
            Snap(0);
    }

    /// <summary>
    /// Use Range scroller, offset in Units
    /// </summary>
    /// <param name="offset"></param>
    /// <param name="animate"></param>
    public void ScrollToX(float offset, bool animate)
    {
        if (animate)
        {
            _scrollerX.Start(
                (value) => { ViewportOffsetX = (float)value; },
                InternalViewportOffset.Units.X, offset, (uint)ScrollingSpeedMs, ScrollingEasing);
        }
        else
        {
            ViewportOffsetX = offset;
            IsSnapping = false;
        }
    }

    /// <summary>
    /// Use Range scroller, offset in Units
    /// </summary>
    /// <param name="offset"></param>
    /// <param name="animate"></param>
    protected void ScrollToY(float offset, bool animate)
    {
        if (animate)
        {
            _scrollerY.Start(
                (value) => { ViewportOffsetY = (float)value; },
                InternalViewportOffset.Units.Y, offset, (uint)ScrollingSpeedMs, ScrollingEasing);
        }
        else
        {
            ViewportOffsetY = offset;
            IsSnapping = false;
        }
    }

    protected virtual void OnScrollerStarted()
    {
        UpdateLoadingLock(new Vector2(
            _animatorFlingX.Parameters.InitialVelocity,
            _animatorFlingY.Parameters.InitialVelocity)
        );
    }

    protected virtual void OnScrollerUpdated()
    {
        UpdateLoadingLock(new Vector2(
            _animatorFlingX.CurrentVelocity,
            _animatorFlingY.CurrentVelocity));
    }

    protected virtual void BounceIfNeeded(ScrollFlingAnimator animator)
    {
        if (animator.SelfFinished)
        {
            var remainingVelocity = animator.Parameters.VelocityAt(animator.Speed);

            var velocity = remainingVelocity;

            if (Math.Abs(remainingVelocity) > MaxBounceVelocity)
            {
                velocity = Math.Sign(remainingVelocity) * MaxBounceVelocity;
            }

            var swipeThreshold = ThesholdSwipeOnUp * RenderingScale;
            if (Math.Abs(velocity) > swipeThreshold)
            {
                if (animator == _animatorFlingY)
                {
                    BounceY((float)ViewportOffsetY, _axis.Y, velocity);
                }
                else if (animator == _animatorFlingX)
                {
                    BounceX((float)ViewportOffsetX, _axis.X, velocity);
                }
            }
        }
    }


    protected virtual void OnScrollerStopped()
    {
        UpdateLoadingLock(false);


        //if (CheckNeedToSnap())
        //{
        //    Snap(SystemAnimationTimeSecs);
        //}
        //else
        {
            //scroll ended prematurely by our intent because it would end past the bounds
            if (Bounces)
            {
                if (_changeSpeed != null)
                {
                    BounceIfNeeded(_animatorFlingY);
                    BounceIfNeeded(_animatorFlingX);
                }
            }
        }
    }

    public virtual void ExecuteDelayedScrollOrders()
    {
        if (OrderedScrollToIndex.IsSet)
        {
            ExecuteScrollToIndexOrder();
        }
        else
        {
            ExecuteScrollToOrder();
        }
    }

    /*

    basic concept:

    when finger goes up we check where the scrolling would end with current velocity.
    if it is outside of the bounds we adjust the scroling duration so it ends near the bounds,
    otherwise we start scrolling animator as usual.

    when scrolling animator stops natually
    we check if we are outside of the bounds then start bouncing animator if needed

    when animator passes offsets to props they get clamped, see below

    if the finger goes down we stop animators unnaturally

    when the finger is down we can pan: we apply rubber clamp to offsets if bounce prop is true,
    otherwise we apply simple clamp

     */

    //deceleration slow 0.999
    // deceleration normal 0.998
    // deceleration fast 0.99

    void BounceX(float offsetFrom, float offsetTo, float velocity)
    {
        //Super.Log($"[SCROLL] {this.Tag} *BOUNCE* to {offsetTo.Y} v {velocity.Y}..");

        var displacement = offsetFrom - offsetTo;

        //Debug.WriteLine($"[BOUNCE] {offsetFrom} - {offsetTo} with {velocity}");

        if (displacement != 0)
        {
            var spring = new Spring((float)(1 * (1 + RubberDamping)), 200, (float)(0.5f * (1 + RubberDamping)));
            _animatorFlingX.Stop();
            _bounceToX = offsetTo;
            _vectorAnimatorBounceX.Initialize(offsetTo, displacement, velocity, spring);
            _vectorAnimatorBounceX.Start();
        }
        else
        {
            IsSnapping = false;
        }
    }

    void BounceY(float offsetFrom, float offsetTo, float velocity)
    {
        //Super.Log($"[SCROLL] {this.Tag} *BOUNCE* to {offsetTo.Y} v {velocity.Y}..");

        var displacement = offsetFrom - offsetTo;

        //Debug.WriteLine($"[BOUNCE] {offsetFrom} - {offsetTo} with {velocity}");

        if (displacement != 0)
        {
            _animatorFlingY.Stop();
            var spring = new Spring((float)(1 * (1 + RubberDamping)), 200, (float)(0.5f * (1 + RubberDamping)));
            _bounceToY = offsetTo;
            _vectorAnimatorBounceY.Initialize(offsetTo, displacement, velocity, spring);
            _vectorAnimatorBounceY.Start();
        }
        else
        {
            IsSnapping = false;
        }
    }

    /// <summary>
    /// This uses whole viewport size, do not use this for snapping
    /// </summary>
    /// <param name="overscrollPoint"></param>
    /// <param name="contentRect"></param>
    /// <param name="viewportSize"></param>
    /// <returns></returns>
    public static SKPoint GetClosestSidePoint(SKPoint overscrollPoint, SKRect contentRect, SKSize viewportSize)
    {
        SKPoint closestPoint = new SKPoint();

        // The overscrollPoint represents the negative of the content offset, so we need to reverse it for calculation
        SKPoint contentOffset = new SKPoint(-overscrollPoint.X, -overscrollPoint.Y);

        var width = contentRect.Width - viewportSize.Width;
        if (width < 0)
            width = 0;

        if (contentOffset.X < 0) //scrolling to  right
            closestPoint.X = contentRect.Left;
        else if (contentOffset.X > 0) //scrolling to left
            closestPoint.X = width;
        else
            closestPoint.X = contentOffset.X;

        var height = contentRect.Height - viewportSize.Height;
        if (height < 0)
            height = 0;

        if (contentOffset.Y < 0) //scrolling to bottom
            closestPoint.Y = contentRect.Top;
        else if (contentOffset.Y > 0) //scrolling to top
            closestPoint.Y = height;
        else
            closestPoint.Y = contentOffset.Y;

        // Reverse the offset back to the overscroll representation for the result
        closestPoint.X = -closestPoint.X;
        closestPoint.Y = -closestPoint.Y;

        return closestPoint;
    }

    public static SKPoint ClosestPoint(SKRect rect, SKPoint point)
    {
        SKPoint result = point;

        if (!rect.ContainsInclusive(point))
        {
            if (point.X < rect.Left)
                result.X = rect.Left;
            else if (point.X > rect.Right)
                result.X = rect.Right;

            if (point.Y < rect.Top)
                result.Y = rect.Top;
            else if (point.Y > rect.Bottom)
                result.Y = rect.Bottom;
        }

        return result;
    }

    /// <summary>
    /// Whether the scrolling offset in inside scrollable bounds or not
    /// </summary>
    /// <param name="offset"></param>
    /// <returns></returns>
    protected virtual bool OffsetOk(Vector2 offset)
    {
        if (offset.Y >= ContentOffsetBounds.Top && offset.Y <= ContentOffsetBounds.Bottom
                                                && offset.X >= ContentOffsetBounds.Left &&
                                                offset.X <= ContentOffsetBounds.Right)
            return true;

        return false;
    }

    public bool OverScrolled
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get { return OverscrollDistance != Vector2.Zero; }
    }

    protected float ptsContentWidth;

    protected float ptsContentHeight;

    /// <summary>
    /// There are the bounds the scroll offset can go to..
    /// This is NOT the bounds for the whole content.
    /// In POINTS not pixels!!!
    /// </summary>
    public virtual SKRect GetContentOffsetBounds()
    {
        ptsContentWidth = ContentSize.Units.Width;
        ptsContentHeight = ContentSize.Units.Height;

        // Managed (planes) virtualization renders per-plane sliding windows, so the shared measured
        // ContentSize is only a small seed window and can even collapse once everything is measured.
        // Derive the scroll extent from a STABLE average-item estimate (avg * item count) that matches
        // the per-plane window grid, so the scroll range always spans the whole virtual list.
        if (UseVirtual && Content is SkiaLayout vlayout && vlayout.IsTemplated
            && vlayout.MeasureItemsStrategy == MeasuringStrategy.MeasureVisible
            && vlayout.EffectiveItemsSource != null && vlayout.EffectiveItemsSource.Count > 0)
        {
            float scale = (float)RenderingScale;
            if (scale <= 0) scale = 1;
            float avgPx = vlayout.GetAverageItemHeightPixels(scale);
            float spacingPx = (float)(vlayout.Spacing * scale);
            double estTotalPts = ((avgPx + spacingPx) * vlayout.EffectiveItemsSource.Count) / scale;

            if (Orientation == ScrollOrientation.Vertical && estTotalPts > ptsContentHeight)
                ptsContentHeight = (float)estTotalPts;
            else if (Orientation == ScrollOrientation.Horizontal && estTotalPts > ptsContentWidth)
                ptsContentWidth = (float)estTotalPts;
        }

        if (Orientation == ScrollOrientation.Vertical)
        {
            ptsContentHeight += HeaderSize.Units.Height + FooterSize.Units.Height + (float)ContentOffset + _keyboardInset;
        }

        if (Orientation == ScrollOrientation.Horizontal)
        {
            ptsContentWidth += HeaderSize.Units.Width + FooterSize.Units.Width + (float)ContentOffset;
        }

        // Subtract the ARRANGED box, not MeasuredSize. MeasuredSize is what this scroll asked its
        // parent for and therefore includes its own margins, while the content is laid out inside the
        // arranged rect minus padding — so any inset on the scroll itself (margin, padding, or both)
        // made the offset bounds that much too small and the last inset points of content unreachable.
        // The React head does the same thing with DrawingRect (SkiaScroll.ts OnLayoutChanged), which is
        // why the same demo page scrolls to its end there and not here. Viewport is used rather than
        // DrawingRect because DrawingRect is only margin-adjusted: measured 726 / DrawingRect 726 /
        // Viewport 690 for a scroll with 36 of padding, so DrawingRect would fix the margin case and
        // leave the padding case short.
        // Identical to the previous expression whenever the scroll has no margin and no padding, and
        // the fallback keeps the old value on a pass that runs before the viewport is known.
        var viewportUnits = Viewport.Units;
        var viewportWidth = viewportUnits.Width > 0 ? viewportUnits.Width : MeasuredSize.Units.Width;
        var viewportHeight = viewportUnits.Height > 0 ? viewportUnits.Height : MeasuredSize.Units.Height;

        var width = ptsContentWidth - viewportWidth;
        var height = ptsContentHeight - viewportHeight;

        if (height < 0)
            height = 0;

        if (width < 0)
            width = 0;

        // CLAMP TRAVEL TO MEASURED (not extent) while the bg pass is still measuring. ptsContentHeight above
        // is the full ESTIMATED extent — kept as-is so the scrollbar/anchor (TrackIndexPosition) stay stable.
        // But the scroll must not TRAVEL past the cells that actually exist in the structure, or it lands on
        // un-materialized space => blank. So narrow ONLY the offset bounds to the measured content; the unready
        // edge becomes a temporary content edge (normal bounce applies) and grows as measurement progresses.
        // Pure scroll-side, no structure writes => Android-safe and reproducible single-thread.
        // CLAMP TRAVEL TO MEASURED (not extent) while the structure is incomplete. ptsContentHeight above is
        // the full ESTIMATED extent — kept as-is so the scrollbar/anchor (TrackIndexPosition) stay stable. But
        // the scroll must not TRAVEL past the cells that actually exist in the structure, or it lands on
        // un-materialized space => blank. Narrow ONLY the offset bounds to the measured content; the unready
        // edge becomes a temporary content edge (normal bounce + LoadMore apply) and grows as measurement
        // progresses. Gate on LastMeasuredIndexLocal < Count-1 (reliable "incomplete"), NOT IsBackgroundMeasuring
        // (that flag is False during the blank window). Pure scroll-side, no structure writes => thread-safe.
        // (windowed sources are exempt: their extent is virtual — see the window extension below —
        // and clamping to the measured slice would re-create the hard wall the extension removes)
        if (Content is SkiaLayout mvLayout && mvLayout.IsTemplated
            && mvLayout.MeasureItemsStrategy == MeasuringStrategy.MeasureVisible
            && mvLayout.ItemsWindow == null
            && mvLayout.EffectiveItemsSource != null && mvLayout.EffectiveItemsSource.Count > 0
            && mvLayout.LastMeasuredIndexLocal < mvLayout.EffectiveItemsSource.Count - 1)
        {
            double measuredEndPts = mvLayout.GetMeasuredContentEnd(); // points, top of last measured cell
            if (measuredEndPts > 0)
            {
                float scaleC = (float)RenderingScale; if (scaleC <= 0) scaleC = 1;
                double oneCellPts = mvLayout.GetAverageItemHeightPixels(scaleC) / scaleC + mvLayout.Spacing;
                // same extras the extent got, so the limit is in the same coordinate space as 'height'/'width'
                double extras = (Orientation == ScrollOrientation.Vertical
                                    ? HeaderSize.Units.Height + FooterSize.Units.Height
                                    : HeaderSize.Units.Width + FooterSize.Units.Width) + (float)ContentOffset;
                double measuredTravel = (measuredEndPts + oneCellPts + extras)
                                        - (Orientation == ScrollOrientation.Vertical
                                            ? MeasuredSize.Units.Height : MeasuredSize.Units.Width);
                if (Orientation == ScrollOrientation.Vertical)
                {
                    if (measuredTravel >= 0 && measuredTravel < height)
                        height = (float)measuredTravel; // narrows bounds.Top only; ptsContentHeight (extent) untouched
                }
                else
                {
                    if (measuredTravel >= 0 && measuredTravel < width)
                        width = (float)measuredTravel;
                }
            }
        }

        // WINDOWED SOURCE = VIRTUAL EXTENT. The layout materializes only a physical slice (e.g. 128)
        // of a bigger ItemsSource (e.g. 1000). Reporting the SLICE as the scroll extent makes the
        // scroll STOP DEAD at the slice end whenever slides can't outrun the user (guaranteed on
        // single-threaded targets: measurement/slides only progress between frames). The slice end is
        // NOT the end of content — extend forward travel past the slice so slides can chase the offset,
        // each head trim compensating it back: the traveler never meets a wall.
        // The extension is CAPPED at a chase headroom (2 viewports, always > one slide batch): an
        // unbounded remainder estimate let the viewport strand deep in unmaterialized space (blank
        // frames, adapter in-use collapse, edge LoadMore starved on vis=-1 — harness regressions).
        // Headroom advances as slides land, so sustained scrolling still traverses the whole source.
        // Backward needs no extension: head inserts land at local 0 with offset compensation, and
        // backward slides fire at the local-top margin before the clamp is ever reached.
        _windowTravelExtension = 0;
        if (Content is SkiaLayout wLayout && wLayout.ItemsWindow != null && wLayout.ItemsSource != null)
        {
            int below = wLayout.ItemsSource.Count - wLayout.ItemsWindow.WindowEnd;
            if (below > 0)
            {
                float scaleW = (float)RenderingScale;
                if (scaleW <= 0) scaleW = 1;
                double cellPts = wLayout.GetAverageItemHeightPixels(scaleW) / scaleW + wLayout.Spacing;
                double headroomPts = 2 * (Orientation == ScrollOrientation.Vertical
                    ? MeasuredSize.Units.Height : MeasuredSize.Units.Width);
                double extension = Math.Min(below * cellPts, headroomPts);
                _windowTravelExtension = (float)extension;
                if (Orientation == ScrollOrientation.Vertical)
                    height += (float)extension;
                else
                    width += (float)extension;
            }
        }

        var rect = new SKRect(-width, -height, 0, 0);

        return rect;
    }


    /// <summary>
    ///
    /// In POINTS not pixels!!!
    /// </summary>
    /// <param name="x"></param>
    /// <param name="y"></param>
    /// <returns></returns>
    public Vector2 CalculateOverscrollDistance(float x, float y)
    {
        float overscrollX = 0f;
        float overscrollY = 0f;

        if (x > _scrollMaxX)
        {
            overscrollX = x - _scrollMaxX;
        }
        else if (x < _scrollMinX)
        {
            overscrollX = -(_scrollMinX - x);
        }

        if (y > _scrollMaxY)
        {
            overscrollY = y - _scrollMaxY;
        }
        else if (y < _scrollMinY)
        {
            overscrollY = -(_scrollMinY - y);
        }

        //if (overscrollY != 0)
        //{
        //    Debug.WriteLine($"[SCROLL] overscroll Y {overscrollY}");
        //}

        return new Vector2(overscrollX, overscrollY);
    }

    protected double _minVelocity = 1.5;

    private float _DecelerationRatio = 0.002f;

    public float DecelerationRatio
    {
        get { return _DecelerationRatio; }
        set
        {
            if (_DecelerationRatio != value)
            {
                _DecelerationRatio = value;
                OnPropertyChanged();
            }
        }
    }

    public void UpdateFriction()
    {
        var friction = FrictionScrolled;
        if (friction < 0.1)
        {
            //silent clamp
            friction = 0.1f;
        }

        DecelerationRatio = (float)friction / 100f; // 0.2 => 0.002
    }

    /// <summary>
    /// Rendering scales below this use the pixel-aware fling finish (short ease-out instead of the
    /// asymptotic sub-pixel tail, which shows as jagged 1px hops on low-density displays).
    /// Scales at or above it keep the classic smooth exponential die-out. Default 1.5.
    /// </summary>
    public static float PixelAwareFlingFinishBelowScale = 1.5f;

    public virtual bool StartToFlingFrom(ScrollFlingAnimator animator, float from, float velocity)
    {
        var contentOffset = from;

        animator.InitializeWithVelocity(contentOffset, velocity, 1f - DecelerationRatio);

        if (PrepareToFlingAfterInitialized(animator))
        {
            animator.RunAsync(null).ConfigureAwait(false);
            return true;
        }

        return false;
    }

    protected virtual async Task<bool> FlingFrom(ScrollFlingAnimator animator, float from, float velocity)
    {
        //todo - add cancellation support

        //	Trace.WriteLine($"[FLING] velocity {velocity}");

        var contentOffset = from; // new float((float)ViewportOffsetX, (float)ViewportOffsetY);

        animator.InitializeWithVelocity(contentOffset, velocity, 1f - DecelerationRatio);

        return await FlingAfterInitialized(animator);
    }

    protected virtual async Task<bool> FlingToAuto(ScrollFlingAnimator animator, float from, float to,
        float changeSpeedSecs = 0)
    {
        var velocity = animator.Parameters.VelocityToZero(from, to, changeSpeedSecs);

        animator.InitializeWithVelocity(from, velocity, 1f - DecelerationRatio);

        if (changeSpeedSecs > 0)
            animator.Speed = changeSpeedSecs;

        return await FlingAfterInitialized(animator);
    }

    protected virtual async Task<bool> FlingTo(ScrollFlingAnimator animator, float from, float to, float timeSeconds)
    {
        var velocity = animator.Parameters.VelocityTo(from, to, timeSeconds);

        animator.InitializeWithVelocity(from, velocity, 1f - DecelerationRatio);

        animator.Speed = timeSeconds;

        return await FlingAfterInitialized(animator);
    }

    protected virtual bool PrepareToFlingAfterInitialized(ScrollFlingAnimator animator)
    {
        // Pixel-aware finish replaces the sub-pixel exponential tail with a short ease-out landing on
        // the px grid — ONLY on low-density displays (desktop 100-125%), where the tail renders as
        // visible 1px hops with growing pauses ("jagged fling ending"). On high-DPI screens the same
        // tail is sub-visual and reads as the natural smooth iOS-like die-out — keep it (device-tested:
        // the finish there trades smoothness for nothing). 0 disables.
        animator.PixelsScale = RenderingScale < PixelAwareFlingFinishBelowScale ? RenderingScale : 0;

        var destination = animator.Parameters.Destination;
        bool offsetOk = true;

        var destinationPoint = SKPoint.Empty;
        if (animator == _animatorFlingX)
        {
            destinationPoint = new SKPoint(destination, 0);
            offsetOk = OffsetOk(new(destination, 0));
        }
        else if (animator == _animatorFlingY)
        {
            destinationPoint = new SKPoint(0, destination);
            offsetOk = OffsetOk(new(0, destination));
        }

        _changeSpeed = null;

        // A windowed source publishes only a SLICE: ContentOffsetBounds ends at the slice plus a
        // capped chase headroom (2 viewports, see GetContentOffsetBounds), NOT at the end of the real
        // content. Cutting the fling against that provisional wall killed it in ~20ms — the scroll
        // froze dead at every window slide/engage until the user touched again. There IS more content
        // below, so let the fling decelerate naturally and let the per-frame clamp hold it while the
        // slides chase; the wall moves forward as they land.
        if (!offsetOk && animator == _animatorFlingY && _windowTravelExtension > 0 &&
            destination < ContentOffsetBounds.Top)
        {
            offsetOk = true;
        }

        if (!offsetOk) //detected that scroll will end past the bounds
        {
            var clamped = ClampOffset((float)destinationPoint.X, (float)destinationPoint.Y, ContentOffsetBounds, true);
            var closestPoint = new SKPoint(clamped.X, clamped.Y);

            if (animator == _animatorFlingX)
            {
                _axis = _axis with { X = closestPoint.X };
                _changeSpeed = animator.Parameters.DurationToValue(closestPoint.X);
                animator.Speed = _changeSpeed.Value;
            }
            else if (animator == _animatorFlingY)
            {
                _axis = _axis with { Y = closestPoint.Y };
                _changeSpeed = animator.Parameters.DurationToValue(closestPoint.Y);
                animator.Speed = _changeSpeed.Value;
                _flingCutEdgeY = ContentOffsetBounds.Top;
            }
        }

        return animator.Speed > 0;
    }

    protected async Task<bool> FlingAfterInitialized(ScrollFlingAnimator animator)
    {
        if (PrepareToFlingAfterInitialized(animator))
        {
            await animator.RunAsync(null);

            IsSnapping = false;

            return true;
        }

        return false;
    }

    /// <summary>
    /// We might order a scroll before the control was drawn, so it's a kind of startup position
    /// saved every time one calls ScrollTo
    /// </summary>
    public ScrollToPointOrder OrderedScrollTo = ScrollToPointOrder.NotValid;

    /// <summary>
    /// We might order a scroll before the control was drawn, so it's a kind of startup position
    /// saved every time one calls ScrollToIndex
    /// </summary>
    // Explicitly "no order". The struct's default has Index 0 and IsSet means Index >= 0, so an
    // uninitialised field is a pending ScrollToIndex(0) that nobody issued: every scroll was born with it
    // and retried it each frame. Harmless only while index scrolls were broken on the axis it targeted.
    protected ScrollToIndexOrder OrderedScrollToIndex = ScrollToIndexOrder.Default;

    // Homing state for a pending OrderedScrollToIndex: the order is held until ARRIVAL (so the
    // LoadMore gate stays closed for the whole animated travel and the retry can re-aim if content
    // resizes mid-flight). Tracks the offset actually issued plus a stall watchdog for scrolls that
    // clamp short of the computed target.
    private SKPoint _orderedIssuedTarget;
    private bool _orderedIssuedTargetValid;
    private SKPoint _orderedWatchdogOffset;
    private int _orderedStalledFrames;
    private int _orderedReissues;

    /// <summary>
    /// Clears a pending ScrollToIndex order and its homing/watchdog state.
    /// </summary>
    protected void ClearOrderedScrollToIndex()
    {
        OrderedScrollToIndex = ScrollToIndexOrder.Default;
        _orderedIssuedTargetValid = false;
        _orderedStalledFrames = 0;
        _orderedReissues = 0;
    }

    /// <summary>Index of the pending ScrollToIndex order (local to a windowed source), -1 when none.</summary>
    internal int PendingScrollToIndex => OrderedScrollToIndex.Index;

    /// <summary>Drops the pending ScrollToIndex order when it is still the one for <paramref name="index"/>.</summary>
    internal void CancelScrollToIndex(int index)
    {
        if (OrderedScrollToIndex.IsSet && OrderedScrollToIndex.Index == index)
            ClearOrderedScrollToIndex();
    }

    public bool OrderedScrollToIndexIsSet
    {
        get
        {
            return OrderedScrollToIndex.IsSet;
        }
    }

    /// <summary>
    /// True while an explicit ScrollToIndex order is pending. The head-insert viewport pin
    /// (CommitPendingHeadInsert) is suppressed when this is set: an explicit scroll target and the
    /// position-preserving pin are mutually exclusive intents — honoring both in the same frame causes
    /// a 1-frame blink (e.g. a just-sent message that orders ScrollToIndex(0)).
    /// </summary>
    public bool HasPendingScrollOrder => OrderedScrollToIndex.IsSet;

    /// <summary>
    /// In Units
    /// </summary>
    /// <param name="offset"></param>
    /// <param name="animate"></param>
    /// <summary>
    /// Forward chase-headroom (points) currently included in ContentOffsetBounds for a windowed
    /// source (see the virtual-extent block in GetContentOffsetBounds). Zero when no window or the
    /// window reached the source end. INCREMENTAL user travel (wheel/pan/fling) may use it — slides
    /// chase the offset; ABSOLUTE programmatic targets (ScrollToIndex) must NOT aim into it: a jump
    /// clamped against the extended bounds landed the viewport in the VOID past the last item
    /// (empty screen, vis=-1) until user interaction pulled it back.
    /// </summary>
    protected float _windowTravelExtension;

    /// <summary>ContentOffsetBounds with the window chase-headroom removed: the REAL content travel.</summary>
    protected SKRect GetHardContentOffsetBounds()
    {
        var b = ContentOffsetBounds;
        if (_windowTravelExtension > 0)
        {
            if (Orientation == ScrollOrientation.Vertical)
                return new SKRect(b.Left, b.Top + _windowTravelExtension, b.Right, b.Bottom);
            return new SKRect(b.Left + _windowTravelExtension, b.Top, b.Right, b.Bottom);
        }
        return b;
    }

    protected void ScrollToOffset(Vector2 targetOffset, float maxTimeSecs)
    {
        StopScrolling();

        if (maxTimeSecs > 0 && Height > 0)
        {
            ScrollToX(targetOffset.X, true);
            ScrollToY(targetOffset.Y, true);
        }
        else
        {
            ViewportOffsetX = targetOffset.X;
            ViewportOffsetY = targetOffset.Y;
            IsSnapping = false;
            this.UpdateVisibleIndex();
        }
    }

    public virtual void MoveToY(float value)
    {
        if (!ScrollLocked)
        {
            ViewportOffsetY = value;
        }
    }

    public virtual void MoveToX(float value)
    {
        if (!ScrollLocked)
        {
            ViewportOffsetX = value;
        }
    }

    public void ScrollToIndex(int index, bool animate, RelativePositionType option = RelativePositionType.Start,
        bool clamp = false)
    {
        // Built-in source window engaged: the public API speaks GLOBAL (ItemsSource-space) indices.
        // Resident target -> plain local mapping; non-resident -> the window rebases centered on it
        // (staged full replace) and the ordered scroll below waits that out before resolving geometry.
        if (Content is SkiaLayout { ItemsWindow: not null } windowed)
        {
            index = windowed.ItemsWindow.MapToLocalForScroll(index);
        }

        //saving to use upon creating control if this was called before its internal structure was really created
        OrderedScrollToIndex = new()
        {
            Animated = animate,
            RelativePosition = option,
            Index = index,
            Clamp = clamp
        };
        _orderedIssuedTargetValid = false; // fresh order: previous homing state is void
        _orderedStalledFrames = 0;
        _orderedReissues = 0;

        ExecuteScrollToIndexOrder();
    }

    public bool ExecuteScrollToOrder()
    {
        if (OrderedScrollTo.IsValid)
        {
            ScrollToOffset(new Vector2(OrderedScrollTo.Location.X, OrderedScrollTo.Location.Y), OrderedScrollTo.MaxTimeSecs);
            OrderedScrollTo = ScrollToPointOrder.NotValid;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Repaints and makes sure the next frame comes even when called from inside a draw (a held ScrollToIndex order
    /// retries every frame until it resolves; a Repaint alone is dropped mid-frame on the desktop heads).
    /// </summary>
    void RepaintNextFrame()
    {
        Repaint();
        Superview?.RequestNextFrame();
    }

    public bool ExecuteScrollToIndexOrder()
    {
        if (OrderedScrollToIndex.IsSet)
        {
            if (Content is SkiaLayout layout)
            {
                if (layout.HasPendingStructureChanges)
                {
                    RepaintNextFrame(); // they are applied by drawing
                    return false;
                }

                // MeasureVisible: the target's geometry is REAL only once measurement has passed it
                // (LastMeasuredIndexLocal); before that its Destination and the content bounds are estimates.
                // The old gate ("IsBackgroundMeasuring && progress < index") had a hole: background idle +
                // target unmeasured passed through, the offset was computed from estimates, fired and
                // self-cleared — a window jump (ScrollToOldest) landed short and never corrected. Hold the
                // order until the target is really measured; if measurement is idle, KICK it toward the
                // target (the draw-side restart alone starves behind pending changes). Repaint keeps retry
                // frames coming while we hold. Bounded: measured progress is monotonic per kick; if a kick
                // is impossible (no constraints yet), fall through and resolve with estimates once instead
                // of deadlocking.
                if (layout.IsTemplated && layout.EffectiveItemsSource != null
                    && OrderedScrollToIndex.Index < layout.EffectiveItemsSource.Count
                    && layout.LastMeasuredIndexLocal < OrderedScrollToIndex.Index)
                {
                    if (layout.MeasureItemsStrategy == MeasuringStrategy.MeasureVisible)
                    {
                        if (layout.IsBackgroundMeasuring || layout.KickBackgroundMeasurement())
                        {
                            RepaintNextFrame();
                            return false;
                        }
                    }
                    else
                    {
                        // Sync strategies (MeasureFirst): after a windowed jump's full-replace reset the
                        // content is unmeasured for a frame or two — resolving now clamps the target into
                        // "already there" and self-clears without moving (jump lands short). The next
                        // measure pass restores the frontier; just hold the order until then.
                        RepaintNextFrame();
                        return false;
                    }
                }
            }

            //saving to use upon creating control if this was called before its internal structure was really created
            var offset = CalculateScrollOffsetForIndex(OrderedScrollToIndex.Index,
                OrderedScrollToIndex.RelativePosition);

            if (PointIsValid(offset))
            {
                // A jump target must land INSIDE real content: clamp against the HARD bounds
                // (chase-headroom removed) — a target clamped by the downstream ScrollToY against
                // the EXTENDED bounds landed the viewport in the void past the last item.
                var hard = GetHardContentOffsetBounds();
                offset = new SKPoint(
                    Math.Clamp(offset.X, hard.Left, hard.Right),
                    Math.Clamp(offset.Y, hard.Top, hard.Bottom));

                if (OrderedScrollToIndex.ToContentEnd)
                {
                    offset = Orientation == ScrollOrientation.Horizontal
                        ? new SKPoint(hard.Left, offset.Y)
                        : new SKPoint(offset.X, hard.Top);
                }

                if (AreEqual((float)InternalViewportOffset.Units.X, offset.X, 0.5)
                    && AreEqual((float)InternalViewportOffset.Units.Y, offset.Y, 0.5))
                {
                    ClearOrderedScrollToIndex();
                    return true;
                }

                // The order stays PENDING until we actually arrive (checked above), not just until the
                // scroll is issued. Clearing on issue opened the LoadMore gate for the whole animated
                // travel: an inverted-chat jump to the oldest starts its animation at the newest edge —
                // exactly the LoadNewer trigger zone — so LoadMore fired one frame into the flight, grew
                // the content mid-travel and the jump landed mid-list. Held, the gate stays closed and
                // the per-frame retry re-aims automatically if content resizes during the flight.
                var alreadyHoming = _orderedIssuedTargetValid
                                    && AreEqual(_orderedIssuedTarget.X, offset.X, 1f)
                                    && AreEqual(_orderedIssuedTarget.Y, offset.Y, 1f);

                if (alreadyHoming)
                {
                    // Watchdog: the issued animation can be cut short (a competing animator/stop) or
                    // clamp short of the computed target — then "arrived" never trips. If the viewport
                    // stops moving while the order is still pending: RE-ISSUE the scroll (bounded), and
                    // only after retries are exhausted accept the landing, so a genuinely clamped target
                    // can't gate LoadMore forever.
                    var currentX = (float)InternalViewportOffset.Units.X;
                    var currentY = (float)InternalViewportOffset.Units.Y;
                    if (AreEqual(currentX, _orderedWatchdogOffset.X, 0.05f)
                        && AreEqual(currentY, _orderedWatchdogOffset.Y, 0.05f))
                    {
                        if (++_orderedStalledFrames > 10)
                        {
                            if (_orderedReissues < 2)
                            {
                                _orderedReissues++;
                                _orderedIssuedTargetValid = false; // force a fresh ScrollTo on the next retry
                                _orderedStalledFrames = 0;
                            }
                            else
                            {
                                ClearOrderedScrollToIndex();
                                return true;
                            }
                        }
                    }
                    else
                    {
                        _orderedStalledFrames = 0;
                        _orderedWatchdogOffset = new SKPoint(currentX, currentY);
                    }

                    RepaintNextFrame(); // keep retry frames coming until arrival
                    return false;
                }

                var time = 0f;
                if (OrderedScrollToIndex.Animated)
                    time = SystemAnimationTimeSecs;

                ScrollTo(offset.X, offset.Y, time, OrderedScrollToIndex.Clamp);
                _orderedIssuedTarget = offset;
                _orderedIssuedTargetValid = true;
                _orderedStalledFrames = 0;
                _orderedWatchdogOffset = new SKPoint((float)InternalViewportOffset.Units.X,
                    (float)InternalViewportOffset.Units.Y);
                RepaintNextFrame();
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Instant scroll to top
    /// </summary>
    public virtual void ResetPosition()
    {
        SetContentOffset(Vector2.Zero, false, false);
    }

    /// <summary>
    /// Easy-to-use helper around using a lower level ScrollTo function
    /// </summary>
    /// <param name="offset"></param>
    /// <param name="animated"></param>
    public void SetContentOffset(Vector2 offset, bool animated, bool clamp)
    {
        var speed = animated ? AutoScrollingSpeedMs : 0;

        ScrollTo(offset.X, offset.Y, speed, clamp);
    }

    /// <summary>
    /// Moves the content by <paramref name="dx"/>, <paramref name="dy"/> points from where it is, at once, kept inside the
    /// content. Positive values move toward the end (down, right), as a finger dragging up or left. Calls made frame
    /// after frame (an auto-scroll, a ticker, an animator of the app) count as scrolling, as a fling does:
    /// <see cref="IsScrolling"/> stays true until a frame passes without a call, then <see cref="ScrollingEnded"/> fires.
    /// </summary>
    public virtual void ScrollBy(float dx, float dy)
    {
        if (ScrollLocked)
            return;

        var clamped = ClampOffsetHard(ViewportOffsetX - dx, ViewportOffsetY - dy);
        ViewportOffsetX = clamped.X;
        ViewportOffsetY = clamped.Y;
        _scrollByFrames = 2; // this frame and one more: a call per frame keeps it scrolling
    }

    /// <summary>Frames left that count as scrolling after the last <see cref="ScrollBy"/>.</summary>
    int _scrollByFrames;

    public virtual void ScrollTo(float x, float y, float maxSpeedSecs, bool clamp)
    {
        StopScrolling();

        var clamped = ClampOffsetHard(x, y);

        OrderedScrollTo = ScrollToPointOrder.ToCoords(clamped.X, clamped.Y, maxSpeedSecs);

        if (!ExecuteScrollToOrder())
        {
            this.UpdateVisibleIndex();
        }
    }

    /// <summary>
    /// A screen reader pages the content (TalkBack scroll forward / back, VoiceOver's three-finger swipe): by the viewport
    /// less a tenth, animated. <paramref name="forward"/> moves toward the end (down, right). False when the content cannot
    /// move that way along that axis, so the reader gives its own "no more pages" feedback; <paramref name="probe"/> only
    /// answers that.
    /// </summary>
    public bool AccessibilityPage(bool vertical, bool forward, bool probe = false)
    {
        if (vertical ? Orientation == ScrollOrientation.Horizontal : Orientation == ScrollOrientation.Vertical)
            return false;

        var offset = InternalViewportOffset.Units;
        var current = vertical ? offset.Y : offset.X;
        var page = (vertical ? Viewport.Units.Height : Viewport.Units.Width) * 0.9f;
        var target = current + (forward ? -page : page);
        var clamped = ClampOffsetHard(vertical ? offset.X : target, vertical ? target : offset.Y);
        var moved = vertical ? clamped.Y : clamped.X;
        if (page <= 0 || Math.Abs(moved - current) < 1)
            return false;

        if (!probe)
            ScrollTo(vertical ? offset.X : moved, vertical ? moved : offset.Y, 0.25f, true);
        return true;
    }

    /// <summary>
    /// Scrolls every enclosing SkiaScroll so <paramref name="control"/> is inside its viewport
    /// (used when keyboard / screen-reader focus lands on an off-screen node). No-op when already visible.
    /// </summary>
    public static void EnsureVisible(SkiaControl control, float maxTimeSecs = 0.25f, float paddingPts = 8f) =>
        EnsureVisible(control, maxTimeSecs, paddingPts, 0);

    /// <summary>The same, keeping <paramref name="margin"/> (a share of the viewport) free around the control, see <see cref="RevealBy"/>.</summary>
    internal static void EnsureVisible(SkiaControl control, float maxTimeSecs, float paddingPts, float margin)
    {
        var parent = control?.Parent;
        while (parent is SkiaControl p)
        {
            if (p is SkiaScroll scroll)
            {
                var scale = (float)scroll.RenderingScale;
                // both rects where they are on screen now (a scroll inside a cached panel is blitted, its DrawingRect is not)
                var r = control.GetAccessibilityPixelRect();
                if (r.IsEmpty)
                {
                    // scrolled out of view, so not drawn and without a rect: scrolled in over the next frames
                    control.Superview?.AccessibilityManager.Reveal(control, margin);
                    return;
                }
                var (dx, dy) = scroll.RevealBy(r, paddingPts, margin);
                if (dx != 0 || dy != 0)
                {
                    var offset = scroll.InternalViewportOffset.Units;
                    scroll.ScrollTo(offset.X + dx, offset.Y + dy, maxTimeSecs, true);
                }
            }
            parent = p.Parent;
        }
    }

    /// <summary>
    /// How far, in points, the content moves until <paramref name="r"/> (canvas pixels) is inside the viewport. With a
    /// <paramref name="margin"/> this share of the viewport stays free before and after it along the scroll, as far as there
    /// is room and content: what comes next is drawn already.
    /// </summary>
    internal (float X, float Y) RevealBy(SKRect r, float paddingPts = 8f, float margin = 0)
    {
        var scale = (float)RenderingScale;
        var v = SKRect.Create(GetSelfDrawingPosition(), LastDrawnAt.Size);
        if (margin > 0)
        {
            paddingPts = 0;
            var along = Orientation == ScrollOrientation.Horizontal ? v.Width : v.Height;
            var length = Orientation == ScrollOrientation.Horizontal ? r.Width : r.Height;
            var free = Math.Min(along * margin, (along - length) / 2 - 1);
            if (free > 0)
                r.Inflate(Orientation == ScrollOrientation.Horizontal ? free : 0, Orientation == ScrollOrientation.Horizontal ? 0 : free);
        }

        float dx = 0, dy = 0;
        if (r.Top < v.Top) dy = (v.Top - r.Top) / scale + paddingPts;
        else if (r.Bottom > v.Bottom) dy = -((r.Bottom - v.Bottom) / scale + paddingPts);
        if (r.Left < v.Left) dx = (v.Left - r.Left) / scale + paddingPts;
        else if (r.Right > v.Right) dx = -((r.Right - v.Right) / scale + paddingPts);
        if (margin > 0)
        {
            var offset = InternalViewportOffset.Units;
            var target = ClampOffsetHard(offset.X + dx, offset.Y + dy);
            return (target.X - offset.X, target.Y - offset.Y);
        }

        return (dx, dy);
    }

    public void ScrollToTop(float maxTimeSecs)
    {
        // a big list keeps a slice of its source resident: offset 0 is the slice's first item
        if (Content is SkiaLayout { ItemsWindow.CanSlideBackward: true })
        {
            ScrollToIndex(0, maxTimeSecs > 0);
            return;
        }

        if (Orientation == ScrollOrientation.Vertical)
        {
            ScrollTo(InternalViewportOffset.Units.X, 0, maxTimeSecs, false);
        }
        else if (Orientation == ScrollOrientation.Horizontal)
        {
            ScrollTo(0, InternalViewportOffset.Units.Y, maxTimeSecs, false);
        }
        else
        {
            ScrollTo(0, 0, maxTimeSecs, false);
        }
    }

    public void ScrollToBottom(float maxTimeSecs)
    {
        // a big list keeps a slice of its source resident: the content ends with the slice's last item
        if (Content is SkiaLayout { ItemsWindow.CanSlideForward: true } big)
        {
            ScrollToContentEnd(big.ItemsWindow.Source.Count - 1, maxTimeSecs);
            return;
        }

        // For virtualized lists with unmeasured items, use estimated bottom position
        if (UseVirtual && Content is SkiaLayout layout && layout.IsTemplated &&
            layout.MeasureItemsStrategy == MeasuringStrategy.MeasureVisible)
        {
            ScrollToEstimatedBottom(maxTimeSecs);
            return;
        }

        // rows still being measured: the content ends lower than its size says now
        if (Content is SkiaLayout { IsTemplated: true, EffectiveItemsSource: { } items } rows
            && rows.LastMeasuredIndexLocal < items.Count - 1)
        {
            ScrollToContentEnd(rows.ItemsSource.Count - 1, maxTimeSecs);
            return;
        }

        // Standard scroll to bottom using measured content
        if (Orientation == ScrollOrientation.Vertical)
        {
            ScrollTo(InternalViewportOffset.Units.X, -ContentSize.Pixels.Height, maxTimeSecs, true);
        }
        else if (Orientation == ScrollOrientation.Horizontal)
        {
            ScrollTo(_scrollMinX, InternalViewportOffset.Units.Y, maxTimeSecs, true);
        }
        else
        {
            ScrollTo(_scrollMinX, _scrollMinY, maxTimeSecs, true);
        }
    }

    void ScrollToContentEnd(int lastIndex, float maxTimeSecs)
    {
        ScrollToIndex(lastIndex, maxTimeSecs > 0, RelativePositionType.End);

        if (OrderedScrollToIndex.IsSet)
            OrderedScrollToIndex.ToContentEnd = true;
    }

    /// <summary>
    /// Scrolls to estimated bottom position for virtualized lists with unmeasured items
    /// </summary>
    private void ScrollToEstimatedBottom(float maxTimeSecs)
    {
        if (!(Content is SkiaLayout layout) || !layout.IsTemplated)
            return;

        var estimatedSize = layout.GetEstimatedContentSize(RenderingScale);

        Debug.WriteLine(
            $"[ScrollToEstimatedBottom] Current content size: {ContentSize.Pixels.Width}x{ContentSize.Pixels.Height}, estimated: {estimatedSize.Pixels.Width}x{estimatedSize.Pixels.Height}");

        if (Orientation == ScrollOrientation.Vertical)
        {
            // Calculate estimated bottom position
            var estimatedContentHeight = estimatedSize.Pixels.Height;
            var viewportHeight = Viewport.Pixels.Height;
            var estimatedScrollY = -(estimatedContentHeight - viewportHeight);

            // Clamp to reasonable bounds
            var minScrollY = Math.Min(0, estimatedScrollY);

            Debug.WriteLine(
                $"[ScrollToEstimatedBottom] Scrolling to estimated Y: {minScrollY} (content: {estimatedContentHeight}, viewport: {viewportHeight})");

            ScrollTo(InternalViewportOffset.Units.X, minScrollY, maxTimeSecs, true);
        }
        else if (Orientation == ScrollOrientation.Horizontal)
        {
            // Calculate estimated right position
            var estimatedContentWidth = estimatedSize.Pixels.Width;
            var viewportWidth = Viewport.Pixels.Width;
            var estimatedScrollX = -(estimatedContentWidth - viewportWidth);

            // Clamp to reasonable bounds
            var minScrollX = Math.Min(0, estimatedScrollX);

            Debug.WriteLine(
                $"[ScrollToEstimatedBottom] Scrolling to estimated X: {minScrollX} (content: {estimatedContentWidth}, viewport: {viewportWidth})");

            ScrollTo(minScrollX, InternalViewportOffset.Units.Y, maxTimeSecs, true);
        }
    }

    private bool _Snapped;

    public bool Snapped
    {
        get { return _Snapped; }
        set
        {
            if (_Snapped != value)
            {
                _Snapped = value;
                OnPropertyChanged();
            }
        }
    }

    private bool _IsSnapping;

    public bool IsSnapping
    {
        get { return _IsSnapping; }
        set
        {
            if (_IsSnapping != value)
            {
                _IsSnapping = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsAnimating { get; set; }
    public bool IsBouncing { get; set; }

    Vector2 _axis;
    double? _changeSpeed = null;
}
