using System;
using System.Collections.Generic;
using System.Threading;

namespace ZsyncUnity
{
    /// <summary>Options for <see cref="Zsync.zsync(string, string, string, ZsyncOptions)"/>.</summary>
    public sealed class ZsyncOptions
    {
        /// <summary>Maximum number of bytes requested in one HTTP Range request. Default 4 MiB.</summary>
        public int MaxRangeBytes = 4 * 1024 * 1024;

        /// <summary>Number of retries after a transient network/server failure. Default 2.</summary>
        public int RetryCount = 2;

        /// <summary>Delay before the first retry. It doubles after every retry. Default 500 ms.</summary>
        public int RetryDelayMilliseconds = 500;

        /// <summary>UnityWebRequest timeout in seconds. Zero means the Unity default.</summary>
        public int TimeoutSeconds = 30;

        /// <summary>
        /// If the server ignores Range and replies with HTTP 200, accept the full response and
        /// verify it. This keeps updates working on such servers, but downloads the whole file.
        /// Default true. Set to false if a full download must be treated as an error.
        /// </summary>
        public bool AllowFullDownloadFallback = true;

        /// <summary>Optional extra HTTP headers, such as CDN authorization headers.</summary>
        public readonly Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Optional progress callback. It is invoked on the Unity main thread.</summary>
        public Action<ZsyncProgress> Progress;

        /// <summary>Optional cancellation token.</summary>
        public CancellationToken CancellationToken = CancellationToken.None;

        /// <summary>
        /// Merge two missing block runs when the skipped reusable blocks between them cost
        /// less than one small request. Default 16384. The extra bytes are checked against
        /// their MD4 checksums before being written; set to 0 to request only exact runs.
        /// </summary>
        public int MaxGapMergeBytes = 16 * 1024;

        internal IZsyncStorage StorageOverride;
        internal IZsyncRemote RemoteOverride;

        internal void Validate()
        {
            if (MaxRangeBytes < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxRangeBytes));
            }

            if (RetryCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(RetryCount));
            }

            if (RetryDelayMilliseconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(RetryDelayMilliseconds));
            }

            if (TimeoutSeconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(TimeoutSeconds));
            }

            if (MaxGapMergeBytes < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxGapMergeBytes));
            }
        }
    }
}
