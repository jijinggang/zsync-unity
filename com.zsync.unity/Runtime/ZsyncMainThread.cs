using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ZsyncUnity
{
    /// <summary>
    /// Small hidden Unity object used to run continuations on the Unity main thread.
    /// <para>Native UnityWebRequest completion callbacks already fire on the main thread, but
    /// WebGL/browser requests and `ConfigureAwait(false)` continuations do not, so progress
    /// callbacks, retry delays and task completion are marshalled through this pump.</para>
    /// </summary>
    internal static class ZsyncMainThread
    {
        private static readonly object HostLock = new object();
        private static ZsyncPumpHost _host;
        private static int s_mainThreadId = -1;

        /// <summary>
        /// Creates the pump GameObject. Must be called from the Unity main thread
        /// (Zsync.zsync does this before any awaited work starts).
        /// </summary>
        public static void Initialize()
        {
            var currentThreadId = Thread.CurrentThread.ManagedThreadId;
            var knownMainThreadId = Volatile.Read(ref s_mainThreadId);
            if (knownMainThreadId < 0)
            {
                Volatile.Write(ref s_mainThreadId, currentThreadId);
            }
            else if (knownMainThreadId != currentThreadId)
            {
                throw new InvalidOperationException(
                    "Zsync.zsync must be called from the Unity main thread.");
            }

            EnsureHost();
        }

        public static void Run(Action action)
        {
            if (action == null)
            {
                return;
            }

            var host = GetHostOrNull();
            if (host == null)
            {
                action();
                return;
            }

            host.Run(action);
        }

        public static void Pump(AsyncOperation operation, Action action)
        {
            if (operation == null || action == null)
            {
                return;
            }

            var host = GetHostOrNull();
            if (host == null)
            {
                operation.completed += _ => action();
                return;
            }

            host.Add(operation, action);
        }

        public static Task DelayAsync(int milliseconds, CancellationToken cancellationToken)
        {
            if (milliseconds <= 0)
            {
                return Task.FromResult(true);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                var canceled = new TaskCompletionSource<bool>();
                canceled.TrySetCanceled(cancellationToken);
                return canceled.Task;
            }

            var host = GetHostOrNull();
            if (host == null)
            {
                return DelayWithoutPumpAsync(milliseconds, cancellationToken);
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            // WebGL tasks must complete inline on the main-thread pump; there is no worker
            // thread to run an asynchronous continuation.
            var completion = new TaskCompletionSource<bool>();
#else
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
#endif
            var registration = cancellationToken.CanBeCanceled
                ? cancellationToken.Register(state => ((TaskCompletionSource<bool>)state).TrySetCanceled(cancellationToken), completion)
                : default(CancellationTokenRegistration);

            host.AddDelay(milliseconds / 1000f, () =>
            {
                registration.Dispose();
                completion.TrySetResult(true);
            });

            return completion.Task;
        }

        private static async Task DelayWithoutPumpAsync(int milliseconds, CancellationToken cancellationToken)
        {
            await Task.Delay(milliseconds, cancellationToken).ConfigureAwait(false);
        }

        private static ZsyncPumpHost GetHostOrNull()
        {
            var host = _host;
            if (host != null)
            {
                return host;
            }

            // A worker-thread continuation must never create a GameObject.
            return OnMainThread() ? EnsureHost() : null;
        }

        private static bool OnMainThread()
        {
            return Thread.CurrentThread.ManagedThreadId == Volatile.Read(ref s_mainThreadId);
        }

        private static ZsyncPumpHost EnsureHost()
        {
            lock (HostLock)
            {
                if (_host != null)
                {
                    return _host;
                }

                if (!OnMainThread())
                {
                    throw new InvalidOperationException(
                        "ZsyncMainThread.Initialize() must be called from the Unity main thread.");
                }

                var gameObject = new GameObject("ZsyncUnity.MainThread");
                gameObject.hideFlags = HideFlags.HideAndDontSave;
                if (Application.isPlaying)
                {
                    UnityEngine.Object.DontDestroyOnLoad(gameObject);
                }

                _host = gameObject.AddComponent<ZsyncPumpHost>();
                return _host;
            }
        }
    }

    [ExecuteInEditMode]
    internal sealed class ZsyncPumpHost : MonoBehaviour
    {
        private readonly object _lock = new object();
        private readonly List<Entry> _entries = new List<Entry>();
        private readonly List<Action> _actions = new List<Action>();
        private readonly List<DelayedEntry> _delayed = new List<DelayedEntry>();

        public void Run(Action action)
        {
            lock (_lock)
            {
                _actions.Add(action);
            }
        }

        public void Add(AsyncOperation operation, Action action)
        {
            lock (_lock)
            {
                _entries.Add(new Entry { Operation = operation, Action = action });
            }
        }

        public void AddDelay(float seconds, Action action)
        {
            lock (_lock)
            {
                _delayed.Add(new DelayedEntry
                {
                    DueTime = Time.realtimeSinceStartup + Math.Max(0f, seconds),
                    Action = action
                });
            }
        }

        private void Update()
        {
            Action[] actions = null;
            Entry[] completed = null;
            Action[] due = null;
            var now = Time.realtimeSinceStartup;
            lock (_lock)
            {
                if (_actions.Count > 0)
                {
                    actions = _actions.ToArray();
                    _actions.Clear();
                }

                if (_entries.Count > 0)
                {
                    var pending = new List<Entry>(_entries.Count);
                    var ready = new List<Entry>();
                    for (var i = 0; i < _entries.Count; i++)
                    {
                        var entry = _entries[i];
                        if (entry.Operation.isDone)
                        {
                            ready.Add(entry);
                        }
                        else
                        {
                            pending.Add(entry);
                        }
                    }

                    _entries.Clear();
                    _entries.AddRange(pending);
                    if (ready.Count > 0)
                    {
                        completed = ready.ToArray();
                    }
                }

                if (_delayed.Count > 0)
                {
                    var waiting = new List<DelayedEntry>(_delayed.Count);
                    var readyDelayed = new List<Action>();
                    for (var i = 0; i < _delayed.Count; i++)
                    {
                        var entry = _delayed[i];
                        if (entry.DueTime > now)
                        {
                            waiting.Add(entry);
                        }
                        else
                        {
                            readyDelayed.Add(entry.Action);
                        }
                    }

                    _delayed.Clear();
                    _delayed.AddRange(waiting);
                    if (readyDelayed.Count > 0)
                    {
                        due = readyDelayed.ToArray();
                    }
                }
            }

            if (actions != null)
            {
                for (var i = 0; i < actions.Length; i++)
                {
                    Invoke(actions[i]);
                }
            }

            if (completed != null)
            {
                for (var i = 0; i < completed.Length; i++)
                {
                    Invoke(completed[i].Action);
                }
            }

            if (due != null)
            {
                for (var i = 0; i < due.Length; i++)
                {
                    Invoke(due[i]);
                }
            }
        }

        private static void Invoke(Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }

        private sealed class Entry
        {
            public AsyncOperation Operation;
            public Action Action;
        }

        private sealed class DelayedEntry
        {
            public float DueTime;
            public Action Action;
        }
    }
}