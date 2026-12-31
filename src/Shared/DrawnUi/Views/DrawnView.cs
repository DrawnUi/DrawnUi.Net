using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using DrawnUi.Infrastructure.Enums;

namespace DrawnUi.Views
{
    public partial class DrawnView : IDrawnBase, IAnimatorsManager, IDisposeManager
    {
        public void DumpLayersTree(VisualLayer node, string prefix = "", bool isLast = true, int level = 0)
        {
            if (node == null)
            {
                Super.Log("[DumpTree] root node is NULL");
                return;
            }

            string indent = new string(' ', level * 4);

            // Box drawing characters for tree structure
            string connector = isLast ? "└─ " : "├─ ";
            string childPrefix = isLast ? "   " : "│  ";

            // Print the current node with appropriate prefix
            var line =
                $"{indent}{prefix}{connector}{node.Control.GetType()} at {node.HitBoxWithTransforms.Pixels.Location} ({node.Children.Count})";

            if (!string.IsNullOrEmpty(node.Control.Tag))
            {
                line += $" \"{node.Control.Tag}\"";
            }

            if (node.Cached != SkiaCacheType.None)
            {
                line += $" [{node.Cached}]";
            }

            if (node.IsFrozen)
            {
                line += $" [Inside cache]";
            }


            Super.Log(line);

            // Process children
            for (int i = 0; i < node.Children.Count; i++)
            {
                bool childIsLast = (i == node.Children.Count - 1);
                DumpLayersTree(node.Children[i], prefix + childPrefix, childIsLast, level);
            }
        }


        public class DiagnosticData
        {
            public int LayersSaved { get; set; }
        }

        public DiagnosticData Diagnostics = new();

        public new virtual void Update()
        {
            if (!Super.EnableRendering || IsDisposing || IsDisposed || UpdateLocks > 0)
            {
                return;
            }

#if ONPLATFORM
            UpdatePlatform();
#elif DRAWNUI_NET
            // skipped only for updates the draw raises itself: another thread (a background bake publishing its
            // pixels) may have changed what this frame already painted, so it gets the next frame
            if (!IsDrawingOnCurrentThread)
                UpdatePlatform();
#endif
        }

        /// <summary>
        /// Asks for one more frame, also from inside a draw. There <see cref="Update"/> is skipped on the desktop heads
        /// (WPF, OpenTK, Wasm: honouring every update a control raises while painting would redraw continuously), so the
        /// request is kept the way animators keep theirs: the frame ends dirty and the next one is scheduled. For controls
        /// that wait on something only a later frame brings (a ScrollToIndex held until its target is measured).
        /// </summary>
        public void RequestNextFrame()
        {
            if (IsRendering)
                IsDirty = true;
            else
                Update();
        }

        public bool IsUsingHardwareAcceleration
        {
            get
            {
                if (!Super.CanUseHardwareAcceleration)
                    return false;

                return RenderingMode != RenderingModeType.Default;
            }
        }

        public bool NeedRedraw { get; set; }

        public bool IsDirty
        {
            get { return _isDirty; }
            set
            {
                if (_isDirty != value)
                {
                    if (!value && UpdateMode == UpdateModeType.Constant)
                    {
                        value = true;
                    }

                    _isDirty = value;
                    OnPropertyChanged();
                }
            }
        }

        bool _isDirty;

        public virtual bool IsVisibleInViewTree()
        {
            return IsVisible; //this is used by animators, do not make this heavier!
        }

        public void TakeScreenShot(Action<SKImage> callback)
        {
            CallbackScreenshot = callback;
            Update();
        }

        public virtual void InvalidateByChild(SkiaControl child)
        {
            Invalidate();
        }

        public virtual void UpdateByChild(SkiaControl child)
        {
            Update();
        }

        /// <summary>
        /// For virtualization. For this method to be conditional we introduced the `pixelsDestination`
        /// parameter so that the Parent could return different visible areas upon context.
        /// Normally pass your current destination you are drawing into as this parameter. 
        /// </summary>
        /// <param name="pixelsDestination"></param>
        /// <param name="inflateByPixels"></param>
        /// <returns></returns>
        public virtual ScaledRect GetOnScreenVisibleArea(DrawingContext context, Vector2 inflateByPixels = default)
        {
            var bounds = new SKRect(context.Destination.Left - inflateByPixels.X,
                context.Destination.Top - inflateByPixels.Y,
                (int)(context.Destination.Right + inflateByPixels.X),
                (int)(context.Destination.Bottom + inflateByPixels.Y));

            return ScaledRect.FromPixels(bounds, (float)RenderingScale);
        }


        public event EventHandler<bool> HandlerWasSet;

        protected virtual void TakeScreenShotInternal(SKSurface surface)
        {
            if (surface != null)
            {
                //Console.WriteLine($"[DrawnView] TakeScreenShotInternal ------------------------- START");
                surface.Canvas.Flush();
                CallbackScreenshot?.Invoke(surface.Snapshot());
                //Console.WriteLine($"[DrawnView] TakeScreenShotInternal ------------------------- END");
            }

            CallbackScreenshot = null;
        }

        /// <summary>
        /// Postpone the action to be executed before the next frame being drawn. Exception-safe.
        /// </summary>
        /// <param name="action"></param>
        public void PostponeExecutionBeforeDraw(Action action, long key)
        {
            ExecuteBeforeDraw.Enqueue(key, action);
        }

        /// <summary>
        /// A long press or context menu leaves the gesture with its owner when the owner already takes the moves, or when
        /// the one that took the notice is a parent of the owner: a page root that blocks gestures below it, a row around
        /// its grip. The parent gets that event only, the moves that follow still go to the control that took the press.
        /// </summary>
        protected static bool KeepsGestureOwner(ISkiaGestureListener owner, bool ownerPans, ISkiaGestureListener consumed,
            AppoMobi.Gestures.TouchActionResult type)
        {
            if (owner == null || type is not (AppoMobi.Gestures.TouchActionResult.LongPressing
                    or AppoMobi.Gestures.TouchActionResult.ContextMenu))
                return false;

            if (ownerPans)
                return true;

            for (var parent = (owner as SkiaControl)?.Parent; parent != null; parent = (parent as SkiaControl)?.Parent)
            {
                if (ReferenceEquals(parent, consumed))
                    return true;
            }

            return false;
        }

        bool _pressMenuRaised, _pressMenuHandled, _pressLongPressed, _menuIncoming;

        static bool IsTouch(AppoMobi.Gestures.TouchActionEventArgs args) =>
            args.Pointer is { DeviceType: AppoMobi.Gestures.PointerDeviceType.Touch or AppoMobi.Gestures.PointerDeviceType.Pen };

        /// <summary>
        /// Heads that process a gesture at once (web, desktop): a touch long press opens one context menu, whether the
        /// browser raised one for it (Android Chrome, about 0.5 s into the press) or not (iOS Safari). Call before
        /// processing; true = skip this gesture. A browser menu that comes before the long press runs the long press
        /// first through <paramref name="raiseLongPress"/> (the word under the finger is selected before the menu), and
        /// the later long press of the same press is skipped; a repeated menu for the same press is skipped with the
        /// first one's answer in args.Handled (drawnui-cross 6cb).
        /// </summary>
        protected bool SkipRepeatedTouchContextMenu(AppoMobi.Gestures.TouchActionResult action, AppoMobi.Gestures.TouchActionEventArgs args,
            Action<AppoMobi.Gestures.TouchActionEventArgs> raiseLongPress)
        {
            switch (action)
            {
                case AppoMobi.Gestures.TouchActionResult.Down:
                    _pressMenuRaised = false;
                    _pressLongPressed = false;
                    return false;

                case AppoMobi.Gestures.TouchActionResult.LongPressing when IsTouch(args):
                    if (_pressLongPressed)
                        return true; // already run for the browser's earlier menu
                    _pressLongPressed = true;
                    return false;

                case AppoMobi.Gestures.TouchActionResult.ContextMenu:
                    if (_pressMenuRaised)
                    {
                        args.Handled = _pressMenuHandled;
                        return true;
                    }
                    if (IsTouch(args) && !_pressLongPressed)
                    {
                        _menuIncoming = true;
                        try
                        {
                            raiseLongPress(new AppoMobi.Gestures.TouchActionEventArgs(args.Id, AppoMobi.Gestures.TouchActionType.Pressed,
                                args.Location, null, (float)RenderingScale)
                            {
                                IsInsideView = true,
                                StartingLocation = args.StartingLocation,
                                NumberOfTouches = 1,
                                Distance = new AppoMobi.Gestures.TouchActionEventArgs.DistanceInfo(),
                                Pointer = new AppoMobi.Gestures.PointerData { DeviceType = args.Pointer.DeviceType },
                            });
                        }
                        finally
                        {
                            _menuIncoming = false;
                            _pressLongPressed = true;
                        }
                    }
                    return false;
            }
            return false;
        }

        /// <summary>
        /// Call after processing a gesture on a head that processes at once: notes a touch context menu (and steps the
        /// drawn Copy button aside when the app took it); after a touch long press with no context menu yet, raises it
        /// through <paramref name="raise"/> (drawnui-cross 6cb).
        /// </summary>
        protected void AfterTouchGesture(AppoMobi.Gestures.TouchActionResult action, AppoMobi.Gestures.TouchActionEventArgs args,
            Action<AppoMobi.Gestures.TouchActionEventArgs> raise)
        {
            if (!IsTouch(args))
                return;
            if (action == AppoMobi.Gestures.TouchActionResult.ContextMenu)
            {
                _pressMenuRaised = true;
                _pressMenuHandled = args.Handled;
                if (args.Handled && FocusedChild is SkiaLabel label)
                    label.HideCopyButton();
            }
            else if (action == AppoMobi.Gestures.TouchActionResult.LongPressing && !_pressMenuRaised && !_menuIncoming)
            {
                raise(TouchContextMenuArgs(args));
            }
        }

        /// <summary>
        /// The context-menu event a touch long press raises, at the press, carrying its pointer kind (Source = Touch).
        /// </summary>
        protected AppoMobi.Gestures.TouchActionEventArgs TouchContextMenuArgs(AppoMobi.Gestures.TouchActionEventArgs longPress)
        {
            return new AppoMobi.Gestures.TouchActionEventArgs(longPress.Id, AppoMobi.Gestures.TouchActionType.ContextMenu,
                longPress.Location, null, (float)RenderingScale)
            {
                IsInsideView = true,
                StartingLocation = longPress.StartingLocation,
                Distance = new AppoMobi.Gestures.TouchActionEventArgs.DistanceInfo(),
                Pointer = new AppoMobi.Gestures.PointerData { DeviceType = longPress.Pointer?.DeviceType ?? AppoMobi.Gestures.PointerDeviceType.Touch },
            };
        }

        /// <summary>
        /// Call after queueing a touch context menu (a long press): when the app's handler took it, the drawn Copy button
        /// of a touch text selection steps aside for the app's own menu; the selection stays (drawnui-cross 6cb).
        /// </summary>
        protected void AfterTouchContextMenu(AppoMobi.Gestures.TouchActionEventArgs menuArgs)
        {
            PostponeExecutionBeforeDraw(() =>
            {
                if (menuArgs.Handled && FocusedChild is SkiaLabel label)
                    label.HideCopyButton();
            }, LongKeyGenerator.Next());
        }

        /// <summary>
        ///Postpone the action to be executed after the current frame is drawn. Exception-safe.
        /// </summary>
        /// <param name="action"></param>
        public void PostponeExecutionAfterDraw(Action action)
        {
            ExecuteAfterDraw.Enqueue(action);
        }

        public KeyedActionQueue<long> ExecuteBeforeDraw { get; } = new(1024);
        public Queue<Action> ExecuteAfterDraw { get; } = new(1024);
        protected Action<SKImage> CallbackScreenshot;
        //protected Dictionary<SkiaControl, VisualTreeChain> RenderingTrees = new(128);

        /// <summary>
        /// For native controls over Canvas to be notified after every of their position
        /// </summary>
        public Dictionary<SkiaControl, bool> RenderingSubscribers = new(128);

        /// <summary>
        /// SetVisualTransform will be called after every frame
        /// </summary>
        /// <param name="control"></param>
        public void SubscribeToRenderingFinished(SkiaControl control)
        {
            RenderingSubscribers.TryAdd(control, true);
        }

        public void UsubscribeFromRenderingFinished(SkiaControl control)
        {
            RenderingSubscribers.Remove(control, out _);
        }

        public void RegisterGestureListener(ISkiaGestureListener gestureListener)
        {
            if (gestureListener == null)
                return;

            gestureListener.GestureListenerRegistrationTime = DateTime.UtcNow;
            GestureListeners.Add(gestureListener);
        }

        public void UnregisterGestureListener(ISkiaGestureListener gestureListener)
        {
            if (gestureListener == null)
                return;

            gestureListener.GestureListenerRegistrationTime = null;
            GestureListeners.Remove(gestureListener);
            OnGestureListenerUnregistered(gestureListener);
        }

