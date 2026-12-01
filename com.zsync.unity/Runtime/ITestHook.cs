namespace ZsyncUnity
{
    internal interface ITestHook
    {
        bool InvokeProgressSynchronously { get; }
        bool TryDownload(string url, long? start, long? end, out ZsyncDownload download);
        void BeforeRangeRequest(long start, long end);
    }
}
