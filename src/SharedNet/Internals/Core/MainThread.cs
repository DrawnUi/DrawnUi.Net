using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DrawnUi.Draw;
using DrawnUi.Views;
using SkiaSharp;

namespace DrawnUi
{
    public static class MainThread
    {
        private static Action<Action>? _beginInvokeHandler;
        private static Func<bool>? _isMainThreadHandler;

        public static bool IsMainThread => _isMainThreadHandler?.Invoke() ?? true;

        public static void Configure(Action<Action>? beginInvokeHandler, Func<bool>? isMainThreadHandler = null)
        {
            _beginInvokeHandler = beginInvokeHandler;
            _isMainThreadHandler = isMainThreadHandler;
        }

        public static void Reset()
        {
            _beginInvokeHandler = null;
            _isMainThreadHandler = null;
        }

        public static void BeginInvokeOnMainThread(Action action)
        {
            if (action == null)
                return;

            if (IsMainThread || _beginInvokeHandler == null)
            {
                action();
                return;
            }

            _beginInvokeHandler(action);
        }

        /// <summary>
        /// Runs the action on the UI thread after a delay, for decisions a waiting input can change (a long press). When
        /// the UI thread was busy past that time, the release of the finger may still wait in its queue: the action then
        /// comes a moment later, after that input, which can cancel it.
        /// </summary>
        internal static async Task RunAfterInput(int delayMs, CancellationToken cancel, Action action)
        {
            const int momentMs = 50;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await Task.Delay(delayMs, cancel).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            BeginInvokeOnMainThread(() =>
            {
                if (cancel.IsCancellationRequested)
                    return;

                if (clock.ElapsedMilliseconds - delayMs < momentMs)
                {
                    action();
                    return;
                }

                _ = Task.Delay(momentMs, CancellationToken.None).ContinueWith(_ => BeginInvokeOnMainThread(() =>
                {
                    if (!cancel.IsCancellationRequested)
                        action();
                }), TaskScheduler.Default);
            });
        }

        public static Task InvokeOnMainThreadAsync(Action action)
        {
            if (action == null)
                return Task.CompletedTask;

            if (IsMainThread || _beginInvokeHandler == null)
            {
                action();
                return Task.CompletedTask;
            }

            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            _beginInvokeHandler(() =>
            {
                try
                {
                    action();
                    completion.SetResult();
                }
                catch (Exception ex)
                {
                    completion.SetException(ex);
                }
            });

            return completion.Task;
        }

        public static async Task InvokeOnMainThreadAsync(Func<Task> action)
        {
            if (action == null)
            {
                return;
            }

            if (IsMainThread || _beginInvokeHandler == null)
            {
                await action();
                return;
            }

            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            _beginInvokeHandler(async () =>
            {
                try
                {
                    await action();
                    completion.SetResult();
                }
                catch (Exception ex)
                {
                    completion.SetException(ex);
                }
            });

            await completion.Task;
        }
    }
}

namespace DrawnUi.Draw
{
}

namespace DrawnUi.Draw
{
}

namespace DrawnUi
{
}

namespace DrawnUi.Draw
{
}