        /// <summary>
        /// A control left the canvas (removed or disposed): the canvas drops every reference its gesture dispatch
        /// still holds to it, so a control that took the last input does not keep its tree alive.
        /// </summary>
        protected virtual void OnGestureListenerUnregistered(ISkiaGestureListener gestureListener)
        {
        }

        protected object LockIterateListeners = new();

        /// <summary>
        /// Children we should check for touch hits
        /// </summary>
        public SortedGestureListeners GestureListeners { get; } = new();

        //public SortedSet<ISkiaGestureListener> GestureListeners { get; } = new(new DescendingZIndexGestureListenerComparer());

        public SKRect DrawingRect
        {
            get { return new SKRect(0, 0, (float)(Width * RenderingScale), (float)(Height * RenderingScale)); }
        }

        public void AddAnimator(ISkiaAnimator animator)
        {
            //lock (LockAnimatingControls)
            {
                animator.IsDeactivated = false;
                // Seed from the WHOLE view-tree visibility, not just the direct parent's IsVisible:
                // an animator started on a visible control that sits under an invisible ancestor
                // (collapsed tab, hidden page section, offscreen subtree) would otherwise register as
                // playable and tick every frame — forcing non-stop canvas repaints for content nobody
                // can see. IsVisibleInViewTree() walks the parent chain; called only here at
                // registration, never per frame.
                animator.IsHiddenInViewTree =
                    animator.Parent != null && !animator.Parent.IsVisibleInViewTree();

                AnimatingControls.TryAdd(animator.Uid, animator);
            }

            // also when started from inside a draw (a ScrollTo issued by a held ScrollToIndex): its first tick needs a frame
            RequestNextFrame();
        }

        public void RemoveAnimator(Guid uid)
        {
            //lock (LockAnimatingControls)
            {
                if (AnimatingControls.TryGetValue(uid, out var animator))
                {
                    animator.IsDeactivated = true;
                }
            }
        }

        /// <summary>
        /// Called by a control that whats to be constantly animated or doesn't anymore,
        /// so we know whether we should refresh canvas non-stop 
        /// </summary>
        /// <param name="uid"></param>
        /// <param name="animating"></param>
        public bool RegisterAnimator(ISkiaAnimator animator)
        {
            AddAnimator(animator);

            return true;
        }

        public void UnregisterAnimator(Guid uid)
        {
            RemoveAnimator(uid);
        }

        public virtual IEnumerable<ISkiaAnimator> UnregisterAllAnimatorsByType(Type type)
        {
            //lock (LockAnimatingControls)
            {
                var ret = AnimatingControls.Where(x => x.Value.GetType() == type).Select(s => s.Value).ToArray();
                foreach (var animator in ret)
                {
                    try
                    {
                        animator.IsDeactivated = true;
                    }
                    catch (Exception e)
                    {
                        Super.Log(e);
                    }
                }

                return ret;
            }
        }

        public virtual IEnumerable<ISkiaAnimator> UnregisterAllAnimatorsByParent(SkiaControl parent)
        {
            //lock (LockAnimatingControls)
            {
                var ret = AnimatingControls.Values.Where(x => x.Parent == parent).ToArray();
                foreach (var animator in ret)
                {
                    try
                    {
                        animator.IsDeactivated = true;
                    }
                    catch (Exception e)
                    {
                        Super.Log(e);
                    }
                }

                return ret;
            }
        }

        /// <summary>
        /// Tells the running animators of a control whether it is visible.
        /// </summary>
        /// <param name="parent">The control that owns the animators.</param>
        /// <param name="state">True when it is visible.</param>
        /// <returns>The animators of that control.</returns>
        public virtual IEnumerable<ISkiaAnimator> SetViewTreeVisibilityByParent(SkiaControl parent, bool state)
        {
            //lock (LockAnimatingControls)
            {
                var ret = AnimatingControls.Values.Where(x => x.Parent == parent).ToArray();
                foreach (var animator in ret)
                {
                    try
                    {
                        animator.IsHiddenInViewTree = !state;
                    }
                    catch (Exception e)
                    {
                        Super.Log(e);
                    }
                }

                return ret;
            }
        }

        public virtual IEnumerable<ISkiaAnimator> SetPauseStateOfAllAnimatorsByParent(SkiaControl parent, bool state)
        {
            //lock (LockAnimatingControls)
            {
                var ret = AnimatingControls.Values.Where(x => x.Parent == parent).ToArray();
                foreach (var animator in ret)
                {
                    try
                    {
                        if (state)
                            animator.Pause();
                        else
                            animator.Resume();
                    }
                    catch (Exception e)
                    {
                        Super.Log(e);
                    }
                }

                return ret;
            }
        }

