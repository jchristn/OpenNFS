namespace OpenNFS.Server.Internal.V41
{
    using System;

    /// <summary>
    /// An object the NFSv4.1 server has asked an INfsObjectIdentity host to keep alive while open state refers to it.
    /// </summary>
    internal sealed class Nfs41RetainedObject
    {
        internal Nfs41RetainedObject(string exportPath, string sourcePath, NfsFileHandleIdentity identity)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(exportPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
            ArgumentNullException.ThrowIfNull(identity);
            ExportPath = exportPath;
            SourcePath = sourcePath;
            Identity = identity;
        }

        internal string ExportPath { get; }

        internal string SourcePath { get; }

        internal NfsFileHandleIdentity Identity { get; }
    }
}
