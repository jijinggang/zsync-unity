using System;
using System.Collections.Generic;

namespace ZsyncUnity
{
    /// <summary>
    /// rsync-style rolling matcher over a local seed file. A weak hit is confirmed with the
    /// truncated MD4 block checksum. Hash-Lengths sequence matching is honoured when enabled.
    /// </summary>
    internal sealed class ZsyncBlockMatcher
    {
        private const int DefaultChunkSize = 4 * 1024 * 1024;

        private readonly ZsyncControlFile _control;
        private readonly int _blockSize;
        private readonly int _minimumBlockLength;
        private readonly int _required;
        private readonly uint _weakMask;
        private readonly bool[] _claimed;
        private readonly Dictionary<uint, List<int>> _buckets;
        private int _claimedCount;

        public ZsyncBlockMatcher(ZsyncControlFile control)
        {
            _control = control;
            _blockSize = control.BlockSize;
            _minimumBlockLength = control.BlockCount == 0
                ? 0
                : (int)control.GetBlockLength(control.BlockCount - 1);
            _required = control.SequenceMatches;
            _weakMask = control.WeakChecksumBytes == 4 ? uint.MaxValue : (1u << (8 * control.WeakChecksumBytes)) - 1;
            _claimed = new bool[control.BlockCount];
            _buckets = new Dictionary<uint, List<int>>(Math.Max(16, control.BlockCount));

            for (var i = 0; i < control.BlockCount; i++)
            {
                var key = control.WeakKeys[i] & _weakMask;
                if (!_buckets.TryGetValue(key, out var list))
                {
                    list = new List<int>(1);
                    _buckets[key] = list;
                }

                list.Add(i);
            }
        }

        public int ClaimCount
        {
            get { return _claimedCount; }
        }

        public void MarkClaimed(int block)
        {
            if (block >= 0 && block < _claimed.Length && !_claimed[block])
            {
                _claimed[block] = true;
                _claimedCount++;
            }
        }

        public void Scan(IZsyncFile source, long sourceLength, Action<int, long> onMatch, Action onProgress)
        {
            if (_control.BlockCount == 0 || sourceLength <= 0)
            {
                return;
            }

            var chunkSize = DefaultChunkSize;
            var buffer = new byte[chunkSize + _blockSize * 2 + 16];
            var zeroPad = new byte[_blockSize];
            var digest = new byte[16];
            var md4 = new ZsyncMd4();
            var matches = new List<int>(8);
            var progressCounter = 0;
            var basePosition = 0L;

            while (basePosition < sourceLength)
            {
                var positionsInChunk = (int)Math.Min(chunkSize, sourceLength - basePosition);
                var bytesToRead = (int)Math.Min(buffer.Length, sourceLength - basePosition);
                var read = source.ReadAt(basePosition, buffer, 0, bytesToRead);
                if (read <= 0)
                {
                    break;
                }

                for (var i = read; i < buffer.Length; i++)
                {
                    buffer[i] = 0;
                }

                var pos = 0;
                var haveRolling = false;
                uint a = 0;
                uint b = 0;

                while (pos < positionsInChunk)
                {
                    var available = sourceLength - (basePosition + pos);
                    if (available <= 0)
                    {
                        break;
                    }

                    // A window that runs past this read belongs to the next chunk.
                    if (pos + _blockSize > read && available >= _blockSize)
                    {
                        break;
                    }

                    var windowLength = (int)Math.Min(_blockSize, available);
                    if (!haveRolling)
                    {
                        ComputeRolling(buffer, pos, _blockSize, out a, out b);
                        haveRolling = true;
                    }

                    matches.Clear();
                    var weakKey = _control.GetWeakKey(a, b) & _weakMask;
                    if (_buckets.TryGetValue(weakKey, out var candidates))
                    {
                        for (var i = 0; i < candidates.Count; i++)
                        {
                            var id = candidates[i];
                            if (_claimed[id] || _control.GetBlockLength(id) != windowLength)
                            {
                                continue;
                            }

                            if (!SequenceCompatible(buffer, id, pos, read))
                            {
                                continue;
                            }

                            ComputeBlockDigest(md4, digest, buffer, pos, _blockSize, zeroPad);
                            if (StrongEquals(id, digest))
                            {
                                matches.Add(id);
                            }
                        }
                    }

                    if (matches.Count > 0)
                    {
                        for (var i = 0; i < matches.Count; i++)
                        {
                            var id = matches[i];
                            if (_claimed[id])
                            {
                                continue;
                            }

                            MarkClaimed(id);
                            onMatch(id, basePosition + pos);
                        }

                        pos += _blockSize;
                        haveRolling = false;
                    }
                    else
                    {
                        if (available <= _minimumBlockLength ||
                            (pos + _blockSize >= read && available > _blockSize) ||
                            pos + _blockSize + 1 >= buffer.Length)
                        {
                            break;
                        }

                        RollingUpdate(ref a, ref b, buffer[pos], buffer[pos + _blockSize], _blockSize);
                        pos++;
                    }

                    if (++progressCounter >= 16384)
                    {
                        progressCounter = 0;
                        onProgress?.Invoke();
                    }
                }

                // Always progress: when the last window of this chunk was too short, move
                // its start into the next chunk.
                basePosition += Math.Max(1, Math.Min(positionsInChunk, read));
                onProgress?.Invoke();
            }
        }

