using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace ZsyncUnity.Tests
{
    public class ZsyncPatcherTests
    {
        private string _directory;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "zsync-unity-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown()
        {
            try
            {
                if (Directory.Exists(_directory))
                {
                    Directory.Delete(_directory, true);
                }
            }
            catch
            {
                // Best-effort test cleanup.
            }
        }

        [Test]
        public async Task ReusesMatchingBlocksAndDownloadsOnlyModifiedRanges()
        {
            var target = MakeTarget(10);
            var old = (byte[])target.Clone();
            Fill(old, 3 * 2048, 2048, 33);
            Fill(old, 8 * 2048, 2048, 77);

            var oldPath = Write("old.bin", old);
            var newPath = Path.Combine(_directory, "new.bin");
            var remote = new FakeRemote(target, 1, 4, false);

            var result = await Run(oldPath, newPath, target, remote).ConfigureAwait(false);

            CollectionAssert.AreEqual(target, File.ReadAllBytes(newPath));
            Assert.AreEqual(target.Length, result.TotalBytes);
            Assert.AreEqual(11, result.TotalBlocks);
            Assert.AreEqual(9, result.ReusedBlocks);
            Assert.AreEqual(2, result.DownloadedBlocks);
            Assert.AreEqual(4096, result.DataBytesDownloaded);
            Assert.AreEqual(3, result.HttpRequestCount, "control + two scattered ranges");
            Assert.IsFalse(result.UsedFullDownloadFallback);
            Assert.AreEqual(2, remote.Ranges.Count);
        }

        [Test]
        public async Task FindsBlocksAfterInsertedBytes()
        {
            var target = MakeTarget(10);
            var shifted = new byte[target.Length + 17];
            Fill(shifted, 0, 17, 91);
            Buffer.BlockCopy(target, 0, shifted, 17, target.Length);

            var oldPath = Write("shifted.bin", shifted);
            var newPath = Path.Combine(_directory, "shifted-new.bin");
            var remote = new FakeRemote(target, 1, 4, false);

            var result = await Run(oldPath, newPath, target, remote).ConfigureAwait(false);

            CollectionAssert.AreEqual(target, File.ReadAllBytes(newPath));
            Assert.AreEqual(11, result.ReusedBlocks);
            Assert.AreEqual(0, result.DataBytesDownloaded);
            Assert.AreEqual(0, remote.Ranges.Count);
        }

        [Test]
        public async Task ReturnsWithoutWritingWhenTheSamePathIsAlreadyCurrent()
        {
            var target = MakeTarget(6);
            var path = Write("current.bin", target);
            var before = File.GetLastWriteTimeUtc(path);
            var remote = new FakeRemote(target, 1, 4, false);

            var result = await Run(path, path, target, remote).ConfigureAwait(false);

            Assert.IsTrue(result.WasAlreadyUpToDate);
            Assert.AreEqual(7, result.ReusedBlocks);
            Assert.AreEqual(0, result.DataBytesDownloaded);
            Assert.AreEqual(0, remote.Ranges.Count);
            Assert.AreEqual(before, File.GetLastWriteTimeUtc(path));
        }

        [Test]
        public async Task FallsBackToFullDownloadWhenTheServerIgnoresRange()
        {
            var target = MakeTarget(4);
            var old = (byte[])target.Clone();
            Fill(old, 0, 2048, 12);
            var oldPath = Write("fallback-old.bin", old);
            var newPath = Path.Combine(_directory, "fallback-new.bin");
            var remote = new FakeRemote(target, 1, 4, true);

            var result = await Run(oldPath, newPath, target, remote).ConfigureAwait(false);

            CollectionAssert.AreEqual(target, File.ReadAllBytes(newPath));
            Assert.IsTrue(result.UsedFullDownloadFallback);
            Assert.AreEqual(target.Length, result.DataBytesDownloaded);
        }

        [Test]
        public async Task RejectsCorruptedRangeAndLeavesNoPartialTarget()
        {
            var target = MakeTarget(4);
            var old = (byte[])target.Clone();
            Fill(old, 1 * 2048, 2048, 55);
            var oldPath = Write("corrupt-old.bin", old);
            var newPath = Path.Combine(_directory, "corrupt-new.bin");
            var remote = new FakeRemote(target, 1, 4, false) { CorruptRanges = true };

            ZsyncChecksumException caught = null;
            try
            {
                await Run(oldPath, newPath, target, remote).ConfigureAwait(false);
            }
            catch (ZsyncChecksumException exception)
            {
                caught = exception;
            }

            Assert.IsNotNull(caught);
            Assert.IsFalse(File.Exists(newPath));
            Assert.AreEqual(0, Directory.GetFiles(_directory, "corrupt-new.bin*.part").Length);
        }

        [Test]
        public async Task HandlesAnEmptyTarget()
        {
            var target = Array.Empty<byte>();
            var newPath = Path.Combine(_directory, "empty.bin");
            var remote = new FakeRemote(target, 1, 4, false);

            var result = await Run(null, newPath, target, remote).ConfigureAwait(false);

            Assert.IsTrue(File.Exists(newPath));
            Assert.AreEqual(0, new FileInfo(newPath).Length);
            Assert.AreEqual(0, result.TotalBlocks);
            Assert.AreEqual(0, remote.Ranges.Count);
        }

        private async Task<ZsyncResult> Run(string oldPath, string newPath, byte[] target, FakeRemote remote)
        {
            var options = new ZsyncOptions { RetryCount = 0, Progress = null, MaxGapMergeBytes = 0 };
            var controlUrl = "https://cdn.test/package.bin.zsync";
            var patcher = new ZsyncPatcher(
                oldPath,
                "https://cdn.test/package.bin",
                newPath,
                controlUrl,
                options,
                new FileZsyncStorage(),
                remote,
                null);
            return await patcher.RunAsync().ConfigureAwait(false);
        }

        private string Write(string name, byte[] data)
        {
            var path = Path.Combine(_directory, name);
            File.WriteAllBytes(path, data);
            return path;
        }

        internal static byte[] MakeTarget(int fullBlocks)
        {
            var target = new byte[fullBlocks * 2048 + 333];
            for (var i = 0; i < target.Length; i++)
            {
                target[i] = (byte)((i * 37 + (i >> 8) * 13 + 11) & 0xFF);
            }

            return target;
        }

        private static void Fill(byte[] data, int offset, int count, int seed)
        {
            for (var i = 0; i < count; i++)
            {
                data[offset + i] = (byte)((i * 17 + seed) & 0xFF);
            }
        }

        private sealed class FakeRemote : IZsyncRemote
        {
            private readonly byte[] _target;
            private readonly byte[] _control;
            public readonly List<Tuple<long, long>> Ranges = new List<Tuple<long, long>>();
            public bool CorruptRanges;

            public FakeRemote(byte[] target, int seq, int weak, bool ignoreRange)
            {
                _target = target;
                _control = ZsyncControlWriter.Create(target, 2048, "package.bin", seq, weak, 5, false);
                IgnoreRange = ignoreRange;
            }

            public bool IgnoreRange { get; private set; }

            public Task<ZsyncDownload> DownloadAsync(
                string url,
                long? rangeStart,
                long? rangeEnd,
                ZsyncOptions options,
                Action<string> onResponseUrl,
                CancellationToken cancellationToken)
            {
                if (!rangeStart.HasValue)
                {
                    return Task.FromResult(new ZsyncDownload
                    {
                        StatusCode = 200,
                        Data = _control,
                        Start = 0,
                        End = _control.Length - 1,
                        TotalLength = _control.Length
                    });
                }

                var start = rangeStart.Value;
                var end = rangeEnd.Value;
                Ranges.Add(Tuple.Create(start, end));
                if (IgnoreRange)
                {
                    return Task.FromResult(new ZsyncDownload
                    {
                        StatusCode = 200,
                        Data = (byte[])_target.Clone(),
                        Start = 0,
                        End = _target.Length - 1,
                        TotalLength = _target.Length
                    });
                }

                var length = (int)(end - start + 1);
                var data = new byte[length];
                Buffer.BlockCopy(_target, (int)start, data, 0, length);
                if (CorruptRanges && length > 0)
                {
                    data[length / 2] ^= 0x5A;
                }

                return Task.FromResult(new ZsyncDownload
                {
                    StatusCode = 206,
                    Data = data,
                    Start = start,
                    End = end,
                    TotalLength = _target.Length,
                    IsPartial = true
                });
            }
        }
    }
}
