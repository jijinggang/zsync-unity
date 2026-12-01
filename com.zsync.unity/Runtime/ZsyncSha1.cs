namespace ZsyncUnity
{
    /// <summary>Incremental SHA-1 (FIPS 180-1) used for whole-file verification.</summary>
    internal sealed class ZsyncSha1
    {
        private const int BlockLength = 64;

        private uint _h0 = 0x67452301;
        private uint _h1 = 0xEFCDAB89;
        private uint _h2 = 0x98BADCFE;
        private uint _h3 = 0x10325476;
        private uint _h4 = 0xC3D2E1F0;

        private readonly byte[] _buffer = new byte[BlockLength];
        private readonly uint[] _w = new uint[80];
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

        /// <summary>Returns the 20-byte digest and resets the instance.</summary>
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

            Reset();
        }

        public static byte[] Compute(byte[] data)
        {
            var sha1 = new ZsyncSha1();
            sha1.Update(data, 0, data.Length);
            var digest = new byte[20];
            sha1.Final(digest, 0);
            return digest;
        }

        public static string ToHex(byte[] data, int offset, int count)
        {
            const string hex = "0123456789abcdef";
            var chars = new char[count * 2];
            for (var i = 0; i < count; i++)
            {
                var b = data[offset + i];
                chars[i * 2] = hex[b >> 4];
                chars[i * 2 + 1] = hex[b & 0xF];
            }

            return new string(chars);
        }

        private void Reset()
        {
            _h0 = 0x67452301;
            _h1 = 0xEFCDAB89;
            _h2 = 0x98BADCFE;
            _h3 = 0x10325476;
            _h4 = 0xC3D2E1F0;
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

            for (var i = 16; i < 80; i++)
            {
                _w[i] = Rotate(_w[i - 3] ^ _w[i - 8] ^ _w[i - 14] ^ _w[i - 16], 1);
            }

            var a = _h0;
            var b = _h1;
            var c = _h2;
            var d = _h3;
            var e = _h4;

            for (var i = 0; i < 80; i++)
            {
                uint f;
                uint k;
                if (i < 20)
                {
                    f = (b & c) | (~b & d);
                    k = 0x5A827999;
                }
                else if (i < 40)
                {
                    f = b ^ c ^ d;
                    k = 0x6ED9EBA1;
                }
                else if (i < 60)
                {
                    f = (b & c) | (b & d) | (c & d);
                    k = 0x8F1BBCDC;
                }
                else
                {
                    f = b ^ c ^ d;
                    k = 0xCA62C1D6;
                }

                var temp = Rotate(a, 5) + f + e + k + _w[i];
                e = d;
                d = c;
                c = Rotate(b, 30);
                b = a;
                a = temp;
            }

            _h0 += a;
            _h1 += b;
            _h2 += c;
            _h3 += d;
            _h4 += e;
        }

        private static uint Rotate(uint x, int s)
        {
            return (x << s) | (x >> (32 - s));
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
