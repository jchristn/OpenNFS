namespace OpenNFS.Server.Internal.V41
{
    using System;
    using OpenNFS.Server.State;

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
            : this(export, fileHandle, target, pathInfo, opaqueIdentity: false)
        {
        }

        internal Nfs41ResolvedHandle(
            OpenNfsExportDefinition export,
            NfsFileHandle fileHandle,
            NfsFileHandleTarget target,
            NfsPathInfo pathInfo,
            bool opaqueIdentity)
        {
            ArgumentNullException.ThrowIfNull(export);
            ArgumentNullException.ThrowIfNull(fileHandle);
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(pathInfo);

            Export = export;
            FileHandle = fileHandle;
            Target = target;
            PathInfo = pathInfo;
            OpaqueIdentity = opaqueIdentity;
        }

        internal OpenNfsExportDefinition Export { get; }

        internal NfsFileHandle FileHandle { get; }

        internal NfsFileHandleTarget Target { get; }

        internal NfsPathInfo PathInfo { get; }

        /// <summary>
        /// Gets a value indicating whether the host declared its source identifiers opaque (INfsObjectIdentity).
        /// </summary>
        internal bool OpaqueIdentity { get; }

        /// <summary>
        /// Gets the key open and lock state is held under: the object's stable identity for opaque hosts, otherwise the
        /// export and source path.
        /// </summary>
        internal string FileKey => OpaqueIdentity
            ? NfsObjectIdentitySupport.BuildStateKey(NfsObjectIdentitySupport.ResolveIdentity(Target, PathInfo))
            : Target.ExportPath + "\n" + Target.SourcePath;

        /// <summary>
        /// Gets the key of this object in the shared state store (docs/clustering.md): the stable identity for hosts with
        /// opaque identity, otherwise the export path and the source path.
        /// </summary>
        internal string StoreFileKey => OpaqueIdentity
            ? NfsStateFileKeys.Create(Identity)
            : NfsStateFileKeys.Create(Target.ExportPath, Target.SourcePath);

        internal NfsFileHandleIdentity Identity => NfsObjectIdentitySupport.ResolveIdentity(Target, PathInfo);

        internal Nfs41ResolvedHandle WithPathInfo(NfsPathInfo pathInfo)
        {
            return new Nfs41ResolvedHandle(Export, FileHandle, Target, pathInfo, OpaqueIdentity);
        }
    }
}
