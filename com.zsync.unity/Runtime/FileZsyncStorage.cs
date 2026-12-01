using System;
using System.IO;

namespace ZsyncUnity
{
    internal sealed class FileZsyncStorage : IZsyncStorage
    {
        public bool FileExists(string path)
        {
            return !string.IsNullOrEmpty(path) && File.Exists(path);
        }

        public long GetFileLength(string path)
        {
            return new FileInfo(path).Length;
        }

        public IZsyncFile OpenRead(string path)
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return new FileZsyncFile(stream);
        }

        public IZsyncFile OpenWrite(string path, long length)
        {
            var stream = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
            stream.SetLength(length);
            return new FileZsyncFile(stream);
        }

        public void EnsureDirectoryForFile(string path)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        public void Delete(string path)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        public void Move(string sourcePath, string destinationPath)
        {
            if (File.Exists(destinationPath))
            {
                try
                {
                    File.Replace(sourcePath, destinationPath, null);
                    return;
                }
                catch (PlatformNotSupportedException)
                {
                    // Fall back to delete + move on platforms without File.Replace.
                }
                catch (IOException)
                {
                    // Cross-device or unsupported replace; fall back below.
                }
            }

            if (File.Exists(destinationPath))
            {
                File.Delete(destinationPath);
            }

            File.Move(sourcePath, destinationPath);
        }

        private sealed class FileZsyncFile : IZsyncFile
        {
            private readonly FileStream _stream;

            public FileZsyncFile(FileStream stream)
            {
                _stream = stream;
            }

            public long Length
            {
                get { return _stream.Length; }
            }

            public int ReadAt(long offset, byte[] buffer, int bufferOffset, int count)
            {
                _stream.Position = offset;
                var total = 0;
                while (total < count)
                {
                    var read = _stream.Read(buffer, bufferOffset + total, count - total);
                    if (read <= 0)
                    {
                        break;
                    }

                    total += read;
                }

                return total;
            }

            public void WriteAt(long offset, byte[] buffer, int bufferOffset, int count)
            {
                _stream.Position = offset;
                _stream.Write(buffer, bufferOffset, count);
            }

            public void Flush()
            {
                _stream.Flush();
            }

            public void Dispose()
            {
                _stream.Dispose();
            }
        }
    }
}
