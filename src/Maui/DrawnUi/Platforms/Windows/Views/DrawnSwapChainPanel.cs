// Forked from SkiaSharp (MIT, https://github.com/mono/SkiaSharp) SkiaSharp.Views.Windows 4.148:
// the stock AngleSwapChainPanel recreates its EGL surface on every CompositionScaleChanged and sizes it by
// CompositionScale (DPI x ancestor scale transforms), which breaks accelerated canvases under animated
// XAML transforms (popup zoom: half-size buffer, 2x zoomed crop, visual detached from the animation).
// DrawnUi's fork sizes the surface by the real DPI only. Kept as close to upstream as possible.
using System;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using DrawnUi.Views.Gles;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.System.Threading;
using Windows.UI.Core;

namespace DrawnUi.Views;

public class DrawnSwapChainPanel : SwapChainPanel
{
	private static readonly DependencyProperty ProxyVisibilityProperty = DependencyProperty.Register("ProxyVisibility", typeof(Microsoft.UI.Xaml.Visibility), typeof(DrawnSwapChainPanel), new PropertyMetadata(Microsoft.UI.Xaml.Visibility.Visible, OnVisibilityChanged));

	private static readonly bool designMode = Windows.ApplicationModel.DesignMode.DesignModeEnabled;

	private readonly object locker = new object();

	private bool isVisible = true;

	private bool isLoaded;

	private global::DrawnUi.Views.Gles.GlesContext glesContext;

	private IAsyncAction renderLoopWorker;

	private IAsyncAction renderOnceWorker;

	private bool enableRenderLoop;

	private double lastCompositionScaleX;

	private double lastCompositionScaleY;

	private bool pendingSizeChange;

	private bool inFrame;

	private bool frameRequestedInFrame;

	public bool DrawInBackground { get; set; }

	public double ContentsScale { get; private set; }

	public bool EnableRenderLoop
	{
		get
		{
			return enableRenderLoop;
		}
		set
		{
			if (enableRenderLoop != value)
			{
				enableRenderLoop = value;
				UpdateRenderLoop(value);
			}
		}
	}

	public DrawnSwapChainPanel()
	{
		lastCompositionScaleX = CompositionScaleX;
		lastCompositionScaleY = CompositionScaleY;
		glesContext = null;
		renderLoopWorker = null;
		renderOnceWorker = null;
		DrawInBackground = false;
		EnableRenderLoop = false;
		ContentsScale = CompositionScaleX;
		Loaded += OnLoaded;
		Unloaded += OnUnloaded;
		CompositionScaleChanged += OnCompositionChanged;
		SizeChanged += OnSizeChanged;
		Microsoft.UI.Xaml.Data.Binding val = new Microsoft.UI.Xaml.Data.Binding
		{
			Path = new PropertyPath("Visibility"),
			Source = this
		};
		SetBinding(ProxyVisibilityProperty, val);
	}

	public void Invalidate()
	{
		if (!isLoaded || EnableRenderLoop)
		{
			return;
		}
		if (DrawInBackground)
		{
			lock (locker)
			{
				if (renderOnceWorker == null)
				{
					renderOnceWorker = Windows.System.Threading.ThreadPool.RunAsync(RenderOnce);
				}
				return;
			}
		}
		RenderFrame();
	}

	protected virtual void OnRenderFrame(Windows.Foundation.Rect rect)
	{
	}

	protected virtual void OnDestroyingContext()
	{
	}

	private void OnLoaded(object sender, RoutedEventArgs e)
	{
		try
		{
			// Repeated Loaded must keep EGL paired with existing Skia context until Unloaded.
			glesContext ??= new global::DrawnUi.Views.Gles.GlesContext();
		}
		catch (Exception ex)
		{
			Super.Log(ex);
			return;
		}
		isLoaded = true;
		var dpi = RealDpi;
		// Reattachment can change monitors before CompositionScaleChanged arrives.
		// Keep EGL and Skia paired, but rebuild the window surface at its new DPI.
		if (glesContext.HasSurface && (lastCompositionScaleX != dpi || lastCompositionScaleY != dpi))
		{
			pendingSizeChange = true;
			DestroyRenderSurface();
		}
		ContentsScale = dpi;
		lastCompositionScaleX = ContentsScale;
		lastCompositionScaleY = ContentsScale;
		EnsureRenderSurface();
		UpdateRenderLoop(EnableRenderLoop);
		Invalidate();
	}

	private void OnUnloaded(object sender, RoutedEventArgs e)
	{
		// WinUI can deliver stale Unloaded after reattaching this panel during layout.
		// Disposing here would tear down live Skia and EGL contexts under next paint.
		if (IsLoaded) return;
		OnDestroyingContext();
		CompositionScaleChanged -= OnCompositionChanged;
		SizeChanged -= OnSizeChanged;
		UpdateRenderLoop(start: false);
		DestroyRenderSurface();
		isLoaded = false;
		glesContext?.Dispose();
		glesContext = null;
	}

	private static void OnVisibilityChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
	{
		if (d is DrawnSwapChainPanel angleSwapChainPanel && e.NewValue is Microsoft.UI.Xaml.Visibility val)
		{
			angleSwapChainPanel.isVisible = val == Microsoft.UI.Xaml.Visibility.Visible;
			angleSwapChainPanel.UpdateRenderLoop(angleSwapChainPanel.isVisible && angleSwapChainPanel.EnableRenderLoop);
			angleSwapChainPanel.Invalidate();
		}
	}

	/// <summary>
	/// Real display scale for this panel. CompositionScale also folds in ancestor XAML scale transforms
	/// (animated popups, ScaleTo), which must NOT resize the GL surface.
	/// </summary>
	protected double RealDpi => XamlRoot?.RasterizationScale ?? CompositionScaleX;

