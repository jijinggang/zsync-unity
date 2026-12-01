using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ZsyncUnity
{
    internal sealed class ZsyncControlFile
    {
        public int BlockSize { get; private set; }
        public long Length { get; private set; }
        public int SequenceMatches { get; private set; }
        public int WeakChecksumBytes { get; private set; }
        public int StrongChecksumBytes { get; private set; }
        public int BlockCount { get; private set; }
        public string Filename { get; private set; }
        public string Url { get; private set; }
        public string FileHashAlgorithm { get; private set; }
        public byte[] FileHash { get; private set; }

        public uint[] WeakKeys { get; private set; }
        public byte[] StrongChecksums { get; private set; }

        public static ZsyncControlFile Parse(byte[] data)
        {
            if (data == null || data.Length == 0)
            {
                throw new ZsyncProtocolException("The .zsync control file is empty.");
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var bodyOffset = ParseHeaders(data, headers);

            string value;
            var control = new ZsyncControlFile();

            if (!headers.TryGetValue("Blocksize", out value) ||
                !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var blockSize) ||
                blockSize <= 0)
            {
                throw new ZsyncProtocolException("The .zsync control file has no valid Blocksize header.");
            }

            if (!headers.TryGetValue("Length", out value) ||
                !long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) ||
                length < 0)
            {
                throw new ZsyncProtocolException("The .zsync control file has no valid Length header.");
            }

            var sequenceMatches = 1;
            var weakBytes = 4;
            var strongBytes = 16;
            if (headers.TryGetValue("Hash-Lengths", out value))
            {
                var parts = value.Split(',');
                if (parts.Length != 3 ||
                    !int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out sequenceMatches) ||
                    !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out weakBytes) ||
                    !int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out strongBytes))
                {
                    throw new ZsyncProtocolException("The .zsync Hash-Lengths header is invalid: " + value);
                }
            }

            if (sequenceMatches < 1 || sequenceMatches > 2)
            {
                throw new ZsyncProtocolException("Unsupported zsync sequence-match count: " + sequenceMatches);
            }

            if (weakBytes < 1 || weakBytes > 4)
            {
                throw new ZsyncProtocolException("Unsupported zsync weak checksum length: " + weakBytes);
            }

            if (strongBytes < 1 || strongBytes > 16)
            {
                throw new ZsyncProtocolException("Unsupported zsync strong checksum length: " + strongBytes);
            }

            headers.TryGetValue("Filename", out value);
            control.Filename = value;

            headers.TryGetValue("URL", out value);
            control.Url = value;

            if (headers.TryGetValue("Strong-Hash-Algorithm", out value) &&
                !string.Equals(value.Trim(), "MD4", StringComparison.OrdinalIgnoreCase))
            {
                throw new ZsyncProtocolException(
                    "Unsupported zsync strong hash algorithm: " + value + ". Only MD4 is supported.");
            }

            string fileHashAlgorithm;
            byte[] fileHash;
            if (headers.TryGetValue("File-Hash", out value))
            {
                var colon = value.IndexOf(':');
                if (colon <= 0)
                {
                    throw new ZsyncProtocolException("The .zsync File-Hash header is invalid: " + value);
                }

                fileHashAlgorithm = value.Substring(0, colon).Trim().ToUpperInvariant();
                if (fileHashAlgorithm != "SHA-1" && fileHashAlgorithm != "SHA-256")
                {
                    throw new ZsyncProtocolException(
                        "Unsupported zsync whole-file hash algorithm: " + fileHashAlgorithm);
                }

                if (!TryParseHex(value.Substring(colon + 1).Trim(), out fileHash))
                {
                    throw new ZsyncProtocolException("The .zsync File-Hash header is not valid hexadecimal.");
                }
            }
            else if (headers.TryGetValue("SHA-1", out value))
            {
                fileHashAlgorithm = "SHA-1";
                if (!TryParseHex(value, out fileHash))
                {
                    throw new ZsyncProtocolException("The .zsync SHA-1 header is not valid hexadecimal.");
                }
            }
            else
            {
                throw new ZsyncProtocolException(
                    "The .zsync control file has no File-Hash or SHA-1 header.");
            }

            var expectedFileHashLength = fileHashAlgorithm == "SHA-256" ? 32 : 20;
            if (fileHash.Length != expectedFileHashLength)
            {
                throw new ZsyncProtocolException(
                    "The .zsync whole-file hash has the wrong length for " + fileHashAlgorithm + ".");
            }

            var blockCount64 = length == 0 ? 0L : (length + blockSize - 1) / blockSize;
            if (blockCount64 > int.MaxValue)
            {
                throw new ZsyncProtocolException("The target file has too many zsync blocks.");
            }

            var blockCount = (int)blockCount64;
            var recordSize = weakBytes + strongBytes;
            var needed = (long)blockCount * recordSize;
            if (needed > data.Length - bodyOffset)
            {
                throw new ZsyncProtocolException(
                    "The .zsync control file is truncated: expected " + needed + " checksum bytes, found " +
                    (data.Length - bodyOffset) + ".");
            }

            control.BlockSize = blockSize;
            control.Length = length;
            control.SequenceMatches = sequenceMatches;
            control.WeakChecksumBytes = weakBytes;
            control.StrongChecksumBytes = strongBytes;
            control.BlockCount = blockCount;
            control.FileHashAlgorithm = fileHashAlgorithm;
            control.FileHash = fileHash;
            control.WeakKeys = new uint[blockCount];
            var strongChecksumBytes = (long)blockCount * strongBytes;
            if (strongChecksumBytes > int.MaxValue)
            {
                throw new ZsyncProtocolException("The .zsync control file has too many checksum bytes.");
            }

            control.StrongChecksums = new byte[(int)strongChecksumBytes];

            var position = bodyOffset;
            var strongPosition = 0;
            for (var i = 0; i < blockCount; i++)
            {
                uint raw = 0;
                for (var j = 0; j < weakBytes; j++)
                {
                    raw = (raw << 8) | data[position++];
                }

                control.WeakKeys[i] = raw;

                Buffer.BlockCopy(data, position, control.StrongChecksums, strongPosition, strongBytes);
                position += strongBytes;
                strongPosition += strongBytes;
            }

            return control;
        }

        public long GetBlockLength(int blockIndex)
        {
            var offset = (long)blockIndex * BlockSize;
            var remaining = Length - offset;
            return remaining > BlockSize ? BlockSize : remaining;
        }

        public uint GetWeakKey(uint a, uint b)
        {
            var full = ((a & 0xFFFFu) << 16) | (b & 0xFFFFu);
            return full >> (8 * (4 - WeakChecksumBytes));
        }

        private static int ParseHeaders(byte[] data, Dictionary<string, string> headers)
        {
            var position = 0;
            while (position < data.Length)
            {
                var lineStart = position;
                while (position < data.Length && data[position] != (byte)'\n')
                {
                    position++;
                }

                if (position >= data.Length)
                {
                    throw new ZsyncProtocolException("The .zsync header is not terminated by a blank line.");
                }

                var lineEnd = position;
                if (lineEnd > lineStart && data[lineEnd - 1] == (byte)'\r')
                {
                    lineEnd--;
                }

                position++;
                if (lineEnd == lineStart)
                {
                    return position;
                }

                var line = Encoding.UTF8.GetString(data, lineStart, lineEnd - lineStart);
                var colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }

                var key = line.Substring(0, colon).Trim();
                var value = line.Substring(colon + 1).Trim();
                if (key.Length > 0)
                {
                    headers[key] = value;
                }
            }

            throw new ZsyncProtocolException("The .zsync header is not terminated by a blank line.");
        }

        private static bool TryParseHex(string value, out byte[] bytes)
        {
            bytes = null;
            if (value == null || (value.Length & 1) != 0)
            {
                return false;
            }

            bytes = new byte[value.Length / 2];
            for (var i = 0; i < bytes.Length; i++)
            {
                var hi = HexValue(value[i * 2]);
                var lo = HexValue(value[i * 2 + 1]);
                if (hi < 0 || lo < 0)
                {
                    bytes = null;
                    return false;
                }

                bytes[i] = (byte)((hi << 4) | lo);
            }

            return true;
        }

        private static int HexValue(char c)
        {
            if (c >= '0' && c <= '9')
            {
                return c - '0';
            }

            if (c >= 'a' && c <= 'f')
            {
                return c - 'a' + 10;
            }

            if (c >= 'A' && c <= 'F')
            {
                return c - 'A' + 10;
            }

            return -1;
        }
    }
}
