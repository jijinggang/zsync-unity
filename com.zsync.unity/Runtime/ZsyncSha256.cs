namespace ZsyncUnity
{
    /// <summary>Incremental SHA-256 (FIPS 180-2) used for whole-file verification.</summary>
    internal sealed class ZsyncSha256
    {
        private const int BlockLength = 64;

        private static readonly uint[] K =
        {
            0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
            0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
            0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
            0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
            0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
            0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
            0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
            0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
        };

        private uint _h0 = 0x6a09e667;
        private uint _h1 = 0xbb67ae85;
        private uint _h2 = 0x3c6ef372;
        private uint _h3 = 0xa54ff53a;
        private uint _h4 = 0x510e527f;
        private uint _h5 = 0x9b05688c;
        private uint _h6 = 0x1f83d9ab;
        private uint _h7 = 0x5be0cd19;

        private readonly byte[] _buffer = new byte[BlockLength];
        private readonly uint[] _w = new uint[64];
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

        /// <summary>Writes the 32-byte digest and resets the instance.</summary>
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
                _buffer[63 - i] = (byte)(bitCount >> (8 * i));
            }

            Transform(_buffer, 0);

            WriteUInt32(_h0, destination, destinationOffset);
            WriteUInt32(_h1, destination, destinationOffset + 4);
            WriteUInt32(_h2, destination, destinationOffset + 8);
            WriteUInt32(_h3, destination, destinationOffset + 12);
            WriteUInt32(_h4, destination, destinationOffset + 16);
            WriteUInt32(_h5, destination, destinationOffset + 20);
            WriteUInt32(_h6, destination, destinationOffset + 24);
            WriteUInt32(_h7, destination, destinationOffset + 28);

            Reset();
        }

        public static byte[] Compute(byte[] data)
        {
            var sha256 = new ZsyncSha256();
            sha256.Update(data, 0, data.Length);
            var digest = new byte[32];
            sha256.Final(digest, 0);
            return digest;
        }

        private void Reset()
        {
            _h0 = 0x6a09e667;
            _h1 = 0xbb67ae85;
            _h2 = 0x3c6ef372;
            _h3 = 0xa54ff53a;
            _h4 = 0x510e527f;
            _h5 = 0x9b05688c;
            _h6 = 0x1f83d9ab;
            _h7 = 0x5be0cd19;
            _bufferLength = 0;
            _byteCount = 0;
        }

        private void Transform(byte[] block, int offset)
        {
            for (var i = 0; i < 16; i++)
            {
                var p = offset + i * 4;
                _w[i] = (uint)((block[p] << 24) | (block[p + 1] << 16) | (block[p + 2] << 8) | block[p + 3]);
            }

            for (var i = 16; i < 64; i++)
            {
                var s0 = Rotate(_w[i - 15], 7) ^ Rotate(_w[i - 15], 18) ^ (_w[i - 15] >> 3);
                var s1 = Rotate(_w[i - 2], 17) ^ Rotate(_w[i - 2], 19) ^ (_w[i - 2] >> 10);
                _w[i] = _w[i - 16] + s0 + _w[i - 7] + s1;
            }

            var a = _h0;
            var b = _h1;
            var c = _h2;
            var d = _h3;
            var e = _h4;
            var f = _h5;
            var g = _h6;
            var h = _h7;

            for (var i = 0; i < 64; i++)
            {
                var s1 = Rotate(e, 6) ^ Rotate(e, 11) ^ Rotate(e, 25);
                var ch = (e & f) ^ (~e & g);
                var temp1 = h + s1 + ch + K[i] + _w[i];
                var s0 = Rotate(a, 2) ^ Rotate(a, 13) ^ Rotate(a, 22);
                var maj = (a & b) ^ (a & c) ^ (b & c);
                var temp2 = s0 + maj;

                h = g;
                g = f;
                f = e;
                e = d + temp1;
                d = c;
                c = b;
                b = a;
                a = temp1 + temp2;
            }

            _h0 += a;
            _h1 += b;
            _h2 += c;
            _h3 += d;
            _h4 += e;
            _h5 += f;
            _h6 += g;
            _h7 += h;
        }

        private static uint Rotate(uint x, int s)
        {
            return (x >> s) | (x << (32 - s));
        }

        private static void WriteUInt32(uint v, byte[] data, int offset)
        {
            data[offset] = (byte)(v >> 24);
            data[offset + 1] = (byte)(v >> 16);
            data[offset + 2] = (byte)(v >> 8);
            data[offset + 3] = (byte)v;
        }
    }
}
