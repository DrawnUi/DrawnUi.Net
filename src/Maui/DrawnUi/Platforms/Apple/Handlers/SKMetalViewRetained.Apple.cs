using CoreGraphics;
using Foundation;
using Metal;
using MetalKit;

using UIKit;
using DrawnUi.Draw;

using SkiaSharp.Views.iOS;
 

namespace DrawnUi.Views
{
    /// <summary>
    /// A Metal-backed SkiaSharp view that implements retained rendering
    /// </summary>
    [Register(nameof(SKMetalViewRetained))]
    [DesignTimeVisible(true)]
    public class SKMetalViewRetained : MTKView, IMTKViewDelegate, IComponent
    {
        // for IComponent
#pragma warning disable 67
        private event EventHandler DisposedInternal;
#pragma warning restore 67
        ISite IComponent.Site { get; set; }
        event EventHandler IComponent.Disposed
        {
            add { DisposedInternal += value; }
            remove { DisposedInternal -= value; }
        }

        // ── Shared Metal pipeline ────────────────────────────────────────────────
        // One GRContext, one command queue, one Metal backend context shared across
        // all SKMetalViewRetained instances. Ref-counted: created on first view,
        // destroyed when the last view is disposed.
        private static GRContext _sharedContext;
        private static IMTLCommandQueue _sharedQueue;
        private static GRMtlBackendContext _sharedBackendContext;
        private static GCHandle _sharedQueuePin;
        private static int _sharedContextRefCount;
        private static readonly object _sharedContextLock = new object();

        // ── Per-view state ───────────────────────────────────────────────────────
        private bool _designMode;
        private bool _initialized; // true only if shared ref count was incremented
        private IMTLDevice _device;
        private SKSize _canvasSize;

        // Retained rendering buffer (per-view: each Canvas has its own texture)
        private IMTLTexture _retainedTexture;
        private IMTLTexture _pendingTexture;
        private readonly object _textureSwapLock = new object();
        private volatile bool _swapPending;
        private bool _firstFrame = true;
        private bool _needsFullRedraw = true;

        // CPU Pre-rendering optimization (per-view)
        private SKImage _preRenderedImage;
        private bool _preRenderingAttempted;

        // ── Public surface ───────────────────────────────────────────────────────

        /// <summary>
        /// Gets a value indicating whether the view is using manual refresh mode.
        /// </summary>
        public bool ManualRefresh => Paused && EnableSetNeedsDisplay;

        /// <summary>
        /// Gets the current canvas size.
        /// </summary>
        public SKSize CanvasSize => _canvasSize;

        /// <summary>
        /// Gets the SkiaSharp GRContext used for rendering (shared across all instances).
        /// </summary>
        public GRContext GRContext => _sharedContext;

        /// <summary>
        /// Gets the Metal backend context (shared across all instances).
        /// </summary>
        public GRMtlBackendContext MetalBackend => _sharedBackendContext;

        public IMTLCommandQueue Queue { get; protected set; }

#if DRAWNUI_MACCATALYST

        private static bool IsVirtualDevice => false;

#elif DRAWNUI_IOS

        private static bool IsVirtualDevice => ObjCRuntime.Runtime.Arch == ObjCRuntime.Arch.SIMULATOR;

#else

        private static bool IsVirtualDevice => DeviceInfo.Current.DeviceType == DeviceType.Virtual;

#endif

        // ── Constructors ─────────────────────────────────────────────────────────

        // created in code
        public SKMetalViewRetained()
            : this(CGRect.Empty)
        {
        }

        // created in code
        public SKMetalViewRetained(CGRect frame)
            : base(frame, null)
        {
            Initialize();
        }

        // created in code
        public SKMetalViewRetained(CGRect frame, IMTLDevice device)
            : base(frame, device)
        {
            Initialize();
        }

        // created via designer
        public SKMetalViewRetained(IntPtr p)
            : base(p)
        {
        }

        // created via designer
        public override void AwakeFromNib()
        {
            base.AwakeFromNib();
            Initialize();
        }