	private void OnCompositionChanged(SwapChainPanel sender, object args)
	{
		var dpi = RealDpi;
		if (Math.Abs(CompositionScaleX - dpi) > 0.01)
		{
			// ancestor transform in flight: keep the DPI-sized surface, the composition scales the visual
			return;
		}

		if (lastCompositionScaleX != dpi || lastCompositionScaleY != dpi)
		{
			lastCompositionScaleX = dpi;
			lastCompositionScaleY = dpi;
			pendingSizeChange = true;
			ContentsScale = dpi;
			DestroyRenderSurface();
			EnsureRenderSurface();
			Invalidate();
		}
	}

	private void OnSizeChanged(object sender, SizeChangedEventArgs e)
	{
		pendingSizeChange = true;
		EnsureRenderSurface();
		Invalidate();
	}

	private void EnsureRenderSurface()
	{
		if (isLoaded)
		{
			global::DrawnUi.Views.Gles.GlesContext obj = glesContext;
			if ((obj == null || !obj.HasSurface) && ActualWidth > 0.0 && ActualHeight > 0.0)
			{
				SizeChanged -= OnSizeChanged;
				CompositionScaleChanged -= OnCompositionChanged;
				try
				{
					glesContext.CreateSurface(this, null, (float)RealDpi);
				}
				catch (Exception e)
				{
					Super.Log(e);
				}
				SizeChanged += OnSizeChanged;
				CompositionScaleChanged += OnCompositionChanged;
			}
		}
	}

	private void DestroyRenderSurface()
	{
		glesContext?.DestroySurface();
	}

	internal Canvas? OwnerCanvas { get; set; }

	/// <summary>Loaded and sized, but the GPU gave no surface: taller or wider than its largest texture.</summary>
	internal bool HasNoSurface => isLoaded && ActualWidth > 0 && ActualHeight > 0 && glesContext?.HasSurface != true;

	private bool PrepareWindowSurface()
	{
		// Keep existing resize probe for embedded views and workers that cannot read XAML bounds.
		if (DrawInBackground || OwnerCanvas?.IsPageSizedCanvas != true)
		{
			glesContext.SwapBuffers();
			return true;
		}

		var width = Math.Round(ActualWidth * RealDpi);
		var height = Math.Round(ActualHeight * RealDpi);
		if (width <= 0 || height <= 0)
			return false;

		glesContext.GetSurfaceDimensions(out var w, out var h);
		if (w == width && h == height)
			return true;

		// ANGLE normally resizes after presenting. Rebind only the window surface
		// so the first present at this size contains a complete draw.
		if (!glesContext.ReleaseCurrent())
			return glesContext.SwapBuffers();

		DestroyRenderSurface();
		EnsureRenderSurface();
		if (!glesContext.HasSurface)
			return false;

		glesContext.MakeCurrent();
		OpenGles.BindFramebuffer(OpenGles.GL_FRAMEBUFFER, 0);
		(this as SKSwapChainPanelRetained)?.GRContext?.ResetContext();
		glesContext.GetSurfaceDimensions(out w, out h);
		return (w == width && h == height) || glesContext.SwapBuffers();
	}

	private void RenderFrame()
	{
		if (inFrame)
		{
			// asked from inside the frame being drawn (a tap handler run by the drawing changed the window layout):
			// a nested frame would recreate the surfaces the current frame still draws on, so it comes right after
			frameRequestedInFrame = true;
			return;
		}
		if (designMode || !isLoaded || !isVisible)
		{
			return;
		}
		global::DrawnUi.Views.Gles.GlesContext obj = glesContext;
		if (obj == null || !obj.HasSurface)
		{
			return;
		}
		glesContext.MakeCurrent();
		if (pendingSizeChange)
		{
			pendingSizeChange = false;
			if (!EnableRenderLoop && !PrepareWindowSurface())
				return;
		}
		glesContext.GetSurfaceDimensions(out var width, out var height);
		glesContext.SetViewportSize(width, height);
		inFrame = true;
		try
		{
			OnRenderFrame(new Windows.Foundation.Rect(0f, 0f, (float)width, (float)height));
			glesContext?.SwapBuffers();
		}
		finally
		{
			inFrame = false;
		}
		if (frameRequestedInFrame)
		{
			frameRequestedInFrame = false;
			DispatcherQueue?.TryEnqueue(DispatcherQueuePriority.Normal, Invalidate);
		}
	}

	private void UpdateRenderLoop(bool start)
	{
		if (!isLoaded)
		{
			return;
		}
		lock (locker)
		{
			if (start)
			{
				IAsyncAction obj = renderLoopWorker;
				if (obj == null || obj.Status != AsyncStatus.Started)
				{
					renderLoopWorker = Windows.System.Threading.ThreadPool.RunAsync(RenderLoop);
				}
				return;
			}
			IAsyncAction obj2 = renderLoopWorker;
			if (obj2 != null)
			{
				obj2.Cancel();
			}
			renderLoopWorker = null;
		}
	}

	private void RenderOnce(IAsyncAction action)
	{
		if (DrawInBackground)
		{
			RenderFrame();
		}
		else
		{
			var tcsOnce = new TaskCompletionSource();
			DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () => { RenderFrame(); tcsOnce.SetResult(); });
			tcsOnce.Task.Wait();
		}
		lock (locker)
		{
			renderOnceWorker = null;
		}
	}

	private void RenderLoop(IAsyncAction action)
	{
		while (action.Status == AsyncStatus.Started)
		{
			if (DrawInBackground)
			{
				RenderFrame();
				continue;
			}
			TaskCompletionSource tcs = new TaskCompletionSource();
			DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Normal, () =>
			{
				RenderFrame();
				tcs.SetResult();
			});
			tcs.Task.Wait();
		}
	}
}
