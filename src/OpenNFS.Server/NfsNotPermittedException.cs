namespace OpenNFS.Server
{
    using System;
    using OpenNFS.Rpc.HostStatus;

    /// <summary>
    /// Thrown by a host callback that refuses an operation only the owner of the object or a privileged user may do, such as
    /// changing the mode of someone else's file or deleting from a sticky directory. The client gets <c>NFS3ERR_PERM</c>
    /// (RFC 1813 Section 2.6) or <c>NFS4ERR_PERM</c> (RFC 7530 Section 13.1.6.2, RFC 8881 Section 15.1.6.2), which a POSIX
    /// client reports as <c>EPERM</c>.
    /// </summary>
    /// <remarks>
    /// Throw <see cref="UnauthorizedAccessException"/>, the base class, when permission bits or an ACL refuse the access; that
    /// is <c>NFS3ERR_ACCES</c> or <c>NFS4ERR_ACCESS</c>, and <c>EACCES</c> at the client.
    /// </remarks>
    public sealed class NfsNotPermittedException : UnauthorizedAccessException, IHostStatusException
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsNotPermittedException"/> class.
        /// </summary>
        public NfsNotPermittedException()
            : this("The operation is not permitted.")
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsNotPermittedException"/> class.
        /// </summary>
        /// <param name="message">Why. Not sent to the client.</param>
        /// <param name="innerException">The cause, or null.</param>
        public NfsNotPermittedException(string message, Exception? innerException = null)
            : base(message, innerException)
        {
        }

        /// <inheritdoc />
        HostStatusKind IHostStatusException.HostStatus => HostStatusKind.NotPermitted;
    }
}
