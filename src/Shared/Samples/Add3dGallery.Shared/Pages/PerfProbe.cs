using System.Diagnostics;

namespace Add3dGallery;

/// <summary>
/// Measures the gallery in the browser, results in the console. Address options:
/// <c>?perf</c> = the top of the page at rest, <c>?perf=scroll</c> = the page scrolled down at a steady 600 pt/s,
/// <c>?perf=list</c> = the 3D product list scrolled, <c>?perf=mobs</c> = 100 mobs on the field, scrolled to it
/// (<c>?perf=mobsdrawn</c>: the same in the Drawn look, <c>?perf=mobs0</c>: the same place with no mobs),
/// <c>?perf=city</c> / <c>?perf=sunset</c> (or slots, lights, studio, street, glow, motion, crowd) = that screen of the Scenes tab, measured once its model is read,
/// <c>?perf=wetstreet</c> = the Wet street screen of the Scenes tab; settings after a colon, <c>?perf=wetstreet:spots=0,fade=0.3,steam=0,freeze=1,seconds=60</c>,
/// <c>?perf=globe</c> = the turning globe with its pins at the top (<c>?perf=globechip</c>: with a pin's name chip open; <c>globechipraw</c>: the chip drawn live, not cached).
/// Per frame: the CPU time of drawing (canvas WillDraw to WasDrawn: layout, drawing, the 3D GL calls; Skia's GPU flush
/// comes after it), the managed bytes allocated on the UI thread from one frame to the next, and the frame interval.
/// Wet street: the clock starts when the street's first frame is drawn; the time from page load to it and its length are printed on their own.
/// 2 s warm-up, then 5 s of frames (Wet street: <c>seconds</c>): median, p99, frames over 12 ms, allocations per frame, gen-0 collections.
/// </summary>
public static class PerfProbe
{
    const double WarmupSeconds = 2;

    /// <summary>How long frames are measured; a longer run shows what a scene settles to.</summary>
    internal static double MeasureSeconds = 5;

    static readonly double[] Draw = new double[16384], Alloc = new double[16384], At = new double[16384];
    static int _count;
    static long _start, _frameStart, _first, _last, _lastAlloc;
    static int _gcAtFirst;
    static DrawnView _canvas;
    static GalleryPage _page;
    static string _mode;
    /// <summary>Until this says the scene has drawn, the clock waits (null = it runs).</summary>
    static Func<bool> _waitFor;

    /// <param name="query">The address's query string; the word after <c>perf=</c> picks the run.</param>
    public static void Start(GalleryPage page, string query)
    {
        _page = page;
        var at = query.IndexOf("perf=", StringComparison.OrdinalIgnoreCase);
        _mode = at < 0 ? "rest" : query[(at + 5)..].Split('&')[0].ToLowerInvariant();
        if (_mode is "mobs" or "mobsdrawn" or "mobsao" or "campfire")
            page.SetMobs(100);
        // the mobs walking through the campfire: two particle kinds, flames and smoke
        if (_mode == "campfire")
            page.SetWeather(4);
        // the same place with an empty field: what the page around the mobs costs
        if (_mode == "mobs0")
            page.SetMobs(0);
        if (_mode == "mobsdrawn")
            page.SetDrawnMobs(true);
        // ambient occlusion on, as the field's Ambient occlusion button turns it on
        if (_mode == "mobsao")
            page.SetAmbientOcclusion(true);
        Later(TimeSpan.FromMilliseconds(1500), Attach);
    }

