using System;

namespace ZsyncUnity
{
    internal interface IZsyncStorage
    {
        bool FileExists(string path);
        long GetFileLength(string path);
        IZsyncFile OpenRead(string path);
        IZsyncFile OpenWrite(string path, long length);
        void EnsureDirectoryForFile(string path);
        void Delete(string path);
        void Move(string sourcePath, string destinationPath);
    }

    internal interface IZsyncFile : IDisposable
    {
        long Length { get; }
        int ReadAt(long offset, byte[] buffer, int bufferOffset, int count);
        void WriteAt(long offset, byte[] buffer, int bufferOffset, int count);
        void Flush();
    }
}
