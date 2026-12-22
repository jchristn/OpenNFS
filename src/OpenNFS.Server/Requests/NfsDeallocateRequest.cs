namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for the RFC 7862 <c>DEALLOCATE</c> operation, which releases backing storage for
    /// a byte range and converts the range to a hole without changing the file's logical size.
    /// </summary>
    public sealed class NfsDeallocateRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsDeallocateRequest"/> class.
        /// </summary>
        /// <param name="sourcePath">Host-local source path for the file.</param>
        /// <param name="offset">Zero-based byte offset of the byte range.</param>
        /// <param name="length">Length of the byte range, in bytes.</param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        public NfsDeallocateRequest(
            string sourcePath,
            ulong offset,
            ulong length,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("The deallocate request must contain a non-empty source path.", nameof(sourcePath));
            }

            SourcePath = sourcePath;
            Offset = offset;
            Length = length;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsDeallocateRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="sourcePath">Host-local source path for the file.</param>
        /// <param name="offset">Zero-based byte offset of the byte range.</param>
        /// <param name="length">Length of the byte range, in bytes.</param>
        /// <param name="cancellationToken">Cancellation token for the operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        public NfsDeallocateRequest(
            string sourcePath,
            ulong offset,
            ulong length,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(sourcePath, offset, length, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the host-local source path for the file.
        /// </summary>
        public string SourcePath { get; }

        /// <summary>
        /// Gets the zero-based byte offset of the byte range.
        /// </summary>
        public ulong Offset { get; }

        /// <summary>
        /// Gets the length of the byte range in bytes.
        /// </summary>
        public ulong Length { get; }

        /// <summary>
        /// Gets the cancellation token for the operation.
        /// </summary>
        public CancellationToken CancellationToken { get; }

        /// <summary>
        /// Gets the identity and transport context of the protocol caller that caused this request.
        /// The value is <c>null</c> when the request does not originate from a protocol call, or when the protocol
        /// path that issued it does not supply caller information.
        /// </summary>
        public NfsCallerContext? Caller { get; private set; }

        void INfsCallerBearingRequest.AttachCaller(NfsCallerContext caller)
        {
            Caller ??= caller;
        }
    }
}