        public int ExecutePostAnimators(DrawingContext context)
        {
            var executed = 0;

            try
            {
                if (PostAnimators.Count == 0 || IsDisposing || IsDisposed)
                    return executed;

                foreach (var skiaAnimation in PostAnimators)
                {
                    if (skiaAnimation.IsRunning && !skiaAnimation.IsPaused)
                    {
                        executed++;
                        var finished = skiaAnimation.TickFrame(context.Context.FrameTimeNanos);
                        if (skiaAnimation is ICanRenderOnCanvas renderer)
                        {
                            var renderedrawn = renderer.Render(context, this);
                        }

                        if (finished)
                        {
                            skiaAnimation.Stop();
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Super.Log(e);
            }

            return executed;
        }

        //protected object LockAnimatingControls = new();

        /// <summary>
        /// Executed after the rendering
        /// </summary>
        public List<IOverlayEffect> PostAnimators { get; } = new(128);

        #region Pointer over

        private HashSet<SkiaControl> _pointerOver = new();
        private HashSet<SkiaControl> _pointerOverNext = new();

        /// <summary>
        /// A control that opted in (<see cref="SkiaControl.CheckPointerOver"/>) was reached by the pointer event being
        /// processed. Unlike hover, any number of controls can be under the pointer at once: a scroll and the button inside it.
        /// </summary>
        public void ReportPointerOver(SkiaControl control) => _pointerOverNext.Add(control);

        /// <summary>
        /// Call after a hover pointer event went through the tree: controls it no longer reached get
        /// <see cref="SkiaControl.IsPointerOver"/> false, the ones it reached for the first time true.
        /// </summary>
        public void CommitPointerOver()
        {
            if (_pointerOver.Count == 0 && _pointerOverNext.Count == 0)
                return;

            foreach (var control in _pointerOver)
            {
                if (!_pointerOverNext.Contains(control))
                    control.SetPointerOver(false);
            }

            foreach (var control in _pointerOverNext)
            {
                if (!_pointerOver.Contains(control))
                    control.SetPointerOver(true);
            }

            (_pointerOver, _pointerOverNext) = (_pointerOverNext, _pointerOver);
            _pointerOverNext.Clear();
        }

        /// <summary>The pointer left the canvas: nothing is under it anymore.</summary>
        public void ClearPointerOver()
        {
            _pointerOverNext.Clear();
            CommitPointerOver();
        }

        #endregion

        #region Hover

        private HashSet<SkiaControl> _hovered = new();
        private HashSet<SkiaControl> _hoveredNext = new();
        private readonly HashSet<SkiaControl> _hoverPausedBy = new();
        private readonly object _lockHover = new();
        private SkiaGesturesParameters _hoverPointer;
        private SkiaControl _hoverInnermost, _hoverInnermostNext;
        private bool _hoverCheckQueued;

        /// <summary>Key of the queued hover check: one per frame however many times it is asked for.</summary>
        private static readonly long HoverCheckKey = LongKeyGenerator.EncodeSemantic("HOVERCHK");

        /// <summary>
        /// The controls that take hover and are under the mouse now (<see cref="SkiaControl.ReceivesHover"/>, or a
        /// control calling <see cref="SkiaControl.CheckHovered"/>): a card and the button inside it alike, as CSS :hover.
        /// Touch never hovers.
        /// </summary>
        public IReadOnlyCollection<SkiaControl> HoveredControls
        {
            get
            {
                lock (_lockHover)
                    return _hovered.ToArray();
            }
        }

        /// <summary>
        /// The innermost hovered control of the last pointer pass (the last one that reported itself). Setting it
        /// makes that control the only hovered one; null clears the hover. Kept for code written when hover went to
        /// one control at a time; <see cref="HoveredControls"/> lists them all.
        /// </summary>
        public SkiaControl HasHover
        {
            get => _hoverInnermost;
            set
            {
                HoverChanges changes;
                lock (_lockHover)
                {
                    _hoveredNext.Clear();
                    if (value != null)
                        _hoveredNext.Add(value);
                    _hoverInnermostNext = value;
                    changes = ApplyHover();
                }
                changes.Notify(this);
            }
        }

        /// <summary>
        /// A control reached by the pointer pass being processed takes hover; called by
        /// <see cref="SkiaControl.CheckHovered"/>. Takes effect when the head commits the pass (<see cref="CommitHover"/>).
        /// </summary>
        public void ReportHover(SkiaControl control)
        {
            lock (_lockHover)
            {
                _hoveredNext.Add(control);
                _hoverInnermostNext = control;
            }
        }

        /// <summary>
        /// Heads call it after a mouse (hover) pass went through the tree: the controls that reported themselves are
        /// hovered, the others stop being hovered. While content animates under the pointer (<see cref="PauseHover"/>)
        /// nothing changes: no hover changes, no redraws; one check follows when it stops.
        /// </summary>
        public void CommitHover(SkiaGesturesParameters pointer)
        {
            HoverChanges changes;
            bool tooltipChanged;
            lock (_lockHover)
            {
                _hoverPointer = pointer;
                if (HoverIsPaused())
                {
                    _hoveredNext.Clear();
                    _hoverInnermostNext = null;
                    _tooltipReporters.Clear();
                    return;
                }

                changes = ApplyHover();
                tooltipChanged = CommitTooltipLocked(pointer);
            }
            changes.Notify(this);
            if (tooltipChanged)
                Update();
        }

        /// <summary>The pointer left the canvas: hover ends at once, also while content animates.</summary>
        public void ClearHover()
        {
            HoverChanges changes;
            lock (_lockHover)
            {
                _hoverPointer = null;
                _hoveredNext.Clear();
                _hoverInnermostNext = null;
                changes = ApplyHover();
                ResetTooltipLocked();
            }
            changes.Notify(this);
        }

        /// <summary>
        /// Content starts moving under the pointer (a scroll glide or fling, a carousel slide, a drawer move): hover is
        /// not tracked until every owner called <see cref="ResumeHover"/>. What was hovered stays as it is meanwhile.
        /// </summary>
        public void PauseHover(SkiaControl owner)
        {
            lock (_lockHover)
            {
                _hoverPausedBy.Add(owner);
                ResetTooltipLocked(); // content moves under the pointer: the tooltip closes
            }
        }

        /// <summary>The content of <paramref name="owner"/> stopped moving: when nothing else moves, one hover check at the last pointer position.</summary>
        public void ResumeHover(SkiaControl owner)
        {
            bool resumed;
            lock (_lockHover)
                resumed = _hoverPausedBy.Remove(owner) && !HoverIsPaused();
            if (resumed)
                RequestHoverCheck();
        }

        /// <summary>
        /// Something under a still pointer may have changed (a recycled cell got another item, the hovered control was
        /// hidden or detached, a popup opened): the pointer pass runs again at the last pointer position before the next
        /// frame. At most once per frame, never while content animates, nothing when the pointer is not over the canvas.
        /// </summary>
        public void RequestHoverCheck()
        {
            lock (_lockHover)
            {
                if (_hoverPointer == null || _hoverCheckQueued || HoverIsPaused())
                    return;
                _hoverCheckQueued = true;
            }

            PostponeExecutionBeforeDraw(CheckHoverNow, HoverCheckKey);
            Update();
        }

        /// <summary><paramref name="control"/> is going away: it leaves the hovered controls and the pause owners, without callbacks.</summary>
        public void ForgetHover(SkiaControl control)
        {
            lock (_lockHover)
            {
                _hovered.Remove(control);
                _hoveredNext.Remove(control);
                _hoverPausedBy.Remove(control);
                if (_hoverInnermost == control)
                    _hoverInnermost = null;
                if (_hoverInnermostNext == control)
                    _hoverInnermostNext = null;
                _tooltipReporters.Remove(control);
                if (_tooltipOwner == control)
                    ResetTooltipLocked();
            }
        }

        /// <summary>True when something is hovered now.</summary>
        public bool HasHoveredControls
        {
            get
            {
                lock (_lockHover)
                    return _hovered.Count > 0;
            }
        }

        void CheckHoverNow()
        {
            SkiaGesturesParameters pointer;
            lock (_lockHover)
            {
                _hoverCheckQueued = false;
                pointer = _hoverPointer;
                if (pointer == null || HoverIsPaused())
                    return;
            }

            OnHoverCheck(pointer);
        }

        /// <summary>
        /// Runs the pointer pass again at <paramref name="pointer"/>, the last mouse position over the canvas. Each head
        /// sends it through the same path as a real mouse move; the base does nothing.
        /// </summary>
        protected virtual void OnHoverCheck(SkiaGesturesParameters pointer)
        {
        }

        bool HoverIsPaused()
        {
            if (_hoverPausedBy.Count == 0)
                return false;
            // an owner that went away while its content moved never resumes: it must not stop hover forever
            _hoverPausedBy.RemoveWhere(c => c.IsDisposed || c.IsDisposing || c.Superview != this);
            return _hoverPausedBy.Count > 0;
        }

        /// <summary>The controls that left and entered hover in one commit; told after the lock is released (their callbacks may take other locks).</summary>
        readonly struct HoverChanges
        {
            readonly SkiaControl[] _left, _entered;

            public HoverChanges(SkiaControl[] left, SkiaControl[] entered)
            {
                _left = left;
                _entered = entered;
            }

            public void Notify(DrawnView view)
            {
                if (_left == null)
                    return;
                foreach (var control in _left)
                    SetHovered(control, false);
                foreach (var control in _entered)
                    SetHovered(control, true);
                view.OnPropertyChanged(nameof(HasHover));
            }

            static void SetHovered(SkiaControl control, bool state)
            {
                if (control.IsDisposed || control.IsDisposing)
                    return;
                control.IsHovered = control.OnHover(state);
            }
        }

        /// <summary>Makes the reported set the hovered one; nothing is allocated when it did not change (the usual mouse move).</summary>
        HoverChanges ApplyHover()
        {
            _hoverInnermost = _hoverInnermostNext;
            _hoverInnermostNext = null;

            if (_hovered.SetEquals(_hoveredNext))
            {
                _hoveredNext.Clear();
                return default;
            }

            var left = _hovered.Where(c => !_hoveredNext.Contains(c)).ToArray();
            var entered = _hoveredNext.Where(c => !_hovered.Contains(c)).ToArray();
            (_hovered, _hoveredNext) = (_hoveredNext, _hovered);
            _hoveredNext.Clear();
            return new HoverChanges(left, entered);
        }

        #endregion

        private ISkiaAccessibilityNode _keyboardFocusNode;
        private SKPaint _keyboardFocusPaint;

        /// <summary>
        /// Moves the keyboard and screen-reader focus to <paramref name="control"/> at the end of the next frame, for app
        /// code such as a custom menu that moves its highlight. A control not drawn yet gets it once it is, within 3
        /// seconds. The focus ring keeps its state: it shows only if the keyboard is in use. A text field is reached, not
        /// opened for typing: set its <c>IsFocused</c> for that.
        /// </summary>
        public void SetAccessibilityFocus(SkiaControl control) => AccessibilityManager.RequestAccessibilityFocus(control);

        /// <summary>
        /// For the shells: the keyboard is in <paramref name="page"/>, which is about to close (its Back button, or a key
        /// that closes it), so the control the page was opened from gets it back.
        /// </summary>
        internal bool HasKeyboardIn(SkiaControl page)
        {
            if (KeyboardFocusNode is not SkiaControl focused)
                return KeyboardManager.IsDispatchingKeyDown;

            IDrawnBase current = focused;
            while (current is SkiaControl control)
            {
                if (ReferenceEquals(control, page))
                    return true;
                current = control.Parent;
            }

            return false;
        }

        /// <summary>
        /// Accessibility node that keyboard navigation (Tab) moved to, set by the head (MAUI Windows, WPF, Blazor).
        /// The canvas outlines it on top of every frame, following it while it scrolls (heads with their own outline
        /// override <see cref="DrawKeyboardFocus"/>), and every <see cref="SkiaScroll"/> around it keeps its scroll bars
        /// visible. Null hides both. Pointer input clears it, keyboard focus itself stays with the accessibility layer.
        /// </summary>
        public ISkiaAccessibilityNode KeyboardFocusNode
        {
            get => _keyboardFocusNode;
            set
            {
                if (ReferenceEquals(_keyboardFocusNode, value))
                    return;

                var previous = _keyboardFocusNode;
                _keyboardFocusNode = value;
                if (value != null)
                    AccessibilityManager.NoteFocus(value); // the next Tab into its group lands here
                SetKeyboardFocusInScrolls(previous, false);
                SetKeyboardFocusInScrolls(value, true);
                Update();
            }
        }

        /// <summary>
        /// Keyboard navigation for a head with no accessibility layer of its own (MAUI Mac Catalyst), with the rules of
        /// the MAUI Windows and WPF layers: Tab / Shift+Tab walk the Tab stops (<see cref="SkiaAccessibilityManager.NextTabStop"/>)
        /// from the node in focus (the keyboard's, else the last one tapped), Enter / Space activate it, Escape leaves the
        /// drawn nodes, arrows / Home / End / PageUp / PageDown go to the node, else to its group. True when the key was used;
        /// the KeyDown raised next for it then reports <see cref="KeyboardManager.IsKeyHandled"/>.
        /// </summary>
        public bool HandleKeyboardNavigation(InputKey key, bool shift)
        {
            var used = NavigateWithKey(key, shift);
            if (used)
                KeyboardManager.MarkKeyHandled(key);
            return used;
        }

        private bool NavigateWithKey(InputKey key, bool shift)
        {
            // drawn focus and keyboard focus are one: an editor that has the caret (a click focused it) is where Tab
            // moves on from
            var current = FocusedChild is SkiaEditor { IsFocused: true } editing
                ? editing
                : KeyboardFocusNode ?? AccessibilityManager.FocusedNode;
            if (AccessibilityManager.IsOutsideModal(current))
                current = null; // a control behind a dialog (tapped before it opened): navigation starts in the dialog

            // the focused list item was scrolled away: the keys go on from it
            if (current == null && AccessibilityManager.MoveFromLostRow(key))
                return true;

            // nothing in focus yet: an arrow starts keyboard navigation as Tab does, when the app asked for it
            if (current == null && ArrowStartsNavigation(key) is { } forward)
            {
                key = InputKey.Tab;
                shift = !forward;
            }

            if (key == InputKey.Tab)
            {
                AccessibilityManager.RefreshIfStale(RenderingScale);
                var next = AccessibilityManager.NextTabStop(current, !shift);
                // into or along a list whose cells are made on demand: its next item may have no cell yet
                if (AccessibilityManager.TabThroughList(current, next, !shift))
                {
                    current?.OnAccessibilityFocused(false);
                    return true;
                }
                if (!ReferenceEquals(current, next))
                {
                    current?.OnAccessibilityFocused(false);
                    next?.OnAccessibilityFocused(true);
                }
                if (next is SkiaControl control)
                    SkiaScroll.EnsureVisible(control);
                KeyboardFocusNode = next;
                AccessibilityManager.NotifyFocused(next);
                return true;
            }

            if (current == null)
                return false; // no drawn node in focus: the key is not ours (the app still gets it from KeyboardManager)

            switch (key)
            {
                case InputKey.Enter:
                case InputKey.Space:
                    SkiaAccessibilityManager.Activate(current);
                    return true;

                case InputKey.Escape:
                    current.OnAccessibilityFocused(false);
                    KeyboardFocusNode = null;
                    AccessibilityManager.NotifyFocused(null);
                    return true;
            }

            if (!SkiaAccessibilityManager.Key(current, key))
                return false;

            KeyboardFocusNode ??= current; // the keyboard is in use: the ring shows
            return true;
        }

        /// <summary>
        /// While nothing has keyboard focus, the arrow keys start keyboard navigation as the first Tab does: Down and
        /// Right go to the first Tab stop, Up and Left to the last, and the key is used for that. Once a control has
        /// focus, the arrows work as usual (inside a list or a menu). Off by default, since games use the arrows as
        /// their own keys while nothing is focused: an app turns it on for its menu screens and off while playing.
        /// </summary>
        public bool ArrowsStartKeyboardNavigation { get; set; }

        /// <summary>
        /// With <see cref="ArrowsStartKeyboardNavigation"/> on, the direction an arrow key starts navigation in: true
        /// forward (Down, Right), false backward (Up, Left); null for other keys or when it is off. The heads call it
        /// when no drawn node has keyboard focus.
        /// </summary>
        /// <summary>
        /// No drawn control has keyboard focus that navigation can use: none at all, or only one behind a modal overlay
        /// that is shown. Then Tab, or an arrow with <see cref="ArrowsStartKeyboardNavigation"/>, starts navigation.
        /// </summary>
        public bool HasNoKeyboardFocus
        {
            get
            {
                var focus = KeyboardFocusNode ?? AccessibilityManager.FocusedNode;
                return focus == null || AccessibilityManager.IsOutsideModal(focus);
            }
        }

        public bool? ArrowStartsNavigation(InputKey key) => !ArrowsStartKeyboardNavigation ? null : key switch
        {
            InputKey.ArrowDown or InputKey.ArrowRight => true,
            InputKey.ArrowUp or InputKey.ArrowLeft => false,
            _ => null,
        };

        private static void SetKeyboardFocusInScrolls(ISkiaAccessibilityNode node, bool inside)
        {
            var parent = (node as SkiaControl)?.Parent;
            while (parent is SkiaControl control)
            {
                if (control is SkiaScroll scroll)
                    scroll.SetKeyboardFocusInside(inside);
                parent = control.Parent;
            }
        }

        /// <summary>Color of the keyboard focus ring, see <see cref="KeyboardFocusNode"/>. Same blue as the WPF head.</summary>
        public static SKColor KeyboardFocusColor = SKColor.Parse("#6EA8FE");

        /// <summary>
        /// The <c>Wheel.Delta</c> one mouse-wheel notch produces on this head. A scroll moves by the event's share of a
        /// notch, so a precision touchpad or a free-spinning wheel, which send many small events, scroll as far as the
        /// fingers moved. Set by the head: MAUI Windows 0.3, MAUI Mac Catalyst 1 (trackpad scrolls are converted to
        /// notches of 100 points), the WPF / OpenTK desktop path 120, the browser heads 100 (CSS pixels). 0 when the
        /// units are not known: every event then scrolls one line.
        /// </summary>
        public float WheelDeltaPerNotch { get; set; } =
#if WINDOWS
            120f / 400f; // MAUI Windows: the gestures layer divides MouseWheelDelta (120 a notch) by 400
#elif MACCATALYST
            1f; // Canvas.OnGestureEvent turns trackpad scrolls into notches
#else
            0f;
#endif

        /// <summary>
        /// Draws the keyboard focus ring around <see cref="KeyboardFocusNode"/> at its visible position (caches and
        /// scroll offsets included): 2pt stroke, 2pt outside the control, 6pt corners, like the WPF head.
        /// </summary>
        protected virtual void DrawKeyboardFocus(DrawingContext context)
        {
            var node = _keyboardFocusNode; // set from the UI thread
            if (node == null || !node.AccessibilityCanInteract) // no ring on a control the pointer cannot use right now
                return;
            // a menu line or a menu bar title shows the keyboard's place with its own selected look, as desktop menus do
            if (node.AccessibilityRole is { } role && role.StartsWith(DrawnUi.Models.Aria.RoleMenuItem, StringComparison.Ordinal))
                return;

            var rect = node.GetAccessibilityPixelRect(); // empty when not on screen
            if (rect.IsEmpty)
                return;

            var scale = context.Scale;
            rect.Inflate(2 * scale, 2 * scale);

            _keyboardFocusPaint ??= new SKPaint { Style = SKPaintStyle.Stroke, IsAntialias = true };
            _keyboardFocusPaint.Color = KeyboardFocusColor;
            _keyboardFocusPaint.StrokeWidth = 2 * scale;
            context.Context.Canvas.DrawRoundRect(rect, 6 * scale, 6 * scale, _keyboardFocusPaint);
        }

        List<Guid> _listRemoveAnimators = new(512);
        readonly List<Guid> _animatorKeys = new(512);
        bool _executingAnimators;
        readonly HashSet<Guid> _animatorsThatThrew = new(); // logged once each

        /// <summary>
        /// Tracking controls that what to be animated right now so we constantly refresh
        /// canvas until there is none left
        /// </summary>
        public ConcurrentDictionary<Guid, ISkiaAnimator> AnimatingControls { get; } = new();

        protected FrameTimeInterpolator FrameTimeInterpolator = new();
        protected long LastFrameTimeNanos;

        public long mLastFrameTime { get; set; }


        protected int ExecuteAnimators(long frameTime)
        {
            var executed = 0;


            //lock (LockAnimatingControls)
            {
                try
                {
                    if (AnimatingControls.Count == 0)
                        return executed;

                    var nanos = frameTime;

                    //if (mLastFrameTime == 0)
                    //{
                    //    mLastFrameTime = frameTime;
                    //}
                    //else
                    //{
                    //    float deltaSeconds = (frameTime - mLastFrameTime) / 1_000_000_000.0f;
                    //    deltaSeconds = FrameTimeInterpolator.GetDeltaTime(deltaSeconds);
                    //    var deltaNanos = (long)(deltaSeconds * 1_000_000_000.0f);
                    //    nanos = mLastFrameTime + deltaNanos;
                    //    mLastFrameTime = frameTime;
                    //}

                    _listRemoveAnimators.Clear();

                    // the keys of this frame, copied into a reused list (animators may come and go while they tick);
                    // a nested call gets its own list
                    var animatorKeys = _executingAnimators ? new List<Guid>(AnimatingControls.Count) : _animatorKeys;
                    animatorKeys.Clear();
                    foreach (var pair in AnimatingControls)
                        animatorKeys.Add(pair.Key);
                    var nested = _executingAnimators;
                    _executingAnimators = true;
                    try
                    {

                        //Debug.WriteLine($"Animators: {animatorKeys.Count}");

                        foreach (var key in animatorKeys)
                        {
                            if (AnimatingControls.TryGetValue(key, out var skiaAnimation))
                            {
                                if (skiaAnimation.IsDeactivated
                                    || skiaAnimation.Parent != null && skiaAnimation.Parent.IsDisposed)
                                {
                                    //Debug.WriteLine($"Animators: removing {key}");
                                    _listRemoveAnimators.Add(key);
                                    continue;
                                }

                                bool canPlay =
                                    !skiaAnimation
                                        .IsHiddenInViewTree; //!(skiaAnimation.Parent != null && !skiaAnimation.Parent.IsVisibleInViewTree());

                                if (canPlay)
                                {
                                    // each animator on its own: one that throws is logged once and the others keep going
                                    try
                                    {
                                        if (skiaAnimation.IsPaused)
                                            skiaAnimation.Resume(); //continue anim from current time instead of the old one

                                        skiaAnimation.TickFrame(nanos);
                                        executed++;
                                    }
                                    catch (Exception e)
                                    {
                                        if (_animatorsThatThrew.Add(key))
                                            Super.Log(e);
                                    }
                                }
                                else
                                {
                                    if (!skiaAnimation.IsPaused)
                                    {
                                        skiaAnimation.Pause();
                                        //Debug.WriteLine($"ANIMATORS - PAUSED {key}");
                                    }
                                }
                            }
                        }
                    }
                    finally
                    {
                        _executingAnimators = nested;
                    }

                    foreach (var key in _listRemoveAnimators)
                    {
                        //Debug.WriteLine($"ANIMATORS - REMOVED {key}");
                        AnimatingControls.TryRemove(key, out _);
                    }
                }
                catch (Exception e)
                {
                    Super.Log(e);
                }

                return executed;
            }
        }

        public virtual void OnCanvasViewChanged()
        {
            Update();
            OnCanvasViewChangedPlatform();
        }

        partial void OnCanvasViewChangedPlatform();

        public ISkiaDrawable CanvasView
        {
            get => _canvasView;
            protected set
            {
                if (Equals(value, _canvasView)) return;
                _canvasView = value;
                FrameNumber = 0;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanvasFps));
                OnPropertyChanged(nameof(CanDraw));
                OnCanvasViewChanged();
            }
        }

        protected bool RequestedCanvasViewIsHardwareAccelerated { get; private set; }

        protected int CanvasViewRequestVersion { get; private set; }

        private bool _initialized;


        public void SetDeviceOrientation(DeviceOrientation value)
        {
            Orientation = value;
        }

        public event EventHandler<DeviceOrientation> OrientationChanged;

        public static readonly BindableProperty OrientationProperty = BindableProperty.Create(
            nameof(Orientation),
            typeof(DeviceOrientation),
            typeof(DrawnView),
            DeviceOrientation.Unknown,
            propertyChanged: UpdateRotation);


        public DeviceOrientation Orientation
        {
            get { return (DeviceOrientation)GetValue(OrientationProperty); }
            set { SetValue(OrientationProperty, value); }
        }


        private static void UpdateRotation(BindableObject bindable, object oldvalue, object newvalue)
        {
            if (bindable is DrawnView control)
            {
                control.OrientationChanged?.Invoke(control, (DeviceOrientation)newvalue);
            }
        }

        //{
        //    HorizontalOptions = LayoutOptions.Fill,
        //    VerticalOptions = LayoutOptions.Fill
        //};
        public bool HasHandler { get; set; }

        public virtual void DisconnectedHandler()
        {
            HasHandler = false;
            GlobalRefreshViews.Remove(this);
            WatchKeyboard(false);
        }

        // Canvases a global refresh reaches, held weakly: the static Super.NeedGlobalRefresh must not keep a canvas alive
        // whose handler never disconnected (a dropped page, a headless host).
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DrawnView, object> GlobalRefreshViews = new();

        private static readonly bool GlobalRefreshHooked = HookGlobalRefresh();

        private static bool HookGlobalRefresh()
        {
            Super.NeedGlobalRefresh += (sender, e) =>
            {
                foreach (var pair in GlobalRefreshViews)
                    pair.Key.OnNeedUpdate(sender, e);
            };
            return true;
        }

        public long NeedGlobalRefreshCount { get; set; }

        private void OnNeedUpdate(object sender, EventArgs e)
        {
            MainThread.BeginInvokeOnMainThread(() => { UpdateGlobal(); });
        }

        protected virtual void UpdateGlobal()
        {
            NeedCheckParentVisibility = true;
            NeedGlobalRefreshCount++;
            RenderingScale = -1;
            //InvalidateChildren();
            Update();
        }

        /// <summary>
        /// Underlying drawn views need measurement
        /// </summary>
        protected bool NeedMeasureDrawn { get; set; } = true;

        /// <summary>
        /// Invoked when IsHiddenInViewTree changes
        /// </summary>
        /// <param name="state"></param>
        public virtual void OnCanRenderChanged(bool state)
        {
            if (state)
            {
                //NeedMeasureDrawn = true;
                Update();
            }
        }

        public virtual void ConnectedHandler()
        {
            HasHandler = true;
            _ = GlobalRefreshHooked;
            GlobalRefreshViews.AddOrUpdate(this, null);
            WatchKeyboard(true); // SkiaScroll.AdaptToKeyboardAuto
        }


        /// <summary>
        /// Set this to true if you do not want the canvas to be redrawn as transparent and showing content below the canvas (splash?..) when UpdateLocks is True
        /// </summary>
        public bool StopDrawingWhenUpdateIsLocked { get; set; }

        public DateTime TimeDrawingStarted { get; protected set; }
        public DateTime TimeDrawingComplete { get; protected set; }
        volatile bool _isWaiting = false;

        public virtual void InvalidateViewport()
        {
            Update();
        }

        public virtual void Repaint()
        {
            Update();
        }

        double _lastUpdateTimeNanos;

        public void ResetUpdate()
        {
            NeedCheckParentVisibility = true;
            InvalidatedCanvas = 0;
        }

        /// <summary>
        /// A very important tracking prop to avoid saturating main thread with too many updates
        /// </summary>
        protected long InvalidatedCanvas { get; set; }

        public bool IsRendering { get; protected set; }

        public static double GetDensity()
        {
            return Super.Screen.Density;
        }

        /// <summary>
        /// Will safely destroy existing if any
        /// </summary>
        protected void CreateSkiaView()
        {
            DestroySkiaView();

            RequestedCanvasViewIsHardwareAccelerated = IsUsingHardwareAcceleration;
            CanvasViewRequestVersion++;

#if ONPLATFORM
            PlatformHardwareAccelerationChanged();
#endif

#if BROWSER || DRAWNUI_NET
            //Content = null;
#else
            if (IsUsingHardwareAcceleration)
            {
                var view = new SkiaViewAccelerated()
                {
                    Superview = this
                };
                view.OnDraw = OnDrawSurface;
                CanvasView = view;
            }
            else
            {
                var view = new SkiaView()
                {
                    Superview = this
                };
                view.OnDraw = OnDrawSurface;
                CanvasView = view;
            }

            //A destroyed view stays as Content until now (setting Content while the handler is disconnected throws
            //inside MAUI and wedges the property), so when the canvas got its handler back MAUI has just mapped
            //that dead view and gave it a new handler: release it here, where replacing Content is safe.
            var previous = Content;
            Content = CanvasView as View;
            if (previous != null && !ReferenceEquals(previous, Content))
            {
                try
                {
                    previous.DisconnectHandlers();
                }
                catch (Exception e)
                {
                    Super.Log(e);
                }
                (previous as IDisposable)?.Dispose();
            }
#endif
        }

        protected virtual void OnDestroyingVew()
        {
        }

        protected void DestroySkiaView()
        {
            lock (LockDraw)
            {
                if (CanvasView == null)
                    return;

                if (_destroyed == CanvasView.Uid)
                    return;

                _destroyed = CanvasView.Uid;

                var kill = CanvasView;
                if (kill != null)
                {
                    OnDestroyingVew();
                    CanvasView = null;
                    kill.OnDraw = null;
                    if (kill is View view)
                    {
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            try
                            {
                                view.DisconnectHandlers();
                            }
                            catch (Exception e)
                            {
                                Super.Log(e);
                            }

                            //releases static subscriptions, otherwise every replaced view stays alive forever
                            kill.Dispose();
                        });
                    }
                    else
                    {
                        kill.Dispose();
                    }
                }
            }
        }

