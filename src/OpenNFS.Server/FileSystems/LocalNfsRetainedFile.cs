namespace OpenNFS.Server.FileSystems
{
    using System;
    using Microsoft.Win32.SafeHandles;

    /// <summary>
    /// A file <see cref="LocalNfsFileSystem"/> keeps open after its last name was removed or replaced, so clients that
    /// hold it open keep reading and writing it.
    /// </summary>
    internal sealed class LocalNfsRetainedFile : IDisposable
    {
        internal LocalNfsRetainedFile(string retainedPath, SafeFileHandle handle, bool writable, ulong? fileId)
        {
            ArgumentException.ThrowIfNullOrEmpty(retainedPath);
            ArgumentNullException.ThrowIfNull(handle);
            RetainedPath = retainedPath;
            Handle = handle;
            Writable = writable;
            FileId = fileId;
        }

        internal string RetainedPath { get; }

        internal SafeFileHandle Handle { get; }

        internal bool Writable { get; }

        internal ulong? FileId { get; }

        public void Dispose()
        {
            Handle.Dispose();
        }
    }
}