        private void Initialize()
        {
            _designMode = ((IComponent)this).Site?.DesignMode == true;

            if (_designMode)
                return;

            _device = Device ?? MTLDevice.SystemDefault;
            if (_device == null)
            {
                Super.Log("Metal is not supported on this device.");
                return;
            }

            // Configure the Metal view
            ColorPixelFormat = MTLPixelFormat.BGRA8Unorm;
            DepthStencilPixelFormat = MTLPixelFormat.Depth32Float_Stencil8;

            nuint sampling = 1;
            if (UIKit.UIDevice.CurrentDevice.CheckSystemVersion(16, 0))
            {
                // Make simulator performant
                if (IsVirtualDevice)
                {
                    DepthStencilStorageMode = MTLStorageMode.Private;
                    sampling = 4;
                }
                else
                {
                    DepthStencilStorageMode = MTLStorageMode.Shared;
                }
            }
            SampleCount = sampling;

            // GPU memory used not only for rendering but could be read by SkiaSharp too
            FramebufferOnly = false;
 
            // Acquire a reference to the shared Metal pipeline.
            // Created on demand by the first view; reused by all subsequent views.
            lock (_sharedContextLock)
            {
                _sharedContextRefCount++;
                _initialized = true;

                if (_sharedContext == null)
                {
                    _sharedQueue = _device.CreateCommandQueue();

#if NET9
                    _sharedBackendContext = new GRMtlBackendContext
                    {
                        Device = _device,
                        Queue = _sharedQueue
                    };

                    // Prevent GC from moving/finalizing the queue while Metal holds raw pointers to it
                    _sharedQueuePin = GCHandle.Alloc(_sharedBackendContext.Queue, GCHandleType.Pinned);
#else
                    _sharedBackendContext = new GRMtlBackendContext
                    {
                        DeviceHandle = _device.Handle,
                        QueueHandle = _sharedQueue.Handle
                    };
#endif

                    //todo if SkiaSharp doesn't throw but just returns null woul need to check logic for _sharedContextRefCount a bit..
                    _sharedContext = GRContext.CreateMetal(_sharedBackendContext);
                }
            }

            Device = _device;
            Queue = _sharedQueue; // MTKView uses the shared queue for drawable presentation
            Delegate = this;

            SyncContentScaleFactor();

            Super.RegisterMetalView(this);

        }

        /// <summary>
        /// Keeps the drawable pixel scale equal to the scale DrawnUi lays out and hit-tests with.
        /// MTKView defaults its ContentScaleFactor to UIScreen.NativeScale, which differs from
        /// UIScreen.Scale on iPhones running Display Zoom ("Larger Text"): the drawable becomes
        /// bounds × ~3.4 while RenderingScale and touch conversion use 3, so content renders
        /// ~15% smaller and every tap lands at ~0.85× of the finger position. Pinning the view to
        /// UIScreen.Scale makes rendering, layout and gestures agree by construction; the system
        /// resamples the layer to native pixels exactly like every other UIKit view in zoomed mode.
        /// Re-applied in MovedToWindow because UIKit may reapply the native value on window attach.
        /// </summary>
        private void SyncContentScaleFactor()
        {
#if IOS || DRAWNUI_IOS
            var scale = UIScreen.MainScreen.Scale;
            if (scale > 0 && ContentScaleFactor != scale)
            {
                ContentScaleFactor = scale;
            }
#endif
        }

        // ── MTKView delegate ─────────────────────────────────────────────────────

        void IMTKViewDelegate.DrawableSizeWillChange(MTKView view, CGSize size)
        {
            if (stopped)
                return;
 

            var newSize = size.ToSKSize();
            _canvasSize = newSize;

            TryCpuPreRendering();

            PrepareNewTexture();

            if (ManualRefresh)
                SetNeedsDisplay();
 
        }