        public bool IsDisposing { get; set; }

        ~DrawnView()
        {
            if (IsDisposed)
                return;
            Dispose(false);
        }

        public new void Dispose()
        {
            if (!IsDisposed)
            {
                Dispose(true);
            }
        }

        void Dispose(bool disposing)
        {
            if (IsDisposed)
                return;

            if (!disposing)
            {
                IsDisposed = true;
                return;
            }

            WillDispose();
            OnDispose();
            //GC.SuppressFinalize(this);
        }

        public event EventHandler ViewDisposing;

        private int _offscreenBakesInFlight;

        /// <summary>An offscreen (double-buffered) bake of one of this canvas's controls started painting.</summary>
        internal void OffscreenBakeStarted() => Interlocked.Increment(ref _offscreenBakesInFlight);

        /// <summary>An offscreen bake of one of this canvas's controls finished painting.</summary>
        internal void OffscreenBakeEnded() => Interlocked.Decrement(ref _offscreenBakesInFlight);

        protected virtual void WillDispose()
        {
            IsDisposing = true;
            ViewDisposing?.Invoke(this, EventArgs.Empty);
            Parent = null;
            this.SizeChanged -= OnFormsSizeChanged;
        }

        public virtual void OnDispose()
        {
            lock (LockDraw)
            {
                if (IsDisposed)
                    return;

                try
                {
                    IsDisposing = true;

                    InitFramework(false);
                    GlobalRefreshViews.Remove(this);

                    OnDisposing();

                    IsDisposed = true;

                    GestureListeners.Clear();

                    // Offscreen bakes paint this canvas's controls on worker threads. Mark the tree as disposing so
                    // no new bake starts, then let the running ones finish before the controls and their paints
                    // are freed (freeing them under a painting bake crashed natively).
                    foreach (var child in Views.ToList())
                        child?.OnWillDisposeWithChildren();
                    SpinWait.SpinUntil(() => Volatile.Read(ref _offscreenBakesInFlight) == 0, 1000);

                    ClearChildren();

                    //Content = null;

                    _cacheManager?.Dispose();

                    DisposeManager.Dispose();

                    SurfaceCacheManager.Dispose();

                    PaintSystem?.Dispose();

                    _keyboardFocusPaint?.Dispose();

                    DestroySkiaView();

                    DestroyThis();
                }
                catch (Exception e)
                {
                    Super.Log(e);
                }
            }
        }

        /// <summary>
        /// Makes the control dirty, in need to be remeasured and rendered but this doesn't call Update, it's up yo you
        /// </summary>
        public virtual void Invalidate()
        {
            NeedMeasure = true;
            NeedMeasureDrawn = true;
        }

        public void InvalidateParents()
        {
            Invalidate();
        }

        public virtual void OnSuperviewShouldRenderChanged(bool state)
        {
            foreach (var view in Views.ToList())
            {
                view.OnSuperviewShouldRenderChanged(state);
            }
        }

        /// <summary>
        /// We need to invalidate children maui changed our storyboard size
        /// </summary>
        public void InvalidateChildren()
        {
            foreach (var view in Views)
            {
                view.InvalidateWithChildren();
            }

            NeedMeasure = true;
            NeedMeasureDrawn = true;

            Update();
        }

        public void PrintDebug(string indent = "")
        {
            Console.WriteLine($"{indent}└─ {GetType().Name} {Width:0.0},{Height:0.0} pts");
            foreach (var view in Views)
            {
                //Console.Write($"{indent}    ├─ ");
                view.PrintDebug(indent);
            }
        }

        public bool NeedAutoSize
        {
            get { return NeedAutoHeight || NeedAutoWidth; }
        }

        public bool NeedAutoHeight
        {
            get { return VerticalOptions.Alignment != LayoutAlignment.Fill && HeightRequest < 0; }
        }

        public bool NeedAutoWidth
        {
            get { return HorizontalOptions.Alignment != LayoutAlignment.Fill && WidthRequest < 0; }
        }