    /// <summary>
    /// <c>?perf=tour</c>: the page moves down one screen every 3 s, then shows the Boss tab, so a capture of each step
    /// shows every section as a visitor sees it (no measurement). Each step is announced in the console.
    /// </summary>
    static void Tour(int step)
    {
        var at = _page.ProbeTourStep(step);
        if (at == "end")
        {
            // the last stop: the Boss fight tab, then back to the gallery
            IDrawnBase parent = _page.Parent;
            while (parent is SkiaControl control && parent is not GalleryRoot)
                parent = control.Parent;
            if (parent is GalleryRoot root)
            {
                root.ProbeShow(1);
                Console.WriteLine($"[tour] step {step} boss");
                Later(TimeSpan.FromSeconds(3), () =>
                {
                    root.ProbeShow(0);
                    Console.WriteLine($"[tour] step {step + 1} end");
                });
                return;
            }
        }
        Console.WriteLine($"[tour] step {step} {at}");
        if (at != "end")
            Later(TimeSpan.FromSeconds(3), () => Tour(step + 1));
    }

    /// <summary>
    /// Runs a step of the probe after <paramref name="delay"/> where a visitor's tap runs: before a frame, on the thread
    /// that draws it. A step that throws says so.
    /// </summary>
    static void Later(TimeSpan delay, Action step) =>
        Tasks.StartDelayed(delay, () =>
        {
            void Run()
            {
                try
                {
                    step();
                }
                catch (Exception e)
                {
                    Console.WriteLine($"[perf] {_mode}: ERROR, a probe step failed: {e}");
                }
            }

            // no canvas yet: only Attach waits here, and it looks for one
            if (_page.Superview == null)
                MainThread.BeginInvokeOnMainThread(Run);
            else
                _page.SafeAction(Run);
        });

    static void Attach()
    {
        if (_page.Superview is not DrawnView canvas)
        {
            Later(TimeSpan.FromMilliseconds(500), Attach);
            return;
        }
        _canvas = canvas;
        if (_mode == "globetaps")
        {
            GlobeTaps();
            return;
        }
        if (_mode == "tour")
        {
            Tour(0);
            return;
        }
        if (_mode.StartsWith("wetstreet"))
        {
            IDrawnBase parent = _page.Parent;
            while (parent is SkiaControl control && parent is not GalleryRoot)
                parent = control.Parent;
            var colon = _mode.IndexOf(':');
            var scenes = ((GalleryRoot)parent).ProbeScenes("Wet street");
            var load = Stopwatch.GetTimestamp();
            scenes.ProbeWetStreet(colon < 0 ? "" : _mode[(colon + 1)..]);
            _waitFor = () => scenes.ProbeWetDrawn;
            Measure(canvas, load);
            return;
        }
        // Repeat the same seeded 5,000-barrel yard with each submission path.
        var crowd = _mode is "crowd-instanced" or "crowd-auto" or "crowd-individual";
        if (crowd || _mode.StartsWith("city-") || _mode is "city" or "sunset" or "cityplussunset" or "slots" or "lights" or "studio" or "street" or "glow" or "motion" or "crowd")
        {
            IDrawnBase parent = _page.Parent;
            while (parent is SkiaControl control && parent is not GalleryRoot)
                parent = control.Parent;
            // cityplussunset: the City shown and read first, then the Sunset measured (a visitor's tab switch)
            // city-<stage>: the City with one stage off (noshadow, nofog, noaa, notone, half), to find where its frame goes
            var tweak = _mode.StartsWith("city-") ? _mode[5..] : null;
            var first = _mode == "cityplussunset" || tweak != null ? "city" : _mode;
            var scenes = ((GalleryRoot)parent).ProbeScenes(crowd ? "crowd" : first);
            if (crowd)
                scenes.ProbeCrowd(_mode);
            // the city is 15 MB from the web: measured once it is read and drawn
            void Wait()
            {
                if (!scenes.ProbeReady)
                {
                    Later(TimeSpan.FromMilliseconds(500), Wait);
                    return;
                }
                if (first != "sunset" && _mode == "cityplussunset")
                {
                    first = "sunset";
                    Later(TimeSpan.FromSeconds(2), () =>
                    {
                        scenes.ProbeShow("sunset");
                        Wait();
                    });
                    return;
                }
                if (tweak != null)
                    scenes.ProbeCity(tweak);
                Measure(canvas);
            }
            Wait();
            return;
        }
        if (_mode is "mobs" or "mobsdrawn" or "mobsao" or "mobs0" or "campfire")
            _page.ProbeScroll(false, -1);
        else if (_mode is "globe" or "globechip" or "globechipraw")
        {
            GalleryPage.ProbeChipsUncached = _mode == "globechipraw";
            _page.ProbeShowGlobe(_mode != "globe");
        }
        else if (_mode is not ("rest" or "scroll" or "list"))
        {
            // never the numbers of another page under the name that was asked for
            Console.WriteLine($"[perf] ERROR, no page {_mode}");
            return;
        }
        Measure(canvas);
    }