        void IMTKViewDelegate.Draw(MTKView view)
        {

            // No CurrentDrawable here: reading it acquires the next drawable, which BLOCKS until the compositor
            // frees one (about a vsync when frames are back to back). Taken at the top, that wait came BEFORE the
            // render and added to it, so a frame whose wait ran long missed its vsync (iPhone: 17 ms waits in
            // exactly the frames shown one vsync late). Everything below renders into the retained texture, which
            // needs no drawable: the drawable is taken only for the final copy, so the wait overlaps the render.
#if NET9
            if (_designMode || _sharedBackendContext.Queue == null || stopped || Window == null)
                return;
#else
            if (_designMode || _sharedBackendContext.QueueHandle == IntPtr.Zero || stopped || Window == null)
                return;
#endif
            _canvasSize = DrawableSize.ToSKSize();
            if (_canvasSize.Width <= 0 || _canvasSize.Height <= 0)
                return;

            var context = _sharedContext;
            if (context == null)
                return;

            // The GPU still has MaxFramesInFlight of our frames: render nothing and take no drawable this tick.
            // Taking one would block the main thread in nextDrawable until the GPU frees one (seconds of late input
            // on a Mac with heavy 3D). The canvas stays dirty, so the next tick draws the latest state.
            if (Volatile.Read(ref _framesInFlight) >= MaxFramesInFlight)
                return;

            try
            {
                inQueue++;

                // Handle initial frame or ensure texture exists
                if (_firstFrame || _retainedTexture == null)
                {
                    PrepareNewTexture();
                    PerformTextureSwap(); // Immediate swap for first frame
                    _firstFrame = false;
                }

                // Try CPU pre-rendering if not attempted yet
                TryCpuPreRendering();

                // Get current texture (snapshot to avoid changes during rendering)
                IMTLTexture textureToUse;
                lock (_textureSwapLock)
                {
                    // Check for pending texture swap
                    if (_swapPending && _pendingTexture != null)
                    {
                        PerformTextureSwap();
                    }

                    textureToUse = _retainedTexture;
                    if (textureToUse == null)
                    {
                        //prevent mid-frame jank
                        return;
                    }
                }

                // Create Metal texture info and render target (shared by both paths)
#if NET9
                var metalInfo = new GRMtlTextureInfo(textureToUse);

                using var renderTarget = new GRBackendRenderTarget(
                    (int)_canvasSize.Width,
                    (int)_canvasSize.Height,
                    metalInfo);
#else
                var metalInfo = new GRMtlTextureInfo(textureToUse.Handle);

                using var renderTarget = new GRBackendRenderTarget(
                    (int)_canvasSize.Width,
                    (int)_canvasSize.Height,
                    metalInfo);
#endif
                // FAST FIRST FRAME: Use CPU pre-rendered image if available
                // CRITICAL: Check placement - must happen BEFORE normal rendering setup
                if (_preRenderedImage != null)
                {
                    try
                    {
                        // Fast blit: Draw pre-rendered image to texture surface
                        using (var surface = SKSurface.Create(context, renderTarget, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888))
                        {
                            surface.Canvas.DrawImage(_preRenderedImage, 0, 0);
                            surface.Flush();
                        }

                        context.Flush();

                        // Dispose pre-rendered image and clear reference BEFORE returning
                        // This ensures no other frame can see or use this image
                        _preRenderedImage.Dispose();
                        _preRenderedImage = null;

                        _needsFullRedraw = false;

                        //Debug.WriteLine("[SKMetalView] First frame: Used CPU pre-rendered image (fast blit)");

                        // Immediately copy to screen and return - skip normal rendering
                        PresentRetained(textureToUse);

                        return; // CRITICAL: Exit here - do NOT run normal rendering path
                    }
                    catch (Exception ex)
                    {
                        Super.Log($"[SKMetalView] Fast blit failed: {ex.Message}");
                        // If fast path fails, dispose and fall through to normal rendering
                        _preRenderedImage?.Dispose();
                        _preRenderedImage = null;
                    }
                }

                // NORMAL RENDERING PATH
                // Create surface from the render target
                using var surfaceNormal = SKSurface.Create(context, renderTarget, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888);
                using var canvas = surfaceNormal.Canvas;

                // Clear if needed
                if (_needsFullRedraw)
                {
                    canvas.Clear(SKColors.Transparent);
                }

                // Pass surface to user for incremental updates
                var e = new SKPaintMetalSurfaceEventArgs(surfaceNormal, renderTarget, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888);
                OnPaintSurface(e);

                surfaceNormal.Flush();
                context.Flush();

                _needsFullRedraw = false;

                // Copy retained texture to screen
                PresentRetained(textureToUse);
            }
            catch (Exception ex)
            {
                Super.Log($"[SKMetalView] Draw exception: {ex.Message}");
            }
            finally
            {
                inQueue--;
            }
 
        }