        public virtual bool ShouldInvalidateByChildren
        {
            get { return NeedAutoSize; }
        }

        public int UpdateLocks { get; set; }

        protected override void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            base.OnPropertyChanged(propertyName);

            OnPlatformPropertyChanged(propertyName);


            if (propertyName == nameof(HeightRequest)
                || propertyName == nameof(WidthRequest)
                || propertyName == nameof(Padding)
                || propertyName == nameof(Margin)
                || propertyName == nameof(HorizontalOptions)
                || propertyName == nameof(VerticalOptions)
               )
            {
                Invalidate();
            }
            else if (propertyName == nameof(IsVisible))
            {
                NeedCheckParentVisibility = true;

                //if (IsVisible)
                Update();
            }
        }

        partial void OnPlatformPropertyChanged(string propertyName);

        public new Guid Uid { get; } = Guid.NewGuid();

        public static (double X1, double Y1, double X2, double Y2) LinearGradientAngleToPoints(double direction)
        {
            //adapt to css style
            direction -= 90;

            //allow negative angles
            if (direction < 0)
                direction = 360 + direction;

            if (direction > 360)
                direction = 360;

            (double x, double y) pointOfAngle(double a)
            {
                return (x: Math.Cos(a), y: Math.Sin(a));
            }

            ;

            double degreesToRadians(double d)
            {
                return ((d * Math.PI) / 180);
            }

            var eps = Math.Pow(2, -52);
            var angle = (direction % 360);
            var startPoint = pointOfAngle(degreesToRadians(180 - angle));
            var endPoint = pointOfAngle(degreesToRadians(360 - angle));

            if (startPoint.x <= 0 || Math.Abs(startPoint.x) <= eps)
                startPoint.x = 0;

            if (startPoint.y <= 0 || Math.Abs(startPoint.y) <= eps)
                startPoint.y = 0;

            if (endPoint.x <= 0 || Math.Abs(endPoint.x) <= eps)
                endPoint.x = 0;

            if (endPoint.y <= 0 || Math.Abs(endPoint.y) <= eps)
                endPoint.y = 0;

            return (startPoint.x, startPoint.y, endPoint.x, endPoint.y);
        }

        #region DISPOSE BY XAMARIN FORMS

        //private bool _isRendererSet;
        //protected override void OnPropertyChanged([CallerMemberName] string propertyName = null)
        //{
        //    base.OnPropertyChanged(propertyName);
        //    if (propertyName == "Renderer")
        //    {
        //        _isRendererSet = !_isRendererSet;
        //        if (!_isRendererSet)
        //        {
        //            Dispose();
        //            Debug.WriteLine("SkiaBaseView disposed!");
        //        }
        //        else
        //        {
        //            IsDisposed = false;
        //        }
        //    }
        //}

        #endregion

        private bool _IsGhost;

        public bool IsGhost
        {
            get { return _IsGhost; }
            set
            {
                if (_IsGhost != value)
                {
                    _IsGhost = value;
                    OnPropertyChanged();
                }
            }
        }

        private void ViewSizeChanged(object sender, EventArgs e)
        {
            //framework changed our size if used inside framework layout
            OnSizeChanged();
        }

        public DrawnView()
        {
            Init();
            // the focus went to nothing (its control left the screen, no screen reader running): the keyboard focus
            // and its ring go with it, so the keys belong to the app again. When a screen reader moved on from a control
            // that left the screen, the keyboard focus follows it.
            AccessibilityManager.FocusChanged += node =>
            {
                if (_keyboardFocusNode != null && (node == null || !AccessibilityManager.IsInSnapshot(_keyboardFocusNode)))
                    KeyboardFocusNode = node;
            };
        }

        public Action<SKPath, SKRect> Clipping { get; set; }

        public virtual SKPath CreateClip(object arguments, bool usePosition, SKPath path = null)
        {
            path ??= new SKPath();

            if (usePosition)
            {
                path.AddRect(DrawingRect);
            }
            else
            {
                path.AddRect(new(0, 0, DrawingRect.Width, DrawingRect.Height));
            }

            return path;
        }


        /// <summary>
        ///  destination in PIXELS, requests in UNITS. resulting Destination prop will be filed in PIXELS.
        /// </summary>
        /// <param name="destination">PIXELS</param>
        /// <param name="widthRequest">UNITS</param>
        /// <param name="heightRequest">UNITS</param>
        /// <param name="scale"></param>
        public SKRect CalculateLayout(SKRect destination, double widthRequest,
            double heightRequest, double scale = 1.0)
        {
            var scaledOffsetMargin = 0;

            var rectWidth = destination.Width - scaledOffsetMargin * 2;
            var wants = Math.Round(widthRequest * scale);
            if (wants > 0 && wants < rectWidth)
                rectWidth = (int)wants;

            var rectHeight = destination.Height - scaledOffsetMargin * 2;
            wants = Math.Round(heightRequest * scale);
            if (wants > 0 && wants < rectHeight)
                rectHeight = (int)wants;

            var availableWidth = destination.Width - scaledOffsetMargin * 2;
            var availableHeight = destination.Height - scaledOffsetMargin * 2;

            var layoutHorizontal = new LayoutOptions(HorizontalOptions.Alignment, false);
            var layoutVertical = new LayoutOptions(VerticalOptions.Alignment, false);


            //todo sensor rotation

            //initial fill
            var left = destination.Left + scaledOffsetMargin;
            var top = destination.Top + scaledOffsetMargin;
            var right = left + rectWidth;
            var bottom = top + rectHeight;


            //layoutHorizontal
            if (layoutHorizontal.Alignment == LayoutAlignment.Center)
            {
                //center
                left += (availableWidth - rectWidth) / 2.0f;
                right = left + rectWidth;

                if (left < destination.Left)
                {
                    left = (float)(destination.Left);
                    right = left + rectWidth;
                }

                if (right > destination.Right)
                {
                    right = (float)(destination.Right);
                }
            }
            else if (layoutHorizontal.Alignment == LayoutAlignment.End)
            {
                //end
                right = destination.Right;
                left = right - rectWidth;
                if (left < destination.Left)
                {
                    left = (float)(destination.Left);
                }
            }
            else
            {
                //start or fill
                right = left + rectWidth;
                if (right > destination.Right)
                {
                    right = (float)(destination.Right);
                }
            }

            //VerticalOptions
            if (layoutVertical.Alignment == LayoutAlignment.Center)
            {
                //center
                top += availableHeight / 2.0f - rectHeight / 2.0f;
                bottom = top + rectHeight;
                if (top < destination.Top)
                {
                    top = (float)(destination.Top);
                    bottom = top + rectHeight;
                }
                else if (bottom > destination.Bottom)
                {
                    bottom = (float)(destination.Bottom);
                    top = bottom - rectHeight;
                }
            }
            else if (layoutVertical.Alignment == LayoutAlignment.End && double.IsFinite(destination.Bottom))
            {
                //end
                bottom = destination.Bottom;
                top = bottom - rectHeight;
                if (top < destination.Top)
                {
                    top = (float)(destination.Top);
                }
            }
            else
            {
                //start or fill
                bottom = top + rectHeight;
                if (bottom > destination.Bottom)
                {
                    bottom = (float)(destination.Bottom);
                }
            }

            return new SKRect((float)left, (float)top, (float)right, (float)bottom);
        }

        /// <summary>
        ///  destination in PIXELS, requests in UNITS. resulting Destination prop will be filed in PIXELS.
        /// </summary>
        /// <param name="destination">PIXELS</param>
        /// <param name="widthRequest">UNITS</param>
        /// <param name="heightRequest">UNITS</param>
        /// <param name="scale"></param>
        public virtual void Arrange(SKRect destination, double widthRequest, double heightRequest, double scale = 1.0)
        {
            Destination = CalculateLayout(destination, widthRequest, heightRequest, scale);
        }

        public ScaledSize MeasuredSize { get; set; } = new();

        public virtual ScaledSize Measure(float widthConstraintPts, float heightConstraintPts)
        {
            if (!IsVisible)
            {
                return SetMeasured(0, 0, (float)RenderingScale);
            }

            if (widthConstraintPts < 0 || heightConstraintPts < 0)
            {
                //not setting NeedMeasure=false;
                return ScaledSize.Default;
            }

            var widthPixels = (float)((WidthRequest));
            var heightPixels = (float)((HeightRequest));

            if (WidthRequest > 0 && widthPixels < widthConstraintPts)
                widthConstraintPts = widthPixels;

            if (HeightRequest > 0 && heightPixels < heightConstraintPts)
                heightConstraintPts = heightPixels;

            return SetMeasured(widthConstraintPts, heightConstraintPts, (float)RenderingScale);
        }

        /// <summary>
        /// The virtual view needs native measurement
        /// </summary>
        protected virtual bool NeedMeasure
        {
            get => needMeasure;
            set => needMeasure = value;
        }

        protected ScaledSize SetMeasured(float width, float height, float scale)
        {
            NeedMeasure = false;


            if (!double.IsNaN(height))
            {
                //Height = height / scale;
            }
            else
            {
                height = -1;
                //Height = height;
            }

            if (!double.IsNaN(width))
            {
                //Width = width / scale;
            }
            else
            {
                width = -1;
                //Width = width;
            }

            var measuredSize = ScaledSize.FromUnits(width, height, scale);

            if (measuredSize.Units != MeasuredSize.Units)
                NeedMeasureDrawn = true;

            MeasuredSize = ScaledSize.FromUnits(width, height, scale);

            //SetValueCore(RenderingScaleProperty, scale, SetValueFlags.None);

            OnMeasured();

            return MeasuredSize;
        }

        protected virtual void OnMeasured()
        {
            Measured?.Invoke(this, MeasuredSize);
        }

        public event EventHandler<ScaledSize> Measured;

        private void OnFormsSizeChanged(object sender, EventArgs e)
        {
            Update();
        }

        public bool IsDisposed { get; protected set; }

        protected virtual SkiaDrawingContext CreateContext(SKSurface surface)
        {
            return new SkiaDrawingContext()
            {
                Superview = this,
                FrameTimeNanos = CanvasView.FrameTime,
                Surface = surface,
                Canvas = surface.Canvas,
                Width = surface.Canvas.DeviceClipBounds.Width,
                Height = surface.Canvas.DeviceClipBounds.Height
            };
        }

        /// <summary>
        /// Can use this to manage double buffering to detect if we are in the drawing thread or in background.
        /// </summary>
        public int DrawingThreadId { get; protected set; }

        public bool WasRendered { get; set; }

        /// <summary>
        /// OnDrawSurface will call that
        /// </summary>
        public event EventHandler<SkiaDrawingContext?> WasDrawn;

        /// <summary>
        /// OnDrawSurface will call that
        /// </summary>
        public event EventHandler<SkiaDrawingContext?> WillDraw;

        /// <summary>
        /// OnDrawSurface will call that if never been drawn yet
        /// </summary>
        public event EventHandler<SkiaDrawingContext?> WillFirstTimeDraw;

        protected SKRect LastDrawnRect;

        protected bool OnDrawSurface(SKSurface surface, SKRect rect)
        {
            lock (LockDraw)
            {
                if (CanvasView == null)
                    return false;

                if (!SkiaControl.CompareSize(LastDrawnRect.Size, rect.Size, 1))
                {
                    LastDrawnRect = rect;
                    NeedMeasure = true;
                    NeedMeasureDrawn = true;
                }

                if (!OnStartRendering(surface.Canvas))
                    return UpdateMode == UpdateModeType.Constant;

                try
                {
                    if (NeedMeasure)
                    {
                        FixDensity();
                    }

                    var args = CreateContext(surface);

                    this.DrawingThreadId = Thread.CurrentThread.ManagedThreadId;

                    if (CanRender)
                    {
                        if (!WasRendered)
                        {
                            WillFirstTimeDraw?.Invoke(this, args);
                        }

                        WillDraw?.Invoke(this, null);
                    }

                    var ctx = new DrawingContext(args, rect, RenderingScale, null);
                    Draw(ctx);
                }
                finally
                {
                    OnFinalizeRendering();

                    if (!WasRendered && CanRender)
                    {
                        WasRendered = true;
                    }
                }

                return IsDirty;
            }
        }

        /// <summary>
        /// Underlying surface and engine are ready to render
        /// </summary>
        public bool CanRender
        {
            get
            {
                if (CanvasView == null || CanvasView.Surface == null || Handler == null)
                    return false;
                if (CanvasView.IsHardwareAccelerated)
                {
                    return CanvasView.Surface.Context != null;
                }

                return true;
            }
        }

        protected virtual bool OnStartRendering(SKCanvas canvas)
        {
            var monitor = InvalidatedCanvas;
            monitor--;
            if (monitor < 0)
            {
                monitor = 0;
            }

            InvalidatedCanvas = monitor;

            if (!CanDraw || canvas == null)
                return false;

            TimeDrawingStarted = DateTime.Now;
            _renderingThread = Environment.CurrentManagedThreadId;
            IsRendering = true;
            AccessibilityManager.OnFrameStart();

            IsDirty = false; //any control can set to true after that
            OnFrameStarted();

            return true;
        }

        private int _renderingThread;

        /// <summary>
        /// The caller runs inside the draw of the current frame. Updates raised there are part of that frame; an update
        /// from another thread (a background bake publishing its pixels) may change what the frame already painted.
        /// </summary>
        public bool IsDrawingOnCurrentThread => IsRendering && Environment.CurrentManagedThreadId == _renderingThread;

        /// <summary>A frame started drawing; the heads that signal frame requests rearm here.</summary>
        partial void OnFrameStarted();

        public SkiaAccessibilityManager AccessibilityManager { get; } = new();

        public virtual void OnGestureEvent(TouchActionType type, TouchActionEventArgs args, TouchActionResult touchAction) { }

        protected virtual void OnFinalizeRendering()
        {
            TimeDrawingComplete = DateTime.Now;

            IsRendering = false;

            if (CanvasView != null)
            {
                if (UpdateMode == UpdateModeType.Constant || !CanvasView.HasDrawn)
                    IsDirty = true;

                if (IsDirty)
                {
                    Update();
                }
            }

            //track and cap queued updates
            var monitor = InvalidatedCanvas;
            monitor--;
            if (monitor < 0)
            {
                monitor = 0;
            }

            InvalidatedCanvas = monitor;

            WasDrawn?.Invoke(this, null);

            AccessibilityManager.OnFrameEnd(RenderingScale);
            ProcessTextSelectionFrame();
        }

        public virtual void OnDisposing()
        {
            _timerResetFocus?.Dispose();

            lock (_lockHover)
                HookTooltipKeys(false);
            if (_tooltipNativeShown)
                TooltipHost?.HideTooltip();
            _tooltipView?.Dispose();

            if (_visibilityParent != null)
            {
                //_visibilityParent.PropertyChanged -= OnParentVisibilityCheck;
            }

#if ONPLATFORM
            DisposePlatform();
#endif
        }

        //public virtual void Render(SkiaDrawingContext context, SKRect destination, float scale,
        //    )
        //{
        //    AvailableDestination = destination;
        //    Draw(context, destination, scale);
        //}
        public SKRect AvailableDestination { get; set; }

        /// <summary>
        /// will be reset to null by InvalidateViewsList()
        /// </summary>
        private IReadOnlyList<SkiaControl> _orderedChildren;

        /// <summary>
        /// For non templated simple subviews
        /// </summary>
        /// <returns></returns>
        public IReadOnlyList<SkiaControl> GetOrderedSubviews()
        {
            if (_orderedChildren == null)
            {
                _orderedChildren = Views.OrderBy(x => x.ZIndex).ToList();
            }

            return _orderedChildren;
        }

        /// <summary>
        /// To make GetOrderedSubviews() regenerate next result instead of using cached
        /// </summary>
        public void InvalidateViewsList()
        {
            _orderedChildren = null;
        }

        #region FPS

        private double _fpsAverage;
        private int _fpsCount;
        protected double _fps;

        /// <summary>
        /// Frame started rendering nanoseconds
        /// </summary>
        public long FrameTime { get; protected set; }

        /// <summary>
        /// Actual FPS
        /// </summary>
        public double CanvasFps
        {
            get
            {
                if (CanvasView == null)
                    return 0.0;
                return CanvasView.FPS;
            }
        }

        /// <summary>
        /// Average FPS
        /// </summary>
        public double FPS { get; protected set; }

        #endregion

        protected object LockDraw = new();

        public long FrameNumber { get; private set; }

        protected SurfaceCacheManager SurfaceCacheManager { get; set; }

        /// <summary>
        /// The GPU context of the canvas view, null when it draws on the CPU. GPU caches are made on it.
        /// </summary>
        public GRContext GetGRContext()
        {
            if (CanvasView is SkiaViewAccelerated accelerated)
            {
                return accelerated.GRContext;
            }
            if (CanvasView is ISkiaGpuDrawable gpu)
            {
                return gpu.GRContext;
            }
            return null;
        }

        /// <summary>
        /// Create surface, if impossible to create a GPU one when required then will return CPU surface. Use ReturnSurface to recycle properly.
        /// </summary>
        /// <param name="width"></param>
        /// <param name="height"></param>
        /// <param name="isGpu"></param>
        /// <returns></returns>
        public SKSurface CreateSurface(int width, int height, bool isGpu)
        {
            SKSurface surface = null;

            if (isGpu)
            {
                var gpu = GetGRContext();
                if (gpu != null)
                {
                    //var cacheSurfaceInfo = new SKImageInfo(width, height);
                    var cacheSurfaceInfo = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
                    surface = SKSurface.Create(gpu, true, cacheSurfaceInfo);
                }
                if (surface != null)
                {
                    surface.Canvas.Clear(SKColors.Transparent); //clear to avoid garbage if reused from GPU cache
                }
            }

            if (surface == null) //fallback if gpu failed
            {
                //non-gpu
                SurfaceCacheManager.MaxPooledBytes = Super.ResolveSurfacePoolBytes(
                    (long)(Width * RenderingScale) * (long)(Height * RenderingScale));
                surface = SurfaceCacheManager.GetSurface(width, height);
            }

            return surface;
        }

        /// <summary>
        /// Will Dispose if GPU of recycle CPU-one to be reused later.
        /// </summary>
        /// <param name="surface"></param>
        public void ReturnSurface(SKSurface surface)
        {
            if (surface != null)
            {
                // not surface.Context: the surface may outlive its GPU context, see CachedObject.GpuContext
                using var pixels = surface.PeekPixels();
                ReturnSurface(surface, pixels == null);
            }
        }

        /// <summary>As <see cref="ReturnSurface(SKSurface)"/> when it is known where the surface lives.</summary>
        internal void ReturnSurface(SKSurface surface, bool isGpu)
        {
            if (surface != null)
            {
                if (isGpu)
                {
                    DisposeManager.EnqueueDisposable(surface, FrameNumber);
                }
                else
                {
                    SurfaceCacheManager.ReturnSurface(surface);
                }
            }
        }

        #region DISPOSE STUFF

        public void DisposeObject(IDisposable resource, [CallerMemberName] string caller = null)
        {
            if (this.IsDisposed)
            {
                try
                {
                    resource?.Dispose();
                    if (resource is ISkiaDisposable s)
                    {
                        s.IsAlive = ObjectAliveType.Disposed;
                    }
                }
                catch (Exception e)
                {
                    Super.Log($"DisposeObject EXCEPTION from {caller} {e}");
                }

                return;
            }

            DisposeManager.EnqueueDisposable(resource, FrameNumber);
        }

        protected DisposableManager DisposeManager { get; } = new();

        private CacheManager _cacheManager;

        /// <summary>
        /// Shared cache registry for this Canvas. Controls with CacheSharing=Shared store
        /// one CachedObject per type here. Use Cache.Free&lt;T&gt;() to evict a type, Cache.Free() to clear all.
        /// </summary>
        public CacheManager SharedCache => _cacheManager ??= new CacheManager(this);

        public readonly struct TimedDisposable : IDisposable
        {
            public IDisposable Disposable { get; }
            public DateTime EnqueuedTime { get; }

            public TimedDisposable(IDisposable disposable)
            {
                Disposable = disposable ?? throw new ArgumentNullException(nameof(disposable));
                EnqueuedTime = DateTime.UtcNow;
            }

            public void Dispose()
            {
                Disposable.Dispose();
            }
        }

        #endregion

        public void PostponeInvalidation(SkiaControl key, Action action)
        {
            lock (_lockInvalidations)
            {
                GetBackInvalidations()[action] = key;
                Repaint();
            }
        }

        private object _lockInvalidations = new();
        private bool _invalidationsA;
        protected readonly Dictionary<Action, SkiaControl> InvalidationActionsA = new();
        protected readonly Dictionary<Action, SkiaControl> InvalidationActionsB = new();

        protected Dictionary<Action, SkiaControl> GetFrontInvalidations()
        {
            lock (_lockInvalidations)
            {
                return _invalidationsA ? InvalidationActionsA : InvalidationActionsB;
            }
        }

        protected Dictionary<Action, SkiaControl> GetBackInvalidations()
        {
            lock (_lockInvalidations)
            {
                return !_invalidationsA ? InvalidationActionsA : InvalidationActionsB;
            }
        }

        protected void SwapInvalidations()
        {
            lock (_lockInvalidations)
            {
                _invalidationsA = !_invalidationsA;
            }
        }

        /// <summary>
        /// For debugging purposes check if dont have concurrent threads
        /// </summary>
        public int DrawingThreads { get; protected set; }

        protected ConcurrentDictionary<Guid, SkiaControl> DirtyChildrenTracker = new();

        public void SetChildAsDirty(SkiaControl child)
        {
            if (dirtyChilrenProcessing)
                return;

            DirtyChildrenTracker[child.Uid] = child;
        }

        private volatile bool dirtyChilrenProcessing;

        protected void CommitInvalidations()
        {
            SwapInvalidations();
            var invalidations = GetFrontInvalidations();
            foreach (var invalidation in invalidations)
            {
                invalidation.Key.Invoke();
            }

            invalidations.Clear();
        }

        #region BACKGROUND RENDERING

        protected object LockStartOffscreenQueue = new();

        // Holds the incoming commands without blocking
        private readonly ConcurrentQueue<OffscreenCommand> _incomingCommands = new ConcurrentQueue<OffscreenCommand>();

        // Holds the latest commands for each control (only processed by background thread)
        private readonly Dictionary<SkiaControl, OffscreenCommand> _offscreenCommands = new();
        protected SemaphoreSlim semaphoreOffscreenProcess = new(1);

        public record OffscreenCommand(SkiaControl Control, CancellationToken Cancel);

        /// <summary>
        /// Ensures offscreen rendering queue is running
        /// </summary>
        public void KickOffscreenCacheRendering()
        {
            if (OperatingSystem.IsBrowser())
            {
                // Single-threaded WASM: there is no background thread — Task.Run work items execute
                // on the main thread between frames and can starve indefinitely under continuous
                // requestAnimationFrame load, silently dropping queued cache builds. Same total
                // main-thread cost either way, so process synchronously — guaranteed execution.
                ProcessOffscreenCacheRenderingAsync().ConfigureAwait(false);
                return;
            }

            // Always kick: semaphoreOffscreenProcess serializes concurrent pumps and an empty queue
            // exits fast. A one-shot "is running" gate proved fatal in the per-control variant of
            // this pump: if its single queued task is lost, the gate stays latched forever and all
            // subsequent builds are silently dropped.
            Task.Run(async () => { await ProcessOffscreenCacheRenderingAsync(); }).ConfigureAwait(false);
        }

        /// <summary>
        /// Push an offscreen rendering command without blocking the UI thread.
        /// </summary>
        public void PushToOffscreenRendering(SkiaControl control, CancellationToken cancel = default)
        {
            _incomingCommands.Enqueue(new OffscreenCommand(control, cancel));
            KickOffscreenCacheRendering();
        }

        public async Task ProcessOffscreenCacheRenderingAsync()
        {
            await semaphoreOffscreenProcess.WaitAsync();
            try
            {
                // Drain the ConcurrentQueue into a local list
                var drainedCommands = new List<OffscreenCommand>();
                while (_incomingCommands.TryDequeue(out var cmd))
                {
                    drainedCommands.Add(cmd);
                }

                // If nothing was drained, we can safely return
                if (drainedCommands.Count == 0)
                    return;

                lock (_offscreenCommands)
                {
                    foreach (var command in drainedCommands)
                    {
                        _offscreenCommands[command.Control] = command;
                    }
                }

                // Process the latest commands now
                // Reading dictionary under lock might not be strictly necessary
                // if we trust only this background thread modifies it
                // but we can snapshot under lock for safety.
                OffscreenCommand[] toProcess;
                lock (_offscreenCommands)
                {
                    toProcess = _offscreenCommands.Values.ToArray();
                    _offscreenCommands.Clear(); // We clear after processing to avoid memory growth
                }

                foreach (var command in toProcess)
                {
                    try
                    {
                        if (command.Control.IsDisposed || command.Control.IsDisposing ||
                            command.Cancel.IsCancellationRequested)
                        {
                            continue;
                        }

                        var action = command.Control.GetOffscreenRenderingAction();
                        action?.Invoke();

                        //command.Control.Repaint();
                    }
                    catch (Exception e)
                    {
                        Super.Log(e);
                    }
                }
            }
            finally
            {
                semaphoreOffscreenProcess.Release();
            }
        }

        #endregion



        protected virtual void Draw(DrawingContext context)
        {
            ++FrameNumber;

            //Debug.WriteLine($"DRAW {Tag}");

            DisposeManager.DisposeDisposables(FrameNumber);

            //Debug.WriteLine($"[DRAW] {Tag}");

            if (IsDisposing || IsDisposed || UpdateLocks > 0)
            {
                return;
            }

            var destination = context.Destination;
            var scale = context.Scale;

            if (NeedGlobalRefreshCount != _globalRefresh)
            {
                _globalRefresh = NeedGlobalRefreshCount;
                foreach (var item in Children)
                {
                    item.InvalidateMeasureInternal();
                }
            }

            try
            {
                DrawingThreads++;

                FrameTime = CanvasView.FrameTime;

                FPS = CanvasFps;

                CommitInvalidations();

                ExecuteBeforeDraw.ExecuteAll();

                var executed = ExecuteAnimators(context.Context.FrameTimeNanos);

                if (this.Width > 0 && this.Height > 0)
                {
                    // ABSOLUTE like inside maui grid
                    var children = GetOrderedSubviews();
                    var rectForChild = new SKRect(
                        destination.Left + (float)Math.Round((Padding.Left) * scale),
                        destination.Top + (float)Math.Round((Padding.Top) * scale),
                        destination.Right - (float)Math.Round((Padding.Right) * scale),
                        destination.Bottom - (float)Math.Round((Padding.Bottom) * scale));

                    /*
                    if (VisualTree != null) //not used at all just playing around
                    {
                        var child = children.FirstOrDefault();
                        if (child != null)
                        {
                            // Pass 1: Prepare logical tree
                            child.OptionalOnBeforeDrawing();
                            if (child.CanDraw)
                            {
                                if (NeedMeasureDrawn)
                                {
                                    child.NeedMeasure = true;
                                }

                                // Build the logical VisualNode tree (similar to existing pattern)
                                VisualTree.PrepareLogicalTree(context.WithDestination(rectForChild),
                                    (float)(Width - Padding.HorizontalThickness),
                                    (float)(Height - Padding.VerticalThickness),
                                    child);
                            }

                            // Pass 2: Render using logical tree
                            VisualTree.RenderLogical(context.WithDestination(rectForChild));
                        }
                    }
                    else //usual one, still working fine
                    */
                    {
                        foreach (var child in children)
                        {
                            child.OptionalOnBeforeDrawing(); //could set IsVisible or whatever inside
                            if (child.CanDraw) //still visible
                            {
                                if (NeedMeasureDrawn)
                                {
                                    child.NeedMeasure = true;
                                }

                                child.Render(context.WithDestination(rectForChild));
                            }
                        }

                        dirtyChilrenProcessing = true;

                        //todo for retained mode!!!
                        foreach (var child in DirtyChildrenTracker.Values)
                        {
                            if (child != null && !child.IsDisposed && !child.IsDisposing)
                            {
                                child.InvalidatedParent = false;
                                child?.InvalidateParent();
                            }
                        }

                        DirtyChildrenTracker.Clear();
                        dirtyChilrenProcessing = false;

                        //notify registered tree final nodes of rendering tree state
                        foreach (var skiaControl in this.Views)
                        {
                            foreach (SkiaControl subscriber in RenderingSubscribers.Keys)
                            {
                                var transform = new VisualTransform();

                                //var position = subscriber.LastVisualNode.HitBoxWithTransforms.Units.Location;

                                var node = skiaControl.FindRenderedNode(subscriber);

                                transform.IsVisible = node != null;

                                if (transform.IsVisible)
                                {
                                    transform.Translation = node.TranslationTotal;
                                    transform.Opacity = (float)node.OpacityTotal;
                                    transform.Rotation = (float)node.RotationTotal;
                                    transform.Scale = node.ScaleTotal;
                                    transform.Frame = subscriber.VisualLayer.HitBoxWithTransforms;
                                }
                                else
                                {
                                    transform.Frame = ScaledRect.FromPixels(SKRect.Empty, 1f);

                                    //DumpTree(skiaControl.VisualNode);
                                }

                                subscriber.SetVisualTransform(transform);
                            }
                        }

                        CheckKeyboardAfterResize(destination.Size);

                        var postExecuted = ExecutePostAnimators(context);

                        AccessibilityManager.CheckFocusedRow(context.Scale);

                        if (_keyboardFocusNode != null)
                        {
                            DrawKeyboardFocus(context);
                        }

                        DrawTooltip(context);

                        //Kick to redraw if need animate
                        if (executed + postExecuted > 0)
                        {
                            IsDirty = true;
                        }

                        if (CallbackScreenshot != null)
                        {
                            TakeScreenShotInternal(context.Context.Superview.CanvasView.Surface);
                        }
                    }
                }

                while (ExecuteAfterDraw.TryDequeue(out Action action))
                {
                    try
                    {
                        action?.Invoke();
                    }
                    catch (Exception e)
                    {
                        Super.Log($"[DrawnView] Handled ExecuteAfterDraw: {e}");
                    }
                }

                NeedMeasureDrawn = false;
            }
            catch (Exception e)
            {
                Super.Log(e); //most probably data was modified while drawing

                NeedMeasure = true;
                NeedMeasureDrawn = true;
                IsDirty = true;
            }
            finally
            {
                NeedMeasureDrawn = false;
                DrawingThreads--;
            }
        }

        public static readonly BindableProperty RenderingScaleProperty = BindableProperty.Create(nameof(RenderingScale),
            typeof(float), typeof(DrawnView),
            -1.0f,
            propertyChanged: NeedInvalidateCanvas);

        protected static void NeedInvalidateCanvas(BindableObject bindable, object oldvalue, object newvalue)
        {
            var control = bindable as DrawnView;
            {
                if (control != null && !control.IsDisposed)
                {
                    control.OnDensityChanged();
                }
            }
        }

        public virtual void OnDensityChanged()
        {
            InvalidateChildren();
            Update();
        }

        /// <summary>
        /// 
        /// </summary>
        public float RenderingScale
        {
            get
            {
                var value = (float)GetValue(RenderingScaleProperty);
                if (value < 0.1)
                {
                    return (float)GetDensity();
                }

                return value;
            }
            set
            {
                _renderingScale = value;
                try
                {
                    Debug.WriteLine($"RenderingScale set: {value:F1}");

                    SetValue(RenderingScaleProperty, value);
                }
                catch (Exception e)
                {
                    Super.Log(e);
                }
            }
        }

        private float _renderingScale = -1;

        private static void OnHardwareModeChanged(BindableObject bindable, object oldvalue, object newvalue)
        {
            if (bindable is DrawnView control && control.Handler != null)
            {
                control.CreateSkiaView();
            }
        }

        public static readonly BindableProperty RenderingModeProperty = BindableProperty.Create(
            nameof(RenderingMode),
            typeof(RenderingModeType),
            typeof(DrawnView),
            RenderingModeType.Default,
            propertyChanged: OnHardwareModeChanged);

        /// <summary>
        /// Whether is using hardware acceleration or software rendering
        /// </summary>
        public RenderingModeType RenderingMode
        {
            get { return (RenderingModeType)GetValue(RenderingModeProperty); }
            set { SetValue(RenderingModeProperty, value); }
        }

        public static readonly BindableProperty CanRenderOffScreenProperty = BindableProperty.Create(
            nameof(CanRenderOffScreen),
            typeof(bool),
            typeof(DrawnView),
            false);

        /// <summary>
        /// If this is check you view will be refreshed even off-screen or hidden
        /// </summary>
        public bool CanRenderOffScreen
        {
            get { return (bool)GetValue(CanRenderOffScreenProperty); }
            set { SetValue(CanRenderOffScreenProperty, value); }
        }

        /// <summary>
        /// Indicates that it is allowed to be rendered by engine, internal use. Will check IsHiddenInViewTree.
        /// </summary>
        /// <returns></returns>
        public bool CanDraw
        {
            get
            {
                var canRenderOffScreen = !IsHiddenInViewTree || CanRenderOffScreen;
                return CanvasView != null && !IsDisposed && IsVisible && Handler != null && canRenderOffScreen;
            }
        }

        public static readonly BindableProperty TagProperty = BindableProperty.Create(nameof(Tag),
            typeof(string),
            typeof(SkiaControl),
            string.Empty);

        public new string Tag
        {
            get { return (string)GetValue(TagProperty); }
            set { SetValue(TagProperty, value); }
        }

        private void OnFrame(object sender, EventArgs e)
        {
#if ONPLATFORM
            // A canvas found hidden during a transition (parent not shown yet, detached) is re-checked only on layout
            // or window events: when it becomes visible without one (it draws only its own surface) it would stay
            // hidden. While hidden, re-check from the frame loop every 250 ms; a visible canvas pays one bool check.
            if (IsHiddenInViewTree && !NeedCheckParentVisibility)
            {
                var now = DrawnUi.Draw.MonotonicTime.Ms;
                if (now - _lastHiddenCheckMs >= 250)
                {
                    _lastHiddenCheckMs = now;
                    NeedCheckParentVisibility = true;
                }
            }

            if (NeedCheckParentVisibility)
            {
                CheckElementVisibility(this);
            }

            if (CheckCanDraw())
            {
                if (CanDraw)
                {
                    CanvasView.Update();
                }
            }
#endif
        }

        long _lastHiddenCheckMs;

        /// <summary>
        /// Indicates that view is either hidden or offscreen.
        /// This disables rendering. If you don't set CanRenderOffScreen to true
        /// </summary>
        public bool IsHiddenInViewTree
        {
            get { return _stopRendering; }
            set
            {
                if (value != _stopRendering)
                {
                    var final = OnChangingtIsHiddenInViewTree(value);
                    _stopRendering = final;
                    OnCanRenderChanged(!final);
                }
            }
        }

        /// <summary>
        /// WIll set value, indicates that view is either hidden or offscreen.
        /// This disables rendering if CanRenderOffScreen is false.
        /// You can override this for a specific view to not stop rendering
        /// even if it is hidden in view tree, for example for debugging purposes
        /// or if you want to render something only on screen shot or something like that.
        /// </summary>
        /// <param name="value"></param>
        /// <returns></returns>
        protected virtual bool OnChangingtIsHiddenInViewTree(bool value)
        {
            if (value)
            {
                Debug.WriteLine($"[DrawnView] INactive {Tag}");
            }
            else
            {
                Debug.WriteLine($"[DrawnView] ACTIVE {Tag}");
                if (IsUsingHardwareAcceleration)
                {
                    Update(); //need rebuild as GPU memory was corrupt maybe
                }
            }

            return value;
        }

        bool _stopRendering;

        public bool NeedCheckParentVisibility
        {
            get { return _needCheckParentVisibility; }
            set
            {
                if (_needCheckParentVisibility != value)
                {
                    _needCheckParentVisibility = value;
                    OnPropertyChanged();
                    OnSuperviewShouldRenderChanged(value); //maybe use just event handler???
                }
            }
        }

        bool _needCheckParentVisibility;
        private long _globalRefresh;

        public static MemoryStream StreamFromString(string value)
        {
            return new MemoryStream(Encoding.UTF8.GetBytes(value ?? ""));
        }

        protected SKPaint PaintSystem { get; set; }
        public SKRect Destination { get; protected set; }

        public virtual void PaintTintBackground(SKCanvas canvas)
        {
            if (BackgroundColor != null && BackgroundColor != Colors.Transparent)
            {
                if (PaintSystem == null)
                {
                    PaintSystem = new SKPaint();
                }

                PaintSystem.Style = SKPaintStyle.StrokeAndFill;
                PaintSystem.Color = BackgroundColor.ToSKColor();
                canvas.DrawRect(Destination, PaintSystem);
            }
        }

        protected static void RedrawCanvas(BindableObject bindable, object oldvalue, object newvalue)
        {
            var control = bindable as DrawnView;
            {
                if (control != null && !control.IsDisposed)
                {
                    control.Update();
                }
            }
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();

            foreach (var view in this.Views)
            {
                view.SetInheritedBindingContext(BindingContext);
            }
        }

        #region SUBVIEWS

        public List<SkiaControl> Views { get; } = new();

        public virtual void ClearChildren()
        {
            foreach (var child in Views.ToList())
            {
                RemoveSubView(child);
                DisposeObject(child);
            }

            Views.Clear();
            InvalidateViewsList();
        }

        public virtual void SetChildren(IEnumerable<SkiaControl> views)
        {
            ClearChildren();
            foreach (var child in views)
            {
                AddOrRemoveView(child, true);
            }
        }

        public void AddSubView(SkiaControl control)
        {
            if (control == null)
                return;
            control.SetParent(this);
            OnChildAdded(control);
            //if (Debugger.IsAttached)
            ReportHotreloadChildAdded(control);
        }

        public virtual void ReportHotreloadChildAdded(SkiaControl child)
        {
            if (child == null)
                return;

            //var index = Views.FindIndex(child);
            //VisualDiagnostics.OnChildAdded(this, child, index);
        }

    

        protected virtual void OnChildAdded(SkiaControl child)
        {
            InvalidateViewsList();
            Update(); // an idle canvas draws only when asked
        }

        protected virtual void OnChildRemoved(SkiaControl child)
        {
            InvalidateViewsList();
            Update(); // an idle canvas draws only when asked
        }

        #endregion

        #region Children