    static void Measure(DrawnView canvas, long loadedAt = 0)
    {
        _start = loadedAt != 0 ? loadedAt : Stopwatch.GetTimestamp();
        canvas.WillDraw += OnWillDraw;
        canvas.WasDrawn += OnWasDrawn;
        Console.WriteLine($"[perf] {_mode}: {WarmupSeconds} s warm-up, {MeasureSeconds} s of frames");
        // A page at rest draws no frames: the probe's finger moves on every frame tick, as a hand would.
        if (_mode is "scroll" or "list")
            new ActionOnTickAnimator(_page, _ => _canvas.Update()).Start();
        if (_waitFor == null)
            SayIfNothingDraws();
        else
            Later(TimeSpan.FromSeconds(20), () =>
            {
                if (_waitFor != null)
                    Console.WriteLine($"[perf] {_mode}: the scene has not drawn yet");
            });
    }

    /// <summary>A page at rest is right to draw nothing: says so instead of waiting for frames that never come.</summary>
    static void SayIfNothingDraws() =>
        Later(TimeSpan.FromSeconds(WarmupSeconds + MeasureSeconds + 0.5), () =>
        {
            if (_count == 0)
                Console.WriteLine($"[perf] {_mode}: frames 0, nothing drew in {MeasureSeconds} s");
        });

    /// <summary>
    /// globetaps: the globe at the top, then batches of taps on the city list (1, 5, 10, 20, 40 in all, a tap every
    /// 0.7 s); after each batch 2 s of frames: FPS, draw median, and the canvas's running animators.
    /// </summary>
    static void GlobeTaps()
    {
        _page.ProbeShowGlobe();
        var frames = new List<double>();
        long start = 0, frameStart = 0;
        var measuring = false;
        _canvas.WillDraw += (_, _) => frameStart = Stopwatch.GetTimestamp();
        _canvas.WasDrawn += (_, _) =>
        {
            if (measuring && frameStart != 0)
                frames.Add(Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds);
        };
        int[] batches = { 1, 5, 10, 20, 40 };
        var taps = 0;
        var batch = 0;
        void Next()
        {
            if (batch >= batches.Length)
            {
                Console.WriteLine("[perf] globetaps done");
                return;
            }
            if (taps < batches[batch])
            {
                _page.ProbeTapCity(taps);
                taps++;
                Later(TimeSpan.FromMilliseconds(700), Next);
                return;
            }
            frames.Clear();
            start = Stopwatch.GetTimestamp();
            measuring = true;
            Later(TimeSpan.FromSeconds(2), () =>
            {
                measuring = false;
                var f = frames.ToArray();
                Array.Sort(f);
                var fps = f.Length / Stopwatch.GetElapsedTime(start).TotalSeconds;
                Console.WriteLine($"[perf] globetaps after {taps} taps: {fps:0.0} FPS, draw median {(f.Length > 0 ? f[f.Length / 2] : 0):0.00} ms, animators {_canvas.AnimatingControls.Count}, {_page.ProbeGlobeCounts()}");
                batch++;
                Next();
            });
        }
        Later(TimeSpan.FromSeconds(2), Next);
    }