        public override void MovedToWindow()
        {
            base.MovedToWindow();
            if (Window == null)
            {
                _preRenderingAttempted = false;
            }
            else
            {
                SyncContentScaleFactor();
            }
        }

        // ── Texture management ───────────────────────────────────────────────────

        /// <summary>
        /// Creates a new texture for future use
        /// </summary>
        private void PrepareNewTexture()
        {
            if (_canvasSize.Width <= 0 || _canvasSize.Height <= 0 || _device == null || stopped)
                return;

            var descriptor = new MTLTextureDescriptor
            {
                TextureType = MTLTextureType.k2D,
                Width = (nuint)_canvasSize.Width,
                Height = (nuint)_canvasSize.Height,
                PixelFormat = ColorPixelFormat,
                Usage = MTLTextureUsage.RenderTarget | MTLTextureUsage.ShaderRead,
                StorageMode = IsVirtualDevice
                    ? MTLStorageMode.Private
                    : MTLStorageMode.Shared,
                SampleCount = 1 //required 1 for skiasharp
            };

            lock (_textureSwapLock)
            {
                // Dispose any existing pending texture
                _pendingTexture?.Dispose();
                _pendingTexture = _device.CreateTexture(descriptor);
                _swapPending = true;
            }
        }

        /// <summary>
        /// Performs the actual texture swap. Must be called within the _textureSwapLock.
        /// </summary>
        private void PerformTextureSwap()
        {
            // This should only be called from within a lock(_textureSwapLock) block
            if (_pendingTexture != null && !stopped)
            {
                _retainedTexture?.Dispose();
                _retainedTexture = _pendingTexture;
                _pendingTexture = null;
                _swapPending = false;
            }
        }

        // ── CPU pre-rendering ────────────────────────────────────────────────────

        /// <summary>
        /// Asked once, when the first picture could be painted ahead of the first frame. False leaves it to that frame.
        /// </summary>
        protected virtual bool CanPreRender() => true;