#pragma warning disable NU1605, CS0108

        private IList<SkiaControl> _children;

        public IList<SkiaControl> Children
        {
            get
            {
                if (_children == null)
                {
                    var created = new ObservableCollection<SkiaControl>();
                    created.CollectionChanged += OnChildrenCollectionChanged;
                    _children = created;
                }

                return _children;
            }
            set
            {
                if (_children == value)
                    return;

                var oldValue = _children;

                if (oldValue is INotifyCollectionChanged oldCollection)
                    oldCollection.CollectionChanged -= OnChildrenCollectionChanged;

                if (oldValue != null)
                {
                    foreach (var subView in oldValue)
                        AddOrRemoveView(subView, false);
                }

                _children = value;

                SetChildren(value);

                if (value is INotifyCollectionChanged newCollection)
                {
                    newCollection.CollectionChanged -= OnChildrenCollectionChanged;
                    newCollection.CollectionChanged += OnChildrenCollectionChanged;
                }

                Update();
            }
        }

#pragma warning restore NU1605, CS0108

        protected void AddOrRemoveView(SkiaControl subView, bool add)
        {
            if (subView != null)
            {
                if (add)
                {
                    AddSubView(subView);
                    subView.BindingContext = this.BindingContext;
                }
                else
                {
                    RemoveSubView(subView);
                    subView.BindingContext = null;
                    //subView.Dispose(); ?????
                }
            }
        }

        public void RemoveSubView(SkiaControl control)
        {
            if (control == null)
                return;

            //if (Debugger.IsAttached)
            ReportHotreloadChildRemoved(control);

            control.SetParent(null);
            OnChildRemoved(control);
        }

        private void OnChildrenCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    foreach (SkiaControl newChildren in e.NewItems)
                    {
                        newChildren.SetParent(this);
                    }

                    break;

                case NotifyCollectionChangedAction.Reset:
                case NotifyCollectionChangedAction.Remove:
                    foreach (SkiaControl oldChildren in e.OldItems ?? new SkiaControl[0])
                    {
                        oldChildren.SetParent(null);
                    }

                    break;
            }

            Update();
        }

        #endregion

        public static readonly BindableProperty UpdateModeProperty = BindableProperty.Create(
            nameof(UpdateMode),
            typeof(UpdateModeType),
            typeof(DrawnView),
            UpdateModeType.Dynamic,
            propertyChanged: ChangeUpdateMode);

        private static void ChangeUpdateMode(BindableObject bindable, object oldvalue, object newvalue)
        {
            if (bindable is DrawnView control)
            {
                control.Update();
            }
        }

        public UpdateModeType UpdateMode
        {
            get { return (UpdateModeType)GetValue(UpdateModeProperty); }
            set { SetValue(UpdateModeProperty, value); }
        }

        public static readonly BindableProperty ClipEffectsProperty = BindableProperty.Create(
            nameof(ClipEffects),
            typeof(bool),
            typeof(DrawnView),
            true);

        public bool ClipEffects
        {
            get { return (bool)GetValue(ClipEffectsProperty); }
            set { SetValue(ClipEffectsProperty, value); }
        }

        public static readonly BindableProperty Value1Property = BindableProperty.Create(
            nameof(Value1),
            typeof(double),
            typeof(DrawnView),
            0.0,
            propertyChanged: RedrawCanvas);

        public double Value1
        {
            get { return (double)GetValue(Value1Property); }
            set { SetValue(Value1Property, value); }
        }

        public static readonly BindableProperty Value2Property = BindableProperty.Create(
            nameof(Value2),
            typeof(double),
            typeof(DrawnView),
            0.0,
            propertyChanged: RedrawCanvas);

        public double Value2
        {
            get { return (double)GetValue(Value2Property); }
            set { SetValue(Value2Property, value); }
        }

        public static readonly BindableProperty Value3Property = BindableProperty.Create(
            nameof(Value3),
            typeof(double),
            typeof(DrawnView),
            0.0,
            propertyChanged: RedrawCanvas);

        public double Value3
        {
            get { return (double)GetValue(Value3Property); }
            set { SetValue(Value3Property, value); }
        }

        public static readonly BindableProperty Value4Property = BindableProperty.Create(
            nameof(Value4),
            typeof(double),
            typeof(DrawnView),
            0.0,
            propertyChanged: RedrawCanvas);

        public double Value4
        {
            get { return (double)GetValue(Value4Property); }
            set { SetValue(Value4Property, value); }
        }

        private bool _FocusLocked;

        public bool FocusLocked
        {
            get { return _FocusLocked; }
            set
            {
                if (_FocusLocked != value)
                {
                    _FocusLocked = value;
                    OnPropertyChanged();
                }
            }
        }

        public event EventHandler<FocusedItemChangedArgs> FocusedItemChanged;

        public class FocusedItemChangedArgs : EventArgs
        {
            public FocusedItemChangedArgs(SkiaControl item, bool isFocused)
            {
                Item = item;
                IsFocused = isFocused;
            }

            public bool IsFocused { get; set; }
            public SkiaControl Item { get; set; }
        }

        /// <summary>
        /// Internal call by control, after reporting will affect FocusedChild but will not get FocusedItemChanged as it was its own call
        /// </summary>
        /// <param name="listener"></param>
        private bool _reportingFocus;

        public void ReportFocus(ISkiaGestureListener value, ISkiaGestureListener setter = null)
        {
            if (_reportingFocus || FocusLocked)
                return;
            if (value == _focusedChild)
            {
                NoteFocusRequest(value); // asked again for the control that has it: still the app's choice
                return;
            }

            System.Diagnostics.Debug.WriteLine($"[Canvas] ReportFocus {value} from {setter}");

            _reportingFocus = true;
            try
            {
                // Ask the new target FIRST: focus MOVES only to a control that accepts it. A tap on a
                // non-focusable control (send button, shape) must not disturb the current focus —
                // unfocusing the editor before asking would close the keyboard on every button tap.
                // Explicit null = clear focus (tap on empty space, programmatic unfocus) — proceeds.
                if (value != null)
                {
                    var accept = value == setter || value.SetFrameworkFocus(true);
                    if (!accept)
                        return; // consumer doesn't take focus -> current focus stays put
                }

                if (_focusedChild != null)
                {
                    Debug.WriteLine($"[UNFOCUSED] DrawnView ReportFocus to {_focusedChild} will go to {value}");
                    _focusedChild.SetFrameworkFocus(false);
                    FocusedItemChanged?.Invoke(this, new(_focusedChild as SkiaControl, false));
                }

                _focusedChild = value;
                NoteFocusRequest(value);
                Debug.WriteLine($"[FOCUSED] DrawnView ReportFocus to {_focusedChild}");

                if (value != null)
                {
                    FocusedItemChanged?.Invoke(this, new(value as SkiaControl, true));
                }
                else
                {
                    //with delay maybe some other control will focus itself in that time
                    ResetFocusWithDelay(150);
                }

                OnPropertyChanged(nameof(FocusedChild));
            }
            finally
            {
                _reportingFocus = false;
            }
        }

        // Counts the focus requests that put the keyboard on a control (FocusedChild, a field focusing itself), with the
        // last one: a popup closing after one does not give the focus back to its opener (drawnui-cross 6ct).
        internal int FocusRequestSerial;
        internal SkiaControl FocusRequested;

        private void NoteFocusRequest(ISkiaGestureListener value)
        {
            if (value is SkiaControl control)
            {
                FocusRequestSerial++;
                FocusRequested = control;
            }
        }

        private RestartingTimer<object> _timerResetFocus;

        public void ResetFocusWithDelay(int ms)
        {
            if (_timerResetFocus == null)
            {
                _timerResetFocus = new(TimeSpan.FromMilliseconds(ms), (arg) =>
                {
                    // a drawn node holding keyboard focus (Tab out of an editor) keeps the keyboard on the canvas
                    if (FocusedChild == null && KeyboardFocusNode == null)
                    {
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            try
                            {
#if WINDOWS
                                // only an editor's text box still holding the keyboard is cleared: focus that already
                                // moved on (Tab to the canvas or past the last node to the next element) stays
                                if (NativeInputHasFocus())
                                    Super.SetFocus(IntPtr.Zero); // Removes focus from all
#elif ANDROID
                                ResetFocus();
#elif BROWSER
                                 
#else
#if IOS || MACCATALYST
                                // a text input outside this canvas holds the keyboard (an editor in another Canvas
                                // took it, which is why this canvas lost its focused child): it is not ours to close
                                if (DrawnUi.Draw.SkiaEditor.TextInputHoldsKeyboardOutside(Handler?.PlatformView as UIKit.UIView))
                                    return;
#endif
                                this.Focus();
                                TouchEffect.CloseKeyboard();
#endif
                            }
                            catch (Exception e)
                            {
                                Super.Log(e);
                            }
                        });
                    }
                });
                _timerResetFocus.Start(null);
            }
            else
            {
                _timerResetFocus.Restart(null);
            }
        }

        /// <summary>
        /// Is set upon the consumer of the DOWN gesture. Calls ReportFocus methos when set.
        /// </summary>
        public ISkiaGestureListener FocusedChild
        {
            get { return _focusedChild; }
            set { ReportFocus(value); }
        }

        ISkiaGestureListener _focusedChild;
        private ISkiaDrawable _canvasView;
        private bool _wasBusy;

        /// <summary>
        /// 
        /// </summary>
        [Obsolete("Used by Update() when Super.UseLegacyLoop is True")]
        protected void InvalidateCanvas()
        {
            IsDirty = true;

            if (CanvasView == null)
            {
                return;
            }

            //sanity check
            var widthPixels = (int)CanvasView.CanvasSize.Width;
            var heightPixels = (int)CanvasView.CanvasSize.Height;
            if (widthPixels > 0 && heightPixels > 0)
            {
#if ANDROID || WINDOWS
                if (NeedCheckParentVisibility)
                    CheckElementVisibility(this);
                Continue();

#else
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    try
                    {
                        if (NeedCheckParentVisibility)
                            CheckElementVisibility(this);
                        Continue();
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine(e);
                    }
                });