    static void OnWillDraw(object sender, SkiaDrawingContext ctx)
    {
        _frameStart = Stopwatch.GetTimestamp();
        var since = Stopwatch.GetElapsedTime(_start, _frameStart).TotalSeconds;
        // Steady scrolling from the end of the warm-up: 600 points a second, 10 per frame at 60 FPS.
        if (since >= WarmupSeconds && _mode is "scroll" or "list")
            _page.ProbeScroll(_mode == "list", (float)(since - WarmupSeconds) * 600);
        // The page's end, held on every frame: sections below may still be measured after the first jump (a software
        // GL driver draws only a few frames during the warm-up).
        else if (_mode is "mobs" or "mobsdrawn" or "mobsao" or "mobs0")
            _page.ProbeScroll(false, -1);
    }

    static void OnWasDrawn(object sender, SkiaDrawingContext ctx)
    {
        var now = Stopwatch.GetTimestamp();
        var alloc = GC.GetAllocatedBytesForCurrentThread();
        if (_waitFor != null)
        {
            _lastAlloc = alloc;
            if (_frameStart == 0 || !_waitFor())
                return;

            Console.WriteLine($"[perf] {_mode}: first frame of the scene {Stopwatch.GetElapsedTime(_start, _frameStart).TotalMilliseconds:0} ms after page load, {Stopwatch.GetElapsedTime(_frameStart, now).TotalMilliseconds:0} ms long");
            _waitFor = null;
            _start = now;
            SayIfNothingDraws();
            return;
        }

        var since = Stopwatch.GetElapsedTime(_start, now).TotalSeconds;
        if (since < WarmupSeconds || _frameStart == 0)
        {
            _lastAlloc = alloc;
            return;
        }
        if (since < WarmupSeconds + MeasureSeconds)
        {
            if (_count == 0)
            {
                _first = now;
                _gcAtFirst = GC.CollectionCount(0);
            }
            _last = now;
            if (_count < Draw.Length)
            {
                Draw[_count] = Stopwatch.GetElapsedTime(_frameStart, now).TotalMilliseconds;
                At[_count] = since - WarmupSeconds;
                Alloc[_count] = alloc - _lastAlloc;
                _count++;
            }
            _lastAlloc = alloc;
            return;
        }
        _canvas.WillDraw -= OnWillDraw;
        _canvas.WasDrawn -= OnWasDrawn;
        // nothing drew in the run (said so above): no numbers
        if (_count == 0)
            return;
        var draw = Draw.AsSpan(0, _count).ToArray();
        var alloc2 = Alloc.AsSpan(0, _count).ToArray();
        var over = draw.Count(x => x > 12);
        // The three slowest frames and when they came (seconds into the measured run): one-time costs show here.
        var slowest = string.Join(", ", Enumerable.Range(0, _count).OrderByDescending(i => Draw[i]).Take(3).Select(i => $"{Draw[i]:0.0} ms at {At[i]:0.00} s"));
        Array.Sort(draw);
        Array.Sort(alloc2);
        var fps = (_count - 1) / Stopwatch.GetElapsedTime(_first, _last).TotalSeconds;
        Console.WriteLine($"[perf] {_mode}: frames {_count}, {fps:0.0} FPS, draw median {draw[_count / 2]:0.00} ms, p99 {draw[(int)(_count * 0.99)]:0.00} ms, max {draw[^1]:0.00} ms, over 12 ms {over}, alloc/frame median {alloc2[_count / 2] / 1024:0.0} KB, p99 {alloc2[(int)(_count * 0.99)] / 1024:0.0} KB, GC {GC.CollectionCount(0) - _gcAtFirst}, slowest {slowest}");
        // What keeps the canvas drawing: every animator still registered, with the control it animates.
        Console.WriteLine("[perf] animators: " + string.Join("; ", _canvas.AnimatingControls.Values.Select(a =>
            $"{a.GetType().Name} on {a.Parent?.GetType().Name}{(a.Parent is SkiaControl c && !string.IsNullOrEmpty(c.Tag) ? " '" + c.Tag + "'" : "")} running {a.IsRunning} paused {a.IsPaused} deactivated {a.IsDeactivated}")));
    }
}
