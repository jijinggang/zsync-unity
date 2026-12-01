using System;
using System.Threading.Tasks;
using UnityEngine;

namespace ZsyncUnity
{
    /// <summary>
    /// zsync client entry points. `zsync(localFile, remoteUrl, newFile)` downloads only the
    /// blocks that are not already present in localFile and writes the reconstructed file to
    /// newFile. remoteUrl is the URL of the new file; its control file is remoteUrl + ".zsync"
    /// unless a URL ending in ".zsync" is supplied. Both files must be served by a static web
    /// server that supports HTTP Range requests.
    /// </summary>
    public static class Zsync
    {
        internal static ITestHook TestHook;

        /// <summary>
        /// Reconstructs newFile from localFile and remoteUrl. The task is completed on the
        /// Unity main thread. Network work uses UnityWebRequest, so it works in the Editor,
        /// desktop/mobile players and WebGL builds (including WeChat mini games).
        /// </summary>
        public static Task<ZsyncResult> zsync(string localFile, string remoteUrl, string newFile, ZsyncOptions options = null)
        {
            ValidateArguments(localFile, remoteUrl, newFile);
            options = options ?? new ZsyncOptions();
            options.Validate();

            // The pump GameObject must be created on the caller's (main) thread. Doing it
            // here keeps worker-thread continuations and the WebGL request path safe.
            ZsyncMainThread.Initialize();

            Action<ZsyncResult, Exception> completed = null;
            var completion = new TaskCompletionSource<ZsyncResult>();
            completed = (value, exception) =>
            {
#if UNITY_2019_1_OR_NEWER
                if (exception != null)
                {
                    completion.TrySetException(exception);
                }
                else
                {
                    completion.TrySetResult(value);
                }
#else
                if (exception != null)
                {
                    completion.SetException(exception);
                }
                else
                {
                    completion.SetResult(value);
                }
#endif
            };

            _ = RunAsync(localFile, remoteUrl, newFile, options, completed);
            return completion.Task;
        }

        private static async Task RunAsync(
            string localFile,
            string remoteUrl,
            string newFile,
            ZsyncOptions options,
            Action<ZsyncResult, Exception> completion)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            var storage = options.StorageOverride ?? new ZsyncWebGLStorage();
            var remote = options.RemoteOverride ?? new UnityWebRequestRemote(ZsyncRequestBackend.XmlHttpRequest);
#else
            var storage = options.StorageOverride ?? (IZsyncStorage)new FileZsyncStorage();
            var remote = options.RemoteOverride ?? new UnityWebRequestRemote(ZsyncRequestBackend.UnityWebRequest);
#endif
            try
            {
                var controlUrl = ZsyncUtil.ControlUrlFor(remoteUrl);
                var result = await new ZsyncPatcher(
                    localFile,
                    remoteUrl,
                    newFile,
                    controlUrl,
                    options,
                    storage,
                    remote,
                    TestHook).RunAsync().ConfigureAwait(false);
                ZsyncMainThread.Run(() => completion(result, null));
            }
            catch (Exception exception)
            {
                if (exception is OperationCanceledException)
                {
                    // Cancellation is reported as-is and is not logged as a game error.
                    if (options.Progress != null)
                    {
                        Debug.LogWarning("[Zsync] Update cancelled: " + exception.Message);
                    }
                }
                else
                {
                    Debug.LogError("[Zsync] " + exception);
                }

                ZsyncMainThread.Run(() => completion(null, exception));
            }
        }

        private static void ValidateArguments(string localFile, string remoteUrl, string newFile)
        {
            if (string.IsNullOrEmpty(remoteUrl))
            {
                throw new ArgumentException("remoteUrl must not be empty.", nameof(remoteUrl));
            }

            if (string.IsNullOrEmpty(newFile))
            {
                throw new ArgumentException("newFile must not be empty.", nameof(newFile));
            }

            if (localFile == null)
            {
                throw new ArgumentNullException(nameof(localFile));
            }
        }
    }
}
