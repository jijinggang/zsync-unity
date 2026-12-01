using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ZsyncUnity
{
    internal sealed class ZsyncPatcher
    {
        private readonly string _localFile;
        private readonly string _remoteUrl;
        private readonly string _newFile;
        private readonly string _controlUrl;
        private readonly string _explicitDataUrl;
        private readonly ZsyncOptions _options;
        private readonly IZsyncStorage _storage;
        private readonly IZsyncRemote _remote;
        private readonly ITestHook _testHook;

        public ZsyncPatcher(
            string localFile,
            string remoteUrl,
            string newFile,
            string controlUrl,
            ZsyncOptions options,
            IZsyncStorage storage,
            IZsyncRemote remote,
            ITestHook testHook)
        {
            _localFile = localFile;
            _remoteUrl = remoteUrl;
            _newFile = newFile;
            _controlUrl = controlUrl;
            _explicitDataUrl = ZsyncUtil.IsControlUrl(remoteUrl) ? null : remoteUrl;
            _options = options;
            _storage = storage;
            _remote = remote;
            _testHook = testHook;
        }

        public async Task<ZsyncResult> RunAsync()
        {
            var token = _options.CancellationToken;
            var result = new ZsyncResult
            {
                LocalFile = _localFile,
                RemoteUrl = _remoteUrl,
                ControlUrl = _controlUrl,
                NewFile = _newFile
            };

            var progress = new ZsyncProgress
            {
                Phase = ZsyncPhase.FetchingControl,
                TotalBytes = 0
            };
            Report(progress);

            var controlDownload = await DownloadWithRetryAsync(_controlUrl, null, null, token).ConfigureAwait(false);
            byte[] controlBytes;
            try
            {
                result.ControlBytesDownloaded = controlDownload.Length;
                result.HttpRequestCount = 1;
                controlBytes = controlDownload.Data ?? Array.Empty<byte>();
            }
            finally
            {
                controlDownload.Dispose();
            }

            var control = ZsyncControlFile.Parse(controlBytes);
            result.TotalBytes = control.Length;
            result.TotalBlocks = control.BlockCount;
            result.FileHashAlgorithm = control.FileHashAlgorithm;
            result.FileHash = ZsyncSha1.ToHex(control.FileHash, 0, control.FileHash.Length);
            result.DataUrl = ResolveDataUrl(control);

            progress.TotalBytes = control.Length;
            progress.TotalBlocks = control.BlockCount;

            var blockStates = new byte[control.BlockCount];
            var sourceOffsets = new long[control.BlockCount];
            var reusedBlocks = 0;
            var reusedBytes = 0L;

            if (!string.IsNullOrEmpty(_localFile) && _storage.FileExists(_localFile))
            {
                progress.Phase = ZsyncPhase.ScanningLocalFile;
                Report(progress);

                using (var local = _storage.OpenRead(_localFile))
                {
                    var matcher = new ZsyncBlockMatcher(control);
                    Action onProgress = () =>
                    {
                        progress.CompletedBlocks = matcher.ClaimCount;
                        Report(progress);
                    };

                    matcher.Scan(local, local.Length, (block, offset) =>
                    {
                        if (blockStates[block] != 0)
                        {
                            return;
                        }

                        blockStates[block] = 1;
                        sourceOffsets[block] = offset;
                        reusedBlocks++;
                        reusedBytes += control.GetBlockLength(block);
                        progress.CompletedBlocks = reusedBlocks;
                        progress.BytesReused = reusedBytes;
                    }, onProgress);
                }
            }

            result.ReusedBlocks = reusedBlocks;
            result.BytesReused = reusedBytes;

            if (reusedBlocks == control.BlockCount &&
                !string.IsNullOrEmpty(_localFile) &&
                _storage.FileExists(_localFile) &&
                _storage.GetFileLength(_localFile) == control.Length)
            {
                var localHash = ComputeFileHash(_localFile, control.Length, control);
                if (ZsyncUtil.SequenceEqual(localHash, control.FileHash) && SamePath(_localFile, _newFile))
                {
                    result.WasAlreadyUpToDate = true;
                    result.DownloadedBlocks = 0;
                    progress.Phase = ZsyncPhase.Finalizing;
                    progress.CompletedBlocks = control.BlockCount;
                    progress.BytesReused = reusedBytes;
                    Report(progress);
                    return result;
                }
            }

            progress.Phase = ZsyncPhase.Downloading;
            progress.CompletedBlocks = reusedBlocks;
            progress.BytesReused = reusedBytes;
            Report(progress);

            var temporaryFile = _newFile + ".zsync-" + Guid.NewGuid().ToString("N") + ".part";
            _storage.EnsureDirectoryForFile(_newFile);
            _storage.EnsureDirectoryForFile(temporaryFile);
            _storage.Delete(temporaryFile);

            try
            {
                using (var target = _storage.OpenWrite(temporaryFile, control.Length))
                {
                    if (reusedBlocks > 0)
                    {
                        using (var local = _storage.OpenRead(_localFile))
                        {
                            var copyBuffer = new byte[1024 * 1024];
                            for (var block = 0; block < control.BlockCount; block++)
                            {
                                if (blockStates[block] != 1)
                                {
                                    continue;
                                }

                                var targetOffset = (long)block * control.BlockSize;
                                CopyRange(local, target, sourceOffsets[block], targetOffset,
                                    (int)control.GetBlockLength(block), copyBuffer);
                            }
                        }
                    }

                    var chunks = FindMissingChunks(
                        blockStates,
                        control,
                        Math.Max(_options.MaxRangeBytes, control.BlockSize),
                        _options.MaxGapMergeBytes);
                    for (var c = 0; c < chunks.Count; c++)
                    {
                        token.ThrowIfCancellationRequested();
                        var chunk = chunks[c];
                        var start = (long)chunk.FirstBlock * control.BlockSize;
                        var end = Math.Min(control.Length, (long)(chunk.LastBlock + 1) * control.BlockSize) - 1;
                        _testHook?.BeforeRangeRequest(start, end);

                        var download = await DownloadWithRetryAsync(result.DataUrl, start, end, token).ConfigureAwait(false);
                        result.HttpRequestCount++;
                        result.DataBytesDownloaded += download.Length;

                        try
                        {
                            if (download.IsPartial)
                            {
                                if (!string.IsNullOrEmpty(download.ContentEncoding) &&
                                    !download.ContentEncoding.Equals("identity", StringComparison.OrdinalIgnoreCase))
                                {
                                    throw new ZsyncHttpException(
                                        "The server returned Content-Encoding=" + download.ContentEncoding + " for a Range request.",
                                        download.StatusCode, false);
                                }

                                var expected = end - start + 1;
                                if (download.Length != expected)
                                {
                                    throw new ZsyncTransientException(
                                        "Range response length mismatch: expected " + expected + " bytes, got " + download.Length + ".",
                                        null);
                                }

                                if (download.Start != start || download.End != end)
                                {
                                    throw new ZsyncTransientException(
                                        "Range response covered bytes " + download.Start + "-" + download.End +
                                        ", expected " + start + "-" + end + ".",
                                        null);
                                }

                                var newlyFilled = 0;
                                for (var block = chunk.FirstBlock; block <= chunk.LastBlock; block++)
                                {
                                    if (blockStates[block] == 0)
                                    {
                                        newlyFilled++;
                                    }
                                }

                                WriteVerifiedBlocks(target, control, download.Data, chunk.FirstBlock, chunk.LastBlock);
                                for (var block = chunk.FirstBlock; block <= chunk.LastBlock; block++)
                                {
                                    blockStates[block] = 2;
                                }

                                result.DownloadedBlocks += newlyFilled;
                                progress.DataBytesDownloaded = result.DataBytesDownloaded;
                                progress.CompletedBlocks = reusedBlocks + result.DownloadedBlocks;
                                Report(progress);
                                continue;
                            }

                            if (download.StatusCode == 200 && download.Start == 0 && download.End == control.Length - 1)
                            {
                                if (!_options.AllowFullDownloadFallback)
                                {
                                    throw new ZsyncHttpException(
                                        "The server ignored the Range request and returned HTTP 200. Enable AllowFullDownloadFallback or use a Range-capable CDN.",
                                        download.StatusCode, false);
                                }

                                VerifyFullDownload(download.Data, control);
                                target.WriteAt(0, download.Data, 0, download.Data.Length);
                                for (var block = 0; block < control.BlockCount; block++)
                                {
                                    blockStates[block] = 2;
                                }

                                result.UsedFullDownloadFallback = true;
                                result.DownloadedBlocks = control.BlockCount - reusedBlocks;
                                progress.DataBytesDownloaded = result.DataBytesDownloaded;
                                progress.CompletedBlocks = control.BlockCount;
                                Report(progress);
                                break;
                            }

                            if (download.StatusCode == 416 && control.Length == 0)
                            {
                                continue;
                            }

                            throw new ZsyncHttpException(
                                "Unexpected response to Range request: HTTP " + download.StatusCode + " (" + download.Length + " bytes).",
                                download.StatusCode, false);
                        }
                        finally
                        {
                            download.Dispose();
                        }
                    }

                    target.Flush();
                }

                progress.Phase = ZsyncPhase.Verifying;
                Report(progress);
                var fileHash = ComputeFileHash(temporaryFile, control.Length, control);
                if (!ZsyncUtil.SequenceEqual(fileHash, control.FileHash))
                {
                    throw new ZsyncChecksumException(
                        "Final " + control.FileHashAlgorithm + " mismatch. Expected " + result.FileHash + ", got " +
                        ZsyncSha1.ToHex(fileHash, 0, fileHash.Length) + ".");
                }

                progress.Phase = ZsyncPhase.Finalizing;
                Report(progress);
                _storage.Move(temporaryFile, _newFile);
            }
            catch
            {
                _storage.Delete(temporaryFile);
                throw;
            }

            result.WasAlreadyUpToDate = false;
            return result;
        }

        private string ResolveDataUrl(ZsyncControlFile control)
        {
            if (!string.IsNullOrEmpty(_explicitDataUrl))
            {
                return _explicitDataUrl;
            }

            if (string.IsNullOrEmpty(control.Url))
            {
                throw new ZsyncProtocolException("The .zsync control file has no URL header and no remote data URL was supplied.");
            }

            return ZsyncUtil.ResolveUrl(_controlUrl, control.Url);
        }

        private async Task<ZsyncDownload> DownloadWithRetryAsync(string url, long? start, long? end, CancellationToken token)
        {
            if (_testHook != null && _testHook.TryDownload(url, start, end, out var fake))
            {
                return fake;
            }

            var attempt = 0;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                ZsyncDownload download = null;
                try
                {
                    download = await _remote.DownloadAsync(url, start, end, _options, null, token).ConfigureAwait(false);
                    if (download.Error != null)
                    {
                        var error = download.Error;
                        download.Dispose();
                        throw error;
                    }

                    if (download.StatusCode == 408 || download.StatusCode == 429 || download.StatusCode >= 500)
                    {
                        var status = download.StatusCode;
                        download.Dispose();
                        throw new ZsyncTransientException("HTTP " + status + " from " + url, null);
                    }

                    return download;
                }
                catch (Exception exception) when (attempt < _options.RetryCount &&
                                                  !(exception is OperationCanceledException) &&
                                                  IsTransient(exception))
                {
                    download?.Dispose();
                    attempt++;
                    await ZsyncMainThread.DelayAsync(_options.RetryDelayMilliseconds * attempt, token)
                        .ConfigureAwait(false);
                }
            }
        }

        private static bool IsTransient(Exception exception)
        {
            if (exception is ZsyncTransientException)
            {
                return true;
            }

            var http = exception as ZsyncHttpException;
            return http != null && http.IsTransient;
        }

        private static void WriteVerifiedBlocks(IZsyncFile target, ZsyncControlFile control, byte[] data, int first, int last)
        {
            var blockBuffer = new byte[control.BlockSize];
            var digest = new byte[16];
            var rangeStart = (long)first * control.BlockSize;
            for (var block = first; block <= last; block++)
            {
                var targetOffset = (long)block * control.BlockSize;
                var sourceOffset = (int)(targetOffset - rangeStart);
                var length = (int)control.GetBlockLength(block);

                Array.Clear(blockBuffer, 0, blockBuffer.Length);
                Buffer.BlockCopy(data, sourceOffset, blockBuffer, 0, length);
                ZsyncMd4.Compute(blockBuffer, 0, blockBuffer.Length, digest, 0);
                if (!StrongEquals(control, block, digest))
                {
                    throw new ZsyncChecksumException("Block " + block + " failed its MD4 checksum.");
                }

                target.WriteAt(targetOffset, data, sourceOffset, length);
            }
        }

        private static bool StrongEquals(ZsyncControlFile control, int block, byte[] digest)
        {
            var start = block * control.StrongChecksumBytes;
            for (var i = 0; i < control.StrongChecksumBytes; i++)
            {
                if (control.StrongChecksums[start + i] != digest[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static void CopyRange(IZsyncFile source, IZsyncFile target, long sourceOffset, long targetOffset, int length, byte[] buffer)
        {
            var copied = 0;
            while (copied < length)
            {
                var toRead = Math.Min(buffer.Length, length - copied);
                var read = source.ReadAt(sourceOffset + copied, buffer, 0, toRead);
                if (read <= 0)
                {
                    throw new ZsyncChecksumException("Unable to read a reusable block from the local file.");
                }

                target.WriteAt(targetOffset + copied, buffer, 0, read);
                copied += read;
            }
        }

        private byte[] ComputeFileHash(string path, long length, ZsyncControlFile control)
        {
            var sha1 = control.FileHashAlgorithm == "SHA-256" ? null : new ZsyncSha1();
            var sha256 = sha1 == null ? new ZsyncSha256() : null;
            var buffer = new byte[1024 * 1024];
            using (var file = _storage.OpenRead(path))
            {
                var position = 0L;
                while (position < length)
                {
                    var count = (int)Math.Min(buffer.Length, length - position);
                    var read = file.ReadAt(position, buffer, 0, count);
                    if (read <= 0)
                    {
                        throw new ZsyncChecksumException(
                            "Unable to read " + path + " for " + control.FileHashAlgorithm + " verification.");
                    }

                    if (sha1 != null)
                    {
                        sha1.Update(buffer, 0, read);
                    }
                    else
                    {
                        sha256.Update(buffer, 0, read);
                    }

                    position += read;
                }
            }

            var digest = new byte[control.FileHash.Length];
            if (sha1 != null)
            {
                sha1.Final(digest, 0);
            }
            else
            {
                sha256.Final(digest, 0);
            }

            return digest;
        }

        private static void VerifyFullDownload(byte[] data, ZsyncControlFile control)
        {
            if (data == null || data.Length != control.Length)
            {
                throw new ZsyncChecksumException("The HTTP 200 response is not the complete target file.");
            }

            var digest = control.FileHashAlgorithm == "SHA-256" ? ZsyncSha256.Compute(data) : ZsyncSha1.Compute(data);
            if (!ZsyncUtil.SequenceEqual(digest, control.FileHash))
            {
                throw new ZsyncChecksumException(
                    control.FileHashAlgorithm + " mismatch in the HTTP 200 full-download fallback.");
            }
        }

        private static List<Chunk> FindMissingChunks(
            byte[] states,
            ZsyncControlFile control,
            int maxRangeBytes,
            int maxGapMergeBytes)
        {
            var chunks = new List<Chunk>(16);
            var first = -1;
            var last = -1;

            for (var block = 0; block < control.BlockCount; block++)
            {
                if (states[block] != 0)
                {
                    continue;
                }

                if (first < 0)
                {
                    first = block;
                    last = block;
                    continue;
                }

                var gapBytes = (long)(block - last - 1) * control.BlockSize;
                var rangeEnd = Math.Min(control.Length, ((long)block + 1) * control.BlockSize);
                var rangeBytes = rangeEnd - (long)first * control.BlockSize;
                if (gapBytes > maxGapMergeBytes || rangeBytes > maxRangeBytes)
                {
                    chunks.Add(new Chunk { FirstBlock = first, LastBlock = last });
                    first = block;
                }

                last = block;
            }

            if (first >= 0)
            {
                chunks.Add(new Chunk { FirstBlock = first, LastBlock = last });
            }

            return chunks;
        }

        private static bool SamePath(string left, string right)
        {
            if (string.IsNullOrEmpty(left) || string.IsNullOrEmpty(right))
            {
                return false;
            }

            return string.Equals(left.Replace('\\', '/'), right.Replace('\\', '/'), StringComparison.Ordinal);
        }

        private void Report(ZsyncProgress progress)
        {
            if (_options.Progress == null)
            {
                return;
            }

            if (_testHook != null && _testHook.InvokeProgressSynchronously)
            {
                _options.Progress(progress);
                return;
            }

            var snapshot = progress;
            ZsyncMainThread.Run(() => _options.Progress(snapshot));
        }

        private struct Chunk
        {
            public int FirstBlock;
            public int LastBlock;
        }
    }
}
