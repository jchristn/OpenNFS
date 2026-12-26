namespace OpenNFS.Server
{
    using System;

    /// <summary>
    /// Describes a resolved host-local source path for export validation and later request handling.
    /// </summary>
    public sealed class NfsPathInfo
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsPathInfo"/> class.
        /// </summary>
        /// <param name="path">Host-local source path.</param>
        /// <param name="kind">
        /// Resolved path kind.
        /// Default value: <see cref="NfsPathKind.Missing"/>.
        /// </param>
        /// <param name="length">
        /// Best-known byte length for the resolved path.
        /// Default value: <c>0</c>.
        /// </param>
        /// <param name="accessTimeUtc">
        /// Best-known last-access timestamp for the resolved path, in UTC.
        /// Default value: <c>null</c>.
        /// </param>
        /// <param name="modificationTimeUtc">
        /// Best-known last-modification timestamp for the resolved path, in UTC.
        /// Default value: <c>null</c>.
        /// </param>
        /// <param name="changeTimeUtc">
        /// Best-known metadata-change timestamp for the resolved path, in UTC.
        /// Default value: <c>null</c>.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is empty or whitespace.</exception>
        public NfsPathInfo(
            string path,
            NfsPathKind kind = NfsPathKind.Missing,
            ulong length = 0,
            DateTimeOffset? accessTimeUtc = null,
            DateTimeOffset? modificationTimeUtc = null,
            DateTimeOffset? changeTimeUtc = null)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("The path information must contain a non-empty source path.", nameof(path));
            }

            Path = path;
            Kind = kind;
            Length = length;
            AccessTimeUtc = accessTimeUtc;
            ModificationTimeUtc = modificationTimeUtc;
            ChangeTimeUtc = changeTimeUtc;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsPathInfo"/> class with explicit permission mode bits.
        /// </summary>
        /// <param name="path">Host-local source path.</param>
        /// <param name="kind">Resolved path kind.</param>
        /// <param name="length">Best-known byte length for the resolved path.</param>
        /// <param name="accessTimeUtc">Best-known last-access timestamp for the resolved path, in UTC.</param>
        /// <param name="modificationTimeUtc">Best-known last-modification timestamp for the resolved path, in UTC.</param>
        /// <param name="changeTimeUtc">Best-known metadata-change timestamp for the resolved path, in UTC.</param>
        /// <param name="mode">
        /// Permission and mode bits (the low 12 bits of a POSIX mode, for example <c>0644</c> octal) reported to clients,
        /// or <c>null</c> to report the server defaults (<c>0644</c> for files, <c>0755</c> for directories, <c>0777</c> for symbolic links).
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is empty or whitespace.</exception>
        public NfsPathInfo(
            string path,
            NfsPathKind kind,
            ulong length,
            DateTimeOffset? accessTimeUtc,
            DateTimeOffset? modificationTimeUtc,
            DateTimeOffset? changeTimeUtc,
            uint? mode)
            : this(path, kind, length, accessTimeUtc, modificationTimeUtc, changeTimeUtc)
        {
            Mode = mode.HasValue ? mode.Value & 0xFFFU : null;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsPathInfo"/> class with permission mode bits and a stable object identity.
        /// </summary>
        /// <param name="path">Host source identifier (a path, or an opaque identifier for hosts that implement <c>INfsObjectIdentity</c>).</param>
        /// <param name="kind">Resolved path kind.</param>
        /// <param name="length">Best-known byte length for the resolved path.</param>
        /// <param name="accessTimeUtc">Best-known last-access timestamp for the resolved path, in UTC.</param>
        /// <param name="modificationTimeUtc">Best-known last-modification timestamp for the resolved path, in UTC.</param>
        /// <param name="changeTimeUtc">Best-known metadata-change timestamp for the resolved path, in UTC.</param>
        /// <param name="mode">Permission and mode bits reported to clients, or <c>null</c> to report the server defaults.</param>
        /// <param name="identity">
        /// Stable host-defined identity of the object that survives renames, or <c>null</c>. The server copies it into the
        /// filehandle targets it mints for the object (<see cref="NfsFileHandleTarget.StableIdentity"/>) and, for hosts that
        /// implement <c>INfsObjectIdentity</c>, keys NFSv4 open, lock, and delegation state by it.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is empty or whitespace.</exception>
        public NfsPathInfo(
            string path,
            NfsPathKind kind,
            ulong length,
            DateTimeOffset? accessTimeUtc,
            DateTimeOffset? modificationTimeUtc,
            DateTimeOffset? changeTimeUtc,
            uint? mode,
            NfsFileHandleIdentity? identity)
            : this(path, kind, length, accessTimeUtc, modificationTimeUtc, changeTimeUtc, mode)
        {
            Identity = identity;
        }

        /// <summary>
        /// Gets the host-local source path that was resolved.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// Gets the resolved kind for the source path.
        /// </summary>
        public NfsPathKind Kind { get; }

        /// <summary>
        /// Gets the best-known byte length for the resolved path.
        /// </summary>
        public ulong Length { get; }

        /// <summary>
        /// Gets the best-known last-access timestamp for the resolved path, in UTC.
        /// </summary>
        public DateTimeOffset? AccessTimeUtc { get; }

        /// <summary>
        /// Gets the best-known last-modification timestamp for the resolved path, in UTC.
        /// </summary>
        public DateTimeOffset? ModificationTimeUtc { get; }

        /// <summary>
        /// Gets the best-known metadata-change timestamp for the resolved path, in UTC.
        /// </summary>
        public DateTimeOffset? ChangeTimeUtc { get; }

        /// <summary>
        /// Gets the permission and mode bits (low 12 bits of a POSIX mode) reported to clients, or <c>null</c> when the server defaults apply.
        /// </summary>
        public uint? Mode { get; }

        /// <summary>
        /// Gets the stable host-defined identity of the object, or <c>null</c> when the host did not supply one.
        /// </summary>
        public NfsFileHandleIdentity? Identity { get; }

        /// <summary>
        /// Gets the number of hard links to the object (the NFS numlinks attribute), or <c>null</c> to report the server
        /// defaults (<c>2</c> for directories, <c>1</c> otherwise).
        /// </summary>
        public uint? LinkCount { get; init; }

        /// <summary>
        /// Gets the host's number for the object (the NFS fileid attribute: NFSv3 <c>fileid3</c>, NFSv4 <c>fileid</c>),
        /// or <c>null</c> to let the server derive one from the filehandle target. It must be unique among the export's live
        /// objects and must not change while the object exists, also across renames: clients treat a handle whose fileid
        /// changes as stale. Hard links to one object report the same value. The derived value is a hash of the target's
        /// stable identity, which follows the object across renames, or, for a host with no stable identity, of its source
        /// path, which a rename changes. Every NFS version derives the same value for one object.
        /// </summary>
        public ulong? FileId { get; init; }

        /// <summary>
        /// Gets the numeric user id of the owner, or null when the host does not report one. NFSv3 attributes carry it; null is
        /// sent as 0. NFSv4 takes the owner from <see cref="Abstractions.Capabilities.INfsIdMapper"/> instead.
        /// </summary>
        public uint? Uid { get; init; }

        /// <summary>
        /// Gets the numeric group id of the object, or null when the host does not report one. NFSv3 attributes carry it; null
        /// is sent as 0. NFSv4 takes the group from <see cref="Abstractions.Capabilities.INfsIdMapper"/> instead.
        /// </summary>
        public uint? Gid { get; init; }

        /// <summary>
        /// Gets the kind of special file the path is (a named pipe, a socket or a device), or <c>null</c> when it is not one.
        /// A host that sets it also reports <see cref="Kind"/> as <see cref="NfsPathKind.Other"/>; the server then serves the
        /// object as that NFS file type instead of refusing it as an unsupported object.
        /// </summary>
        public NfsSpecialFileKind? SpecialFileKind { get; init; }

        /// <summary>
        /// Gets a value indicating whether the source path currently exists.
        /// </summary>
        public bool Exists
        {
            get
            {
                return Kind != NfsPathKind.Missing;
            }
        }
    }
}