        /// <summary>
        /// CPU PRE-RENDERING OPTIMIZATION
        /// Performs initial rendering on CPU surface before Metal initializes
        /// This eliminates blank canvas during view initialization
        /// </summary>
        private void TryCpuPreRendering()
        {
            // Skip if already attempted
            if (_preRenderingAttempted || !Super.IsPrerenderingEnabled || stopped)
                return;

            // Skip if dimensions not available yet
            if (_canvasSize.Width <= 0 || _canvasSize.Height <= 0)
            {
                Console.WriteLine($"[SKMetalView] TryCpuPreRendering - Skipped, invalid dimensions ({_canvasSize.Width}x{_canvasSize.Height})");
                return;
            }

            _preRenderingAttempted = true;
            if (!CanPreRender())
                return;

            try
            {
                var imageInfo = new SKImageInfo((int)_canvasSize.Width, (int)_canvasSize.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
                using var softSurface = SKSurface.Create(imageInfo);

                if (softSurface != null)
                {
                    Debug.WriteLine($"[SKMetalView] TryCpuPreRendering - CPU pre-rendering ({_canvasSize.Width}x{_canvasSize.Height})");

                    using (new CanvasRestoreScope(softSurface.Canvas))
                    {
                        // Create dummy renderTarget for CPU rendering (won't be used but required by constructor)
                        // Use a fake Metal texture info
                        var dummyMtlInfo = new GRMtlTextureInfo(IntPtr.Zero);

                        using var dummyRenderTarget = new GRBackendRenderTarget(
                            (int)_canvasSize.Width,
                            (int)_canvasSize.Height,
                            dummyMtlInfo);

                            var e = new SKPaintMetalSurfaceEventArgs(
                            softSurface,
                            dummyRenderTarget,
                            GRSurfaceOrigin.TopLeft,
                            SKColorType.Bgra8888
                        );

                        OnPaintSurface(e);
                    }

                    // Capture pre-rendered result for fast first Metal frame
                    _preRenderedImage = softSurface.Snapshot();
                    Console.WriteLine($"[SKMetalView] TryCpuPreRendering - CPU pre-render complete, snapshot captured");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SKMetalView] TryCpuPreRendering - CPU pre-render failed: {ex.Message}");
                // Dispose if we still have reference
                _preRenderedImage?.Dispose();
                _preRenderedImage = null;
            }

        }

        // ── Paint surface ────────────────────────────────────────────────────────

 
        public event EventHandler<SKPaintMetalSurfaceEventArgs> PaintSurface;

        /// <summary>
        /// Raises the PaintSurface event.
        /// </summary>
        protected virtual void OnPaintSurface(SKPaintMetalSurfaceEventArgs e)
        {
            if (stopped)
            {
                return;
            }
            PaintSurface?.Invoke(this, e);
        }
 

        /// <summary>
        /// Copies the retained texture to the next drawable and presents it. The drawable is acquired HERE, after
        /// the frame was rendered (see the Draw delegate): no drawable (offscreen, timed out) skips the present,
        /// the retained texture keeps the frame for the next draw.
        /// </summary>
        void PresentRetained(IMTLTexture textureToUse)
        {
            var drawable = CurrentDrawable;
            if (drawable?.Texture == null)
                return;

#if NET9
            using IMTLCommandBuffer commandBuffer = _sharedBackendContext.Queue.CommandBuffer();
#else
            using IMTLCommandBuffer commandBuffer = _sharedQueue.CommandBuffer();
#endif
            if (commandBuffer == null)
                return;

            using var blitEncoder = commandBuffer.BlitCommandEncoder;
            blitEncoder.CopyFromTexture(
                textureToUse, 0, 0, new MTLOrigin(0, 0, 0),
                new MTLSize((int)_canvasSize.Width, (int)_canvasSize.Height, 1),
                drawable.Texture, 0, 0, new MTLOrigin(0, 0, 0));
            blitEncoder.EndEncoding();

            // Same queue as the Skia render of this frame, so completion means the whole frame is done.
            Interlocked.Increment(ref _framesInFlight);
            commandBuffer.AddCompletedHandler(_ => Interlocked.Decrement(ref _framesInFlight));
            commandBuffer.PresentDrawable(drawable);
            commandBuffer.Commit();
        }

        const int MaxFramesInFlight = 2;
        int _framesInFlight;

        /// <summary>
        /// Forces the view to redraw its contents.
        /// </summary>
        public void InvalidateSurface()
        {
            if (stopped)
            {
                return;
            }
            SetNeedsDisplay();
        }

        // ── Dispose ──────────────────────────────────────────────────────────────

        bool stopped = false;

        int inQueue = 0;

        protected override void Dispose(bool disposing)
        {
            stopped = true;

            Super.UnregisterMetalView(this);

            if (disposing)
            {
                Tasks.StartDelayed(TimeSpan.FromMilliseconds(50), async () =>
                {
                    while (inQueue > 0)
                    {
                        await Task.Delay(16);
                    }

                    // ── Per-view resources (dispose immediately, no sharing) ──────
                    _preRenderedImage?.Dispose();
                    _preRenderedImage = null;

                    lock (_textureSwapLock)
                    {
                        _retainedTexture?.Dispose();
                        _pendingTexture?.Dispose();
                        _retainedTexture = null;
                        _pendingTexture = null;
                        _swapPending = false;
                    }

                    // ── Shared pipeline (decrement ref count, release when last) ──
                    lock (_sharedContextLock)
                    {
                        if (_initialized)
                        {
                            _initialized = false;
                            _sharedContextRefCount--;

                            if (_sharedContextRefCount == 0 && _sharedContext != null)
                            {
                                // Flush all pending Skia GPU work and release the
                                // GPU resource cache before tearing down the context.
                                _sharedContext.Flush();
                                _sharedContext.PurgeResources();
                                _sharedContext.Dispose();
                                _sharedContext = null;

                                // Release the queue pin, then explicitly dispose the
                                // queue so the ObjC reference count drops to zero.
                                if (_sharedQueuePin.IsAllocated)
                                {
                                    _sharedQueuePin.Free();
                                }
                                (_sharedQueue as IDisposable)?.Dispose();
                                _sharedQueue = null;
                                _sharedBackendContext = default;
                            }
                        }
                    }

                    base.Dispose(disposing);

                    Debug.WriteLine($"[SKMetalView] Disposed!");
                });
            }
        }
    }
}