        private bool SequenceCompatible(byte[] buffer, int id, int pos, int read)
        {
            if (_required <= 1)
            {
                return true;
            }

            // zsync's sequence rule: after matching block id at this position, the next
            // window in the seed must equal target block id+1. Confirming both here removes
            // false positives on very short checksums and lets the scan skip two blocks.
            if (id + 1 >= _control.BlockCount)
            {
                return false;
            }

            var nextPos = pos + _blockSize;
            var nextLength = (int)_control.GetBlockLength(id + 1);
            if (nextPos + nextLength > read)
            {
                return false;
            }

            var nextDigest = new byte[16];
            var md4 = new ZsyncMd4();
            md4.Update(buffer, nextPos, nextLength);
            if (nextLength < _blockSize)
            {
                md4.Update(new byte[_blockSize - nextLength], 0, _blockSize - nextLength);
            }

            md4.Final(nextDigest, 0);
            return StrongEquals(id + 1, nextDigest);
        }

        private bool StrongEquals(int id, byte[] digest)
        {
            var start = id * _control.StrongChecksumBytes;
            for (var i = 0; i < _control.StrongChecksumBytes; i++)
            {
                if (_control.StrongChecksums[start + i] != digest[i])
                {
                    return false;
                }
            }

            return true;
        }

        private static void ComputeRolling(byte[] data, int offset, int length, out uint a, out uint b)
        {
            uint sumA = 0;
            uint sumB = 0;
            for (var i = 0; i < length; i++)
            {
                var c = data[offset + i];
                sumA = (sumA + c) & 0xFFFFu;
                sumB = (sumB + (uint)(length - i) * c) & 0xFFFFu;
            }

            a = sumA;
            b = sumB;
        }

        private static void RollingUpdate(ref uint a, ref uint b, byte oldByte, byte newByte, int blockSize)
        {
            a = (a + newByte - oldByte) & 0xFFFFu;
            b = (b + a - (uint)oldByte * (uint)blockSize) & 0xFFFFu;
        }

        private static void ComputeBlockDigest(
            ZsyncMd4 md4,
            byte[] digest,
            byte[] data,
            int offset,
            int length,
            byte[] zeroPad)
        {
            md4.Update(data, offset, length);
            if (length < zeroPad.Length)
            {
                md4.Update(zeroPad, 0, zeroPad.Length - length);
            }

            md4.Final(digest, 0);
        }
    }
}