#endif

                void Continue()
                {
                    if (CanvasView != null)
                    {
                        if (CanDraw && !CanvasView.IsDrawing && !_isWaiting) //passed checks //
                        {
                            _wasBusy = false;
                            _isWaiting = true;
                            InvalidatedCanvas++;
                            MainThread.BeginInvokeOnMainThread(async () =>
                            {
                                try
                                {
                                    //avoid blocking ui thread
                                    //await Task.Yield();

                                    CanvasView
                                        ?.Update(); //very rarely could throw on windows here if maui destroys view when navigating, so we secured with try-catch
                                }
                                catch (Exception e)
                                {
                                    Super.Log(e);
                                }
                                finally
                                {
                                    _isWaiting = false;
                                    if (_wasBusy)
                                    {
                                        Update();
                                    }
                                }
                            });
                            return;
                        }
                        else
                        {
                            _wasBusy = true;
                        }
                    }
                }
            }
        }

        protected override void OnParentSet()
        {
            base.OnParentSet();

            NeedCheckParentVisibility = true;
        }


        private bool needMeasure = true;
        private Guid _destroyed;

        private void OnParentVisibilityCheck(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName ==
                nameof(IsVisible)) // || e.PropertyName == nameof(Frame) || e.PropertyName == nameof(Parent))
            {
                _visibilityParent.PropertyChanged -= OnParentVisibilityCheck;
                NeedCheckParentVisibility = true;

                //Debug.WriteLine($"[DrawnView OnParentVisibilityCheck {Tag}]");
#if IOS || MACCATALYST
                Update();
#endif
            }
        }

        public bool GetIsVisibleWithParent(VisualElement element)
        {
            if (element != null)
            {
                //if (!element.IsVisible)
                {
                    if (element is not DrawnView)
                    {
                        if (_visibilityParent != null)
                            _visibilityParent.PropertyChanged -= OnParentVisibilityCheck;

                        _visibilityParent = element;
                        _visibilityParent.PropertyChanged += OnParentVisibilityCheck;
                        element.PropertyChanged += OnParentVisibilityCheck;
                    }

                    if (!element.IsVisible)
                        return false;
                }

                if (this != element)
                {
                    if (element.Frame.Width >= 0 && element.Frame.Height >= 0)
                    {
                        //if (!this.Frame.IntersectsWith(element.Frame))
                        //{
                        //    return false;
                        //}
                    }
                }

                if (element.Parent is VisualElement visualParent)
                {
                    return GetIsVisibleWithParent(visualParent);
                }
            }

            return true;
        }

#if !ONPLATFORM
        public void CheckElementVisibility(VisualElement element)
        {
            NeedCheckParentVisibility = false;
        }

        protected virtual void OnSizeChanged()
        {
        }
#endif

        public virtual void ClipSmart(SKCanvas canvas, SKPath path,
            SKClipOperation operation = SKClipOperation.Intersect)
        {
            canvas.ClipPath(path, operation, false);
        }
    }
}
