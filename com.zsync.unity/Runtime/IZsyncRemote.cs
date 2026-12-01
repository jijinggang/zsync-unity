using System;
using System.Threading;
using System.Threading.Tasks;

namespace ZsyncUnity
{
    internal interface IZsyncRemote
    {
        Task<ZsyncDownload> DownloadAsync(
            string url,
            long? rangeStart,
            long? rangeEnd,
            ZsyncOptions options,
            Action<string> onResponseUrl,
            CancellationToken cancellationToken);
    }

    internal sealed class ZsyncDownload : IDisposable
    {
        public long Start;
        public long End;
        public long TotalLength;
        public long StatusCode;
        public bool IsPartial;
        public string ContentEncoding;
        public byte[] Data;
        public Exception Error;

        public long Length
        {
            get { return Data == null ? 0 : Data.Length; }
        }

        public void Dispose()
        {
            // Data is owned by this object; nothing native is retained after the request.
        }
    }
}
