namespace ZsyncUnity
{
    public sealed class ZsyncResult
    {
        internal ZsyncResult()
        {
        }

        public string LocalFile { get; internal set; }
        public string RemoteUrl { get; internal set; }
        public string ControlUrl { get; internal set; }
        public string DataUrl { get; internal set; }
        public string NewFile { get; internal set; }

        public long TotalBytes { get; internal set; }
        public long BytesReused { get; internal set; }
        public long DataBytesDownloaded { get; internal set; }
        public long ControlBytesDownloaded { get; internal set; }

        /// <summary>Control file bytes plus HTTP response body bytes.</summary>
        public long BytesDownloaded
        {
            get { return ControlBytesDownloaded + DataBytesDownloaded; }
        }

        public int TotalBlocks { get; internal set; }
        public int ReusedBlocks { get; internal set; }
        public int DownloadedBlocks { get; internal set; }
        public int HttpRequestCount { get; internal set; }
        public bool WasAlreadyUpToDate { get; internal set; }
        public bool UsedFullDownloadFallback { get; internal set; }

        /// <summary>The whole-file hash algorithm from the control file: SHA-1 or SHA-256.</summary>
        public string FileHashAlgorithm { get; internal set; }

        /// <summary>The whole-file hash from the control file, as lowercase hexadecimal.</summary>
        public string FileHash { get; internal set; }
    }
}
