using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace ZsyncUnity.Tests
{
    public class ZsyncFormatTests
    {
        [Test]
        public void Md4MatchesKnownVectors()
        {
            Assert.AreEqual("31d6cfe0d16ae931b73c59d7e0c089c0", ZsyncControlWriter.Md4Hex(new byte[0]));
            Assert.AreEqual("bde52cb31de33e46245e05fbdbd6fb24", ZsyncControlWriter.Md4Hex(Encoding.ASCII.GetBytes("a")));
            Assert.AreEqual("a448017aaf21d8525fc10ae87aa6729d", ZsyncControlWriter.Md4Hex(Encoding.ASCII.GetBytes("abc")));
            Assert.AreEqual("d9130a8164549fe818874806e1c7014b", ZsyncControlWriter.Md4Hex(Encoding.ASCII.GetBytes("message digest")));
        }

        [Test]
        public void Sha1MatchesKnownVector()
        {
            Assert.AreEqual("a9993e364706816aba3e25717850c26c9cd0d89d",
                ZsyncSha1.ToHex(ZsyncSha1.Compute(Encoding.ASCII.GetBytes("abc")), 0, 20));
        }

        [Test]
        public void Sha256MatchesKnownVectors()
        {
            Assert.AreEqual("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
                ZsyncSha1.ToHex(ZsyncSha256.Compute(Array.Empty<byte>()), 0, 32));
            Assert.AreEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                ZsyncSha1.ToHex(ZsyncSha256.Compute(Encoding.ASCII.GetBytes("abc")), 0, 32));
            Assert.AreEqual("248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1",
                ZsyncSha1.ToHex(ZsyncSha256.Compute(Encoding.ASCII.GetBytes(
                    "abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq")), 0, 32));
        }

        [Test]
        public void ControlUrlAcceptsFileAndDirectoryUrls()
        {
            Assert.AreEqual("https://cdn/data.bin.zsync", ZsyncUtil.ControlUrlFor("https://cdn/data.bin"));
            Assert.AreEqual("https://cdn/data.bin.zsync?v=7", ZsyncUtil.ControlUrlFor("https://cdn/data.bin?v=7"));
            Assert.AreEqual("https://cdn/data.bin.zsync", ZsyncUtil.ControlUrlFor("https://cdn/data.bin.zsync"));
        }

        [Test]
        public void ParserReadsChecksumsWithoutShifting()
        {
            var target = new byte[2048 * 3 + 17];
            for (var i = 0; i < target.Length; i++)
            {
                target[i] = (byte)(i * 31 + 7);
            }

            var controlBytes = ZsyncControlWriter.Create(target, 2048, "http://cdn/data.bin", 2, 2, 5, true);
            var control = ZsyncControlFile.Parse(controlBytes);

            Assert.AreEqual(2048, control.BlockSize);
            Assert.AreEqual(target.Length, control.Length);
            Assert.AreEqual(4, control.BlockCount);
            Assert.AreEqual(2, control.SequenceMatches);
            Assert.AreEqual(2, control.WeakChecksumBytes);
            Assert.AreEqual(5, control.StrongChecksumBytes);

            for (var b = 0; b < control.BlockCount; b++)
            {
                var offset = b * 2048;
                var length = Math.Min(2048, target.Length - offset);
                var padded = new byte[2048];
                Buffer.BlockCopy(target, offset, padded, 0, length);
                var rsum = ZsyncControlWriter.Rsum(padded);
                Assert.AreEqual(control.GetWeakKey(rsum.Item1, rsum.Item2), control.WeakKeys[b], "weak key for block " + b);

                var digest = new byte[16];
                ZsyncMd4.Compute(padded, 0, padded.Length, digest, 0);
                for (var i = 0; i < 5; i++)
                {
                    Assert.AreEqual(digest[i], control.StrongChecksums[b * 5 + i], "strong byte " + i + " for block " + b);
                }
            }
        }
    }

    /// <summary>Test-only .zsync writer, mirroring what zsyncmake and zsync2 emit.</summary>
    internal static class ZsyncControlWriter
    {
        public static string Md4Hex(byte[] data)
        {
            var digest = new byte[16];
            ZsyncMd4.Compute(data, 0, data.Length, digest, 0);
            return ZsyncSha1.ToHex(digest, 0, digest.Length);
        }

        public static byte[] Create(
            byte[] target,
            int blockSize,
            string url,
            int seqMatches,
            int weakBytes,
            int strongBytes,
            bool useFileHash)
        {
            var blockCount = target.Length == 0 ? 0 : (target.Length + blockSize - 1) / blockSize;
            var body = new MemoryStream();
            var padded = new byte[blockSize];
            for (var b = 0; b < blockCount; b++)
            {
                Array.Clear(padded, 0, padded.Length);
                Buffer.BlockCopy(target, b * blockSize, padded, 0, Math.Min(blockSize, target.Length - b * blockSize));
                var rsum = Rsum(padded);
                var a = rsum.Item1 & 0xffff;
                var bb = rsum.Item2 & 0xffff;
                var full = (a << 16) | bb;
                var truncated = (uint)(full >> (8 * (4 - weakBytes)));
                for (var i = weakBytes - 1; i >= 0; i--)
                {
                    body.WriteByte((byte)(truncated >> (i * 8)));
                }

                var digest = new byte[16];
                ZsyncMd4.Compute(padded, 0, padded.Length, digest, 0);
                body.Write(digest, 0, strongBytes);
            }

            var header = new StringBuilder();
            header.Append("zsync: 0.6.2\n");
            header.Append("Filename: ").Append(Path.GetFileName(url)).Append('\n');
            header.Append("Blocksize: ").Append(blockSize).Append('\n');
            header.Append("Length: ").Append(target.Length).Append('\n');
            header.Append("Hash-Lengths: ").Append(seqMatches).Append(',').Append(weakBytes).Append(',').Append(strongBytes).Append('\n');
            header.Append("URL: ").Append(url).Append('\n');
            if (useFileHash)
            {
                header.Append("Strong-Hash-Algorithm: MD4\n");
                header.Append("File-Hash: SHA-256:")
                    .Append(ZsyncSha1.ToHex(ZsyncSha256.Compute(target), 0, 32)).Append('\n');
            }
            else
            {
                header.Append("SHA-1: ").Append(ZsyncSha1.ToHex(ZsyncSha1.Compute(target), 0, 20)).Append('\n');
            }
            header.Append('\n');

            var result = new MemoryStream();
            var headerBytes = Encoding.UTF8.GetBytes(header.ToString());
            result.Write(headerBytes, 0, headerBytes.Length);
            body.Position = 0;
            body.CopyTo(result);
            return result.ToArray();
        }

        public static Tuple<ushort, ushort> Rsum(byte[] data)
        {
            ushort a = 0;
            ushort b = 0;
            for (var i = 0; i < data.Length; i++)
            {
                a = (ushort)(a + data[i]);
                b = (ushort)(b + (data.Length - i) * data[i]);
            }

            return Tuple.Create(a, b);
        }
    }
}
