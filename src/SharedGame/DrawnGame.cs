using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DrawnUi.Draw;

namespace DrawnUi.Gaming
{
    /// <summary>
    /// Base class for implementing a game. StartLoop, StopLoop, override GameLoop(..) etc.
    /// </summary>
    /// <summary>
    /// What a game loop does while its canvas draws no frames, see <see cref="DrawnGame.AllowInBackground"/>.
    /// </summary>
    public enum InBackground
    {
        /// <summary>The loop rests while nothing is drawn.</summary>
        None,

        /// <summary>The loop keeps ticking while nothing is drawn; nothing is laid out or drawn meanwhile.</summary>
        Loop,
    }

    public partial class DrawnGame : SkiaLayout, IGame
    {

        /// <summary>
        /// Can disable frame time interpolator
        /// </summary>
#if ANDROID || OPENTK || BROWSER
        public static bool FrameInterpolatorDisabled { get; set; } = true;
#else
        public static bool FrameInterpolatorDisabled { get; set; }
#endif


        private ActionOnTickAnimator _appLoop;
        protected long LastFrameTimeNanos;

        public DrawnGame()
        {
            Super.Log("****************** GAME CREATED **********************");

            // keys only while the game is on a canvas; the game is held weakly, a removed one is collected
            KeyboardManager.Subscribe(this, key => OnKeyboardDownEvent(this, key), key => OnKeyboardUpEvent(this, key));
        }

        public override void OnDisposing()
        {
            KeyboardManager.Unsubscribe(this);
            _background?.Dispose();
            _background = null;

            base.OnDisposing();
        }

        protected virtual void OnResumed()
        {
        }

        protected virtual void OnPaused()
        {
        }

        /// <summary>
        /// Override this for your game. `deltaSeconds` is time elapsed between the previous frame and this one 
        /// </summary>
        /// <param name="deltaSeconds"></param>
        public virtual void GameLoop(float deltaSeconds)
        {
        }

        /// <summary>
        /// Stops game loop
        /// </summary>
        public virtual void StopLoop()
        {
            _appLoop?.Stop();
            UpdateBackground();
        }

        /// <summary>
        /// Starts game loop
        /// </summary>
        /// <param name="delayMs"></param>
        public void StartLoop(int delayMs = 0)
        {
            if (_appLoop == null)
            {
                _appLoop = new(this, OnFrameTick);
            }

            Trace.WriteLine("****************** GAMELOOP STARTED **********************");
            _appLoop.Start(delayMs);
            UpdateBackground();
        }

        private InBackground _allowInBackground;

        /// <summary>
        /// What the game loop does while its canvas draws no frames (a minimized window, a hidden browser tab, an app
        /// in the background). <see cref="InBackground.None"/> (default): the loop rests with the frames.
        /// <see cref="InBackground.Loop"/>: the loop keeps ticking at the display's rate with the real time between
        /// ticks, so an emulator or a game's music keeps going; nothing is drawn, and the first frame after the window
        /// shows again draws the current state. Phones stop a backgrounded app unless the app declares a background
        /// mode of its own (iOS audio background mode, an Android foreground service); a hidden browser tab ticks at
        /// full rate while the page plays sound.
        /// </summary>
        public InBackground AllowInBackground
        {
            get => _allowInBackground;
            set
            {
                if (_allowInBackground != value)
                {
                    _allowInBackground = value;
                    UpdateBackground();
                }
            }
        }

        // no frame for this long while the loop runs: the canvas draws no frames, the background ticks take over
        const long BackgroundAfterNanos = 100_000_000;
        const int BackgroundCheckMs = 100;
        const int BackgroundTickMs = 16;

        private readonly object _tickLock = new();
        private System.Threading.Timer _background;
        private bool _backgroundTicking;
        private long _lastFrameNanos, _lastTickNanos; // real time of the last frame tick and of the last tick of any kind

        private void OnFrameTick(long frameTimeNanos)
        {
            lock (_tickLock)
            {
                _lastFrameNanos = _lastTickNanos = SkiaControl.GetNanoseconds();
                if (_backgroundTicking)
                {
                    _backgroundTicking = false;
                    _background?.Change(BackgroundCheckMs, BackgroundCheckMs);
                }
                GameTick(frameTimeNanos);
            }
        }

        private void UpdateBackground()
        {
            lock (_tickLock)
            {
                var wanted = AllowInBackground == InBackground.Loop && _appLoop != null && _appLoop.IsRunning;
                if (!wanted)
                {
                    _background?.Dispose();
                    _background = null;
                    _backgroundTicking = false;
                    return;
                }
                if (_background == null)
                {
                    _lastFrameNanos = _lastTickNanos = SkiaControl.GetNanoseconds();
                    _background = new System.Threading.Timer(OnBackgroundTimer, null, BackgroundCheckMs, BackgroundCheckMs);
                }
            }
        }

        private void OnBackgroundTimer(object state)
        {
            lock (_tickLock)
            {
                if (_background == null || IsDisposed)
                    return;
                var now = SkiaControl.GetNanoseconds();
                if (now - _lastFrameNanos < BackgroundAfterNanos)
                    return;
                if (!_backgroundTicking)
                {
                    _backgroundTicking = true;
                    _background.Change(BackgroundTickMs, BackgroundTickMs);
                }
                // the frame clock may count from another origin: advance the game's own time by the real time passed
                var elapsed = now - _lastTickNanos;
                _lastTickNanos = now;
                GameTick(LastFrameTimeNanos + elapsed);
            }
        }

        protected FrameTimeInterpolator FrameTimeInterpolator = new();

        /// <summary>
        /// Internal, use override GameLoop for your game.
        /// </summary>
        /// <param name="frameTimeNanos"></param>
        protected virtual void GameTick(long frameTimeNanos)
        {
            // Incoming frameTime is in nanoseconds
            // Calculate delta time in seconds for later use
            float deltaSeconds = (frameTimeNanos - LastFrameTimeNanos) / 1_000_000_000.0f;

            // Use stable time
            if (!DrawnGame.FrameInterpolatorDisabled)
                deltaSeconds = FrameTimeInterpolator.GetDeltaTimeFromDelta(deltaSeconds);

            LastFrameTimeNanos = frameTimeNanos;

            GameLoop(deltaSeconds);
        }

        private bool _IsPaused;

        public bool IsPaused
        {
            get { return _IsPaused; }
            set
            {
                if (_IsPaused != value)
                {
                    _IsPaused = value;
                    OnPropertyChanged();
                }
            }
        }

        public void Pause()
        {
            IsPaused = true;
            OnPaused();
        }

        public void Resume()
        {
            LastFrameTimeNanos = SkiaControl.GetNanoseconds();
            IsPaused = false;
            OnResumed();
        }
      
    }
}
