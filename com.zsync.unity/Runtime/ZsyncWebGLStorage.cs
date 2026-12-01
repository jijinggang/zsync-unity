#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using WeChatWASM;

namespace ZsyncUnity
{
    /// <summary>
    /// WeChat mini-game storage through wx.getFileSystemManager(). Persisted files must
    /// live below USER_DATA_PATH. Other WebGL builds fall back to Unity's Emscripten FS.
    /// </summary>
    internal sealed class ZsyncWebGLStorage : IZsyncStorage
    {
        private readonly WXFileSystemManager _wx;
        private readonly FileZsyncStorage _fallback = new FileZsyncStorage();

        public ZsyncWebGLStorage()
        {
            try
            {
                if (!string.IsNullOrEmpty(WX.env.USER_DATA_PATH))
                {
                    _wx = WX.GetFileSystemManager();
                }
            }
            catch
            {
                _wx = null;
            }
        }

        private bool UseWx
        {
            get { return _wx != null; }
        }

        private static string WxPath(string path)
        {
            var root = WX.env.USER_DATA_PATH;
            if (string.IsNullOrEmpty(root))
            {
                return path;
            }

            if (path.StartsWith(root, StringComparison.Ordinal))
            {
                return path;
            }

            return root.TrimEnd('/') + (path.StartsWith("/", StringComparison.Ordinal) ? path : "/" + path);
        }

        public bool FileExists(string path)
        {
            if (!UseWx)
            {
                return _fallback.FileExists(path);
            }

            try
            {
                return _wx.AccessSync(WxPath(path)) == "access:ok";
            }
            catch
            {
                return false;
            }
        }

        public long GetFileLength(string path)
        {
            if (!UseWx)
            {
                return _fallback.GetFileLength(path);
            }

            using (var file = new WxFile(_wx, WxPath(path), false, 0))
            {
                return file.Length;
            }
        }

        public IZsyncFile OpenRead(string path)
        {
            if (!UseWx)
            {
                return _fallback.OpenRead(path);
            }

            return new WxFile(_wx, WxPath(path), false, 0);
        }

        public IZsyncFile OpenWrite(string path, long length)
        {
            if (!UseWx)
            {
                return _fallback.OpenWrite(path, length);
            }

            var wxPath = WxPath(path);
            EnsureDirectoryForFile(path);
            Delete(path);
            return new WxFile(_wx, wxPath, true, length);
        }

        public void EnsureDirectoryForFile(string path)
        {
            if (!UseWx)
            {
                _fallback.EnsureDirectoryForFile(path);
                return;
            }

            var wxPath = WxPath(path).Replace('\\', '/');
            var slash = wxPath.LastIndexOf('/');
            if (slash > 0)
            {
                _wx.MkdirSync(wxPath.Substring(0, slash), true);
            }
        }

        public void Delete(string path)
        {
            if (!UseWx)
            {
                _fallback.Delete(path);
                return;
            }

            var wxPath = WxPath(path);
            try
            {
                if (_wx.AccessSync(wxPath) == "access:ok")
                {
                    _wx.UnlinkSync(wxPath);
                }
            }
            catch
            {
                // Missing files are already in the desired state.
            }
        }

        public void Move(string sourcePath, string destinationPath)
        {
            if (!UseWx)
            {
                _fallback.Move(sourcePath, destinationPath);
                return;
            }

            Delete(destinationPath);
            _wx.RenameSync(WxPath(sourcePath), WxPath(destinationPath));
        }

        private sealed class WxFile : IZsyncFile
        {
            private readonly WXFileSystemManager _fs;
            private readonly string _path;
            private readonly string _fd;
            private bool _disposed;

            public WxFile(WXFileSystemManager fs, string path, bool writable, long length)
            {
                _fs = fs;
                _path = path;
                _fd = fs.OpenSync(new OpenSyncOption
                {
                    filePath = path,
                    flag = writable ? "w+" : "r"
                });

                if (string.IsNullOrEmpty(_fd))
                {
                    throw new ZsyncException("Unable to open " + path + " in WeChat storage.");
                }

                try
                {
                    if (writable)
                    {
                        fs.FtruncateSync(new FtruncateSyncOption
                        {
                            fd = _fd,
                            length = length
                        });
                        Length = length;
                    }
                    else
                    {
                        var stats = fs.FstatSync(new FstatSyncOption { fd = _fd });
                        Length = stats == null ? 0 : stats.size;
                    }
                }
                catch
                {
                    Close();
                    throw;
                }
            }

            public long Length { get; private set; }

            public int ReadAt(long offset, byte[] buffer, int bufferOffset, int count)
            {
                if (count <= 0 || offset >= Length)
                {
                    return 0;
                }

                count = (int)Math.Min(count, Length - offset);
                var data = _fs.ReadFileSync(_path, offset, count);
                if (data == null || data.Length == 0)
                {
                    return 0;
                }

                var bytesRead = Math.Min(count, data.Length);
                Buffer.BlockCopy(data, 0, buffer, bufferOffset, bytesRead);
                return bytesRead;
            }

            public void WriteAt(long offset, byte[] buffer, int bufferOffset, int count)
            {
                _fs.WriteSync(new WriteSyncOption
                {
                    fd = _fd,
                    data = buffer,
                    offset = bufferOffset,
                    length = count,
                    position = offset
                });

                if (offset + count > Length)
                {
                    Length = offset + count;
                }
            }

            public void Flush()
            {
            }

            public void Dispose()
            {
                Close();
            }

            private void Close()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                try
                {
                    _fs.CloseSync(new CloseSyncOption { fd = _fd });
                }
                catch
                {
                    // Closing an already-closed handle is harmless during cleanup.
                }
            }
        }
    }
}
#endif
