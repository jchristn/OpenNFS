namespace OpenNFS.Rpc.Transport
{
    using System;
    using System.IO;

    /// <summary>
    /// The exception thrown when a peer sends an ONC RPC record (RFC 5531 Section 11) longer than the receiver's
    /// <see cref="RpcTransportOptions.MaximumRecordLength"/>. The stream is no longer usable: the receiver stops reading at
    /// the offending fragment header, so the connection must be closed.
    /// </summary>
    public sealed class RpcRecordLimitException : IOException
    {
        /// <summary>
        /// Initializes a new instance with a default message.
        /// </summary>
        public RpcRecordLimitException()
            : base("The RPC record exceeds the maximum record length.")
        {
        }

        /// <summary>
        /// Initializes a new instance with a message.
        /// </summary>
        /// <param name="message">The message. May be null.</param>
        public RpcRecordLimitException(string? message)
            : base(message)
        {
        }

        /// <summary>
        /// Initializes a new instance with a message and an inner exception.
        /// </summary>
        /// <param name="message">The message. May be null.</param>
        /// <param name="innerException">The inner exception. May be null.</param>
        public RpcRecordLimitException(string? message, Exception? innerException)
            : base(message, innerException)
        {
        }

        /// <summary>
        /// Initializes a new instance describing the limit that was broken.
        /// </summary>
        /// <param name="declaredLength">The record length the peer declared so far, in bytes.</param>
        /// <param name="maximumLength">The configured maximum record length, in bytes.</param>
        public RpcRecordLimitException(long declaredLength, int maximumLength)
            : base("The RPC record would reach " + declaredLength + " bytes, more than the maximum record length of " + maximumLength + " bytes.")
        {
            DeclaredLength = declaredLength;
            MaximumLength = maximumLength;
        }

        /// <summary>
        /// Gets the record length the peer declared, counting the offending fragment, in bytes; 0 when not known.
        /// </summary>
        public long DeclaredLength { get; }

        /// <summary>
        /// Gets the configured maximum record length, in bytes; 0 when not known.
        /// </summary>
        public int MaximumLength { get; }
    }
}
