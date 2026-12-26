namespace OpenNFS.Server
{
    using System;
    using System.IO;
    using OpenNFS.Rpc.HostStatus;

    /// <summary>
    /// Thrown by a host callback that cannot serve a request now but will be able to later, for example while a buffer drains
    /// or an object is brought back from an archive. The client is told to wait and send the request again:
    /// <c>NFS3ERR_JUKEBOX</c> (RFC 1813 Section 2.6), <c>NFS4ERR_DELAY</c> (RFC 7530 Section 13.1.1.3, RFC 8881 Section
    /// 15.1.1.3), or, for a lock call of an NFSv3 client, <c>NLM4_DENIED_GRACE_PERIOD</c>, the only NLM status that says so.
    /// </summary>
    /// <remarks>
    /// The request must have changed nothing, because the client sends it again as a new one. It may be thrown from any
    /// callback of <see cref="Abstractions.INfsFileSystem"/> and of the capabilities. It counts when the operation fails
    /// because of it; attributes a reply may leave out are left out. MOUNT has no such status and answers
    /// <c>MNT3ERR_SERVERFAULT</c>.
    /// </remarks>
    public sealed class NfsTryAgainLaterException : IOException, IHostStatusException
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsTryAgainLaterException"/> class.
        /// </summary>
        public NfsTryAgainLaterException()
            : this("The request cannot be served now; the client should try again later.")
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsTryAgainLaterException"/> class.
        /// </summary>
        /// <param name="message">Why. Not sent to the client.</param>
        /// <param name="innerException">The cause, or null.</param>
        public NfsTryAgainLaterException(string message, Exception? innerException = null)
            : base(message, innerException)
        {
        }

        /// <inheritdoc />
        HostStatusKind IHostStatusException.HostStatus => HostStatusKind.TryAgainLater;
    }
}
