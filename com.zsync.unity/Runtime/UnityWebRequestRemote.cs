using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace ZsyncUnity
{
    internal enum ZsyncRequestBackend
    {
        UnityWebRequest,
        XmlHttpRequest
    }

    internal sealed class UnityWebRequestRemote : IZsyncRemote
    {
        private readonly ZsyncRequestBackend _backend;

        public UnityWebRequestRemote(ZsyncRequestBackend backend)
        {
            _backend = backend;
        }

        public Task<ZsyncDownload> DownloadAsync(
            string url,
            long? rangeStart,
            long? rangeEnd,
            ZsyncOptions options,
            Action<string> onResponseUrl,
            CancellationToken cancellationToken)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            // WebGL has no worker thread for asynchronous task continuations; let the
            // main-thread pump run them inline.
            var completion = new TaskCompletionSource<ZsyncDownload>();
#else
            var completion = new TaskCompletionSource<ZsyncDownload>(TaskCreationOptions.RunContinuationsAsynchronously);
#endif
            var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET);
            request.downloadHandler = new DownloadHandlerBuffer();
            request.useHttpContinue = false;
            request.redirectLimit = 10;
            if (options.TimeoutSeconds > 0)
            {
                request.timeout = options.TimeoutSeconds;
            }

            if (rangeStart.HasValue && rangeEnd.HasValue)
            {
                request.SetRequestHeader("Range", "bytes=" + rangeStart.Value.ToString(CultureInfo.InvariantCulture) +
                                                      "-" + rangeEnd.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (_backend == ZsyncRequestBackend.UnityWebRequest)
            {
                // Browsers treat Accept-Encoding as a forbidden header (the XMLHttpRequest path
                // on WebGL must rely on the CDN not compressing the file / Range responses).
                request.SetRequestHeader("Accept-Encoding", "identity");
            }

            foreach (var header in options.Headers)
            {
                request.SetRequestHeader(header.Key, header.Value);
            }

            var registration = cancellationToken.CanBeCanceled
                ? cancellationToken.Register(() => request.Abort())
                : default(CancellationTokenRegistration);
            var registrationDisposed = 0;

            var operation = request.SendWebRequest();

            Action pump = null;
            pump = () =>
            {
                if (!operation.isDone)
                {
                    return;
                }

                if (Interlocked.Exchange(ref registrationDisposed, 1) == 0)
                {
                    registration.Dispose();
                }
                var result = new ZsyncDownload();
                try
                {
                    onResponseUrl?.Invoke(request.url);
                    result.StatusCode = request.responseCode;
                    result.ContentEncoding = request.GetResponseHeader("Content-Encoding") ?? string.Empty;
                    result.TotalLength = ParseContentRangeLength(request.GetResponseHeader("Content-Range"));

                    var status = request.responseCode;
                    result.IsPartial = status == 206;
                    if (result.IsPartial)
                    {
                        result.Start = rangeStart.GetValueOrDefault();
                        result.End = rangeEnd.GetValueOrDefault();
                    }
                    else if (status >= 200 && status < 300)
                    {
                        result.Start = 0;
                        result.End = request.downloadHandler != null ? request.downloadHandler.data.Length - 1 : -1;
                        result.TotalLength = request.downloadHandler != null ? request.downloadHandler.data.Length : 0;
                    }

                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        result.Data = request.downloadHandler != null && request.downloadHandler.data != null
                            ? request.downloadHandler.data
                            : Array.Empty<byte>();
                    }
                    else if (cancellationToken.IsCancellationRequested)
                    {
                        result.Error = new OperationCanceledException(cancellationToken);
                    }
                    else
                    {
                        result.Error = result.StatusCode >= 400 && result.StatusCode < 500 && result.StatusCode != 408 && result.StatusCode != 429
                            ? new ZsyncHttpException("HTTP " + result.StatusCode + " from " + request.url + ": " + request.error, result.StatusCode, false)
                            : new ZsyncTransientException("Request failed for " + request.url + ": " + request.error, null);
                    }
                }
                finally
                {
                    request.Dispose();
                    completion.TrySetResult(result);
                }
            };

            switch (_backend)
            {
                case ZsyncRequestBackend.XmlHttpRequest:
                    ZsyncMainThread.Pump(operation, pump);
                    break;
                default:
                    operation.completed += _ => pump();
                    break;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                request.Abort();
            }

            return completion.Task;
        }

        private static long ParseContentRangeLength(string contentRange)
        {
            if (string.IsNullOrEmpty(contentRange))
            {
                return -1;
            }

            var slash = contentRange.LastIndexOf('/');
            if (slash >= 0 && long.TryParse(contentRange.Substring(slash + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var total))
            {
                return total;
            }

            return -1;
        }
    }
}
