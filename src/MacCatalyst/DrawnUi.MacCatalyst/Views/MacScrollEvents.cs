using System.Runtime.InteropServices;
using DrawnUi.Draw;
using ObjCRuntime;

namespace DrawnUi.Apple;

/// <summary>
/// The scroll events of the app as macOS sends them, with its own coasting after a trackpad swipe. UIKit passes on neither the
/// coasting nor fingers that only touch the trackpad to stop it, so they are read with an app-wide AppKit event monitor.
/// </summary>
internal static unsafe class MacScrollEvents
{
    private const string ObjC = "/usr/lib/libobjc.dylib";
    private const ulong ScrollWheelMask = 1UL << 22; // NSEventMaskScrollWheel
    private const nuint PhaseBegan = 0x1;
    private const nuint PhaseMayBegin = 0x20;

    private static IntPtr _monitor;
    private static long _coastedAt = -10000;
    private static bool _coastingStopped;

    /// <summary>Points moved (dx, dy; positive toward the start of the content) and whether they are trackpad points or wheel lines.</summary>
    public static event Action<double, double, bool>? Scrolled;

    /// <summary>
    /// A click: ends the coasting. True when a list was coasting until this moment, also when the fingers of this very click
    /// stopped it by landing on the trackpad.
    /// </summary>
    public static bool StopCoasting()
    {
        var coasting = MonotonicTime.Ms - _coastedAt < 250;
        _coastingStopped = true;
        _coastedAt = -10000;
        return coasting;
    }

    /// <summary>Starts listening, once per app.</summary>
    public static void Ensure()
    {
        if (_monitor != IntPtr.Zero)
            return;

        delegate* unmanaged<IntPtr, IntPtr, IntPtr> trampoline = &OnEvent;
        // NSEvent (NSEvent), spelled out: looking it up by the method's name fails in a fully trimmed app
        using var block = new BlockLiteral(trampoline, null, "@@?@");
        _monitor = SendAddMonitor(Class.GetHandle("NSEvent"),
            Selector.GetHandle("addLocalMonitorForEventsMatchingMask:handler:"), ScrollWheelMask, &block);
    }

    [UnmanagedCallersOnly]
    private static IntPtr OnEvent(IntPtr block, IntPtr nsEvent)
    {
        try
        {
            var phase = SendUInt(nsEvent, Selector.GetHandle("phase"));
            var coasting = SendUInt(nsEvent, Selector.GetHandle("momentumPhase")) != 0;
            if ((phase & (PhaseBegan | PhaseMayBegin)) != 0)
                _coastingStopped = false; // a new scroll

            var dx = SendDouble(nsEvent, Selector.GetHandle("scrollingDeltaX"));
            var dy = SendDouble(nsEvent, Selector.GetHandle("scrollingDeltaY"));
            if ((dx != 0 || dy != 0) && !(coasting && _coastingStopped))
            {
                if (coasting)
                    _coastedAt = MonotonicTime.Ms;
                Scrolled?.Invoke(dx, dy, SendBool(nsEvent, Selector.GetHandle("hasPreciseScrollingDeltas")) != 0);
            }
        }
        catch (Exception e)
        {
            Super.Log(e);
        }

        return nsEvent; // the event goes on as usual
    }

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern double SendDouble(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nuint SendUInt(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern byte SendBool(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendAddMonitor(IntPtr receiver, IntPtr selector, ulong mask, BlockLiteral* handler);
}
