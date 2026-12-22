namespace OpenNFS.Server.Internal.V41
{
    using System;

    /// <summary>
    /// A filehandle resolved against its export, with the path information observed when it was resolved.
    /// </summary>
    internal sealed class Nfs41ResolvedHandle
    {
        internal Nfs41ResolvedHandle(
            OpenNfsExportDefinition export,
            NfsFileHandle fileHandle,
            NfsFileHandleTarget target,
            NfsPathInfo pathInfo)
        {
            ArgumentNullException.ThrowIfNull(export);
            ArgumentNullException.ThrowIfNull(fileHandle);
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(pathInfo);

            Export = export;
            FileHandle = fileHandle;
            Target = target;
            PathInfo = pathInfo;
        }

        internal OpenNfsExportDefinition Export { get; }

        internal NfsFileHandle FileHandle { get; }

        internal NfsFileHandleTarget Target { get; }

        internal NfsPathInfo PathInfo { get; }

        internal string FileKey => Target.ExportPath + "\n" + Target.SourcePath;

        internal Nfs41ResolvedHandle WithPathInfo(NfsPathInfo pathInfo)
        {
            return new Nfs41ResolvedHandle(Export, FileHandle, Target, pathInfo);
        }
    }
}
