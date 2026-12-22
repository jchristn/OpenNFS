namespace OpenNFS.Protocol.V40.Compound
{
    using System;
    using OpenNFS.Server;

    /// <summary>
    /// An object the NFSv4.0 executor told an opaque-identity host to retain because open state refers to it.
    /// </summary>
    internal sealed class Nfs40RetainedObject
    {
        internal Nfs40RetainedObject(string exportPath, string sourcePath, NfsFileHandleIdentity identity)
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
