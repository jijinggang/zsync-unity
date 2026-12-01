namespace ZsyncUnity
{
    public enum ZsyncPhase
    {
        FetchingControl,
        ScanningLocalFile,
        Downloading,
        Verifying,
        Finalizing
    }

    public struct ZsyncProgress
    {
        public ZsyncPhase Phase;
        public long TotalBytes;
        public long BytesReused;
        public long DataBytesDownloaded;
        public long ControlBytesDownloaded;
        public int TotalBlocks;
        public int CompletedBlocks;

        public double Fraction
        {
            get
            {
                if (TotalBlocks <= 0)
                {
                    return Phase == ZsyncPhase.Finalizing ? 1.0 : 0.0;
                }

                return (double)CompletedBlocks / TotalBlocks;
            }
        }
    }
}
