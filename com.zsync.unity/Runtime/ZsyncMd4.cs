namespace ZsyncUnity
{
    /// <summary>MD4, used as the strong per-block checksum by the zsync format.</summary>
    internal sealed class ZsyncMd4
    {
        private const int BlockLength = 64;

        private static readonly int[] Shift = { 3, 7, 11, 19, 3, 5, 9, 13, 3, 9, 11, 15 };

        private uint _a = 0x67452301;
        private uint _b = 0xefcdab89;
        private uint _c = 0x98badcfe;
        private uint _d = 0x10325476;

        private readonly byte[] _buffer = new byte[BlockLength];
        private readonly uint[] _x = new uint[16];
        private int _bufferLength;
        private long _byteCount;

        public void Update(byte[] data, int offset, int count)
        {
            _byteCount += count;

            if (_bufferLength > 0)
            {
                var take = System.Math.Min(BlockLength - _bufferLength, count);
                System.Buffer.BlockCopy(data, offset, _buffer, _bufferLength, take);
                _bufferLength += take;
                offset += take;
                count -= take;

                if (_bufferLength == BlockLength)
                {
                    Transform(_buffer, 0);
                    _bufferLength = 0;
                }
            }

            while (count >= BlockLength)
            {
                Transform(data, offset);
                offset += BlockLength;
                count -= BlockLength;
            }

            if (count > 0)
            {
                System.Buffer.BlockCopy(data, offset, _buffer, 0, count);
                _bufferLength = count;
            }
        }

        /// <summary>Returns the 16-byte digest and resets the instance.</summary>
        public void Final(byte[] destination, int destinationOffset)
        {
            var bitCount = (ulong)_byteCount * 8;

            _buffer[_bufferLength++] = 0x80;
            if (_bufferLength > 56)
            {
                for (var i = _bufferLength; i < BlockLength; i++)
                {
                    _buffer[i] = 0;
                }

                Transform(_buffer, 0);
                _bufferLength = 0;
            }

            for (var i = _bufferLength; i < 56; i++)
            {
                _buffer[i] = 0;
            }

            for (var i = 0; i < 8; i++)
            {
                _buffer[56 + i] = (byte)(bitCount >> (8 * i));
            }

            Transform(_buffer, 0);

            WriteUInt32(_a, destination, destinationOffset);
            WriteUInt32(_b, destination, destinationOffset + 4);
            WriteUInt32(_c, destination, destinationOffset + 8);
            WriteUInt32(_d, destination, destinationOffset + 12);

            Reset();
        }

        public static void Compute(byte[] data, int offset, int count, byte[] digest, int digestOffset)
        {
            var md4 = new ZsyncMd4();
            md4.Update(data, offset, count);
            md4.Final(digest, digestOffset);
        }

        private void Reset()
        {
            _a = 0x67452301;
            _b = 0xefcdab89;
            _c = 0x98badcfe;
            _d = 0x10325476;
            _bufferLength = 0;
            _byteCount = 0;
        }

        private void Transform(byte[] block, int offset)
        {
            for (var i = 0; i < 16; i++)
            {
                var p = offset + i * 4;
                _x[i] = (uint)(block[p] | (block[p + 1] << 8) | (block[p + 2] << 16) | (block[p + 3] << 24));
            }

            var a = _a;
            var b = _b;
            var c = _c;
            var d = _d;

            // Round 1: F(b,c,d) = (b & c) | (~b & d)
            for (var i = 0; i < 16; i++)
            {
                var v = (uint)i;
                var f = (b & c) | (~b & d);
                var t = Rotate(a + f + _x[i], Shift[i % 4]);
                a = d;
                d = c;
                c = b;
                b = t;
                v++;
            }

            // Round 2: G(b,c,d) = (b & c) | (b & d) | (c & d)
            for (var i = 0; i < 16; i++)
            {
                var k = (i % 4) * 4 + i / 4;
                var g = (b & c) | (b & d) | (c & d);
                var t = Rotate(a + g + _x[k] + 0x5a827999u, Shift[4 + i % 4]);
                a = d;
                d = c;
                c = b;
                b = t;
            }

            // Round 3: H(b,c,d) = b ^ c ^ d
            int[] order = { 0, 8, 4, 12, 2, 10, 6, 14, 1, 9, 5, 13, 3, 11, 7, 15 };
            for (var i = 0; i < 16; i++)
            {
                var h = b ^ c ^ d;
                var t = Rotate(a + h + _x[order[i]] + 0x6ed9eba1u, Shift[8 + i % 4]);
                a = d;
                d = c;
                c = b;
                b = t;
            }

            _a += a;
            _b += b;
            _c += c;
            _d += d;
        }

        private static uint Rotate(uint x, int s)
        {
            return (x << s) | (x >> (32 - s));
        }

        private static void WriteUInt32(uint v, byte[] data, int offset)
        {
            data[offset] = (byte)v;
            data[offset + 1] = (byte)(v >> 8);
            data[offset + 2] = (byte)(v >> 16);
            data[offset + 3] = (byte)(v >> 24);
        }
    }
}
