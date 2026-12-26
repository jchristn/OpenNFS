namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Asks which rights a caller has on an object.
    /// </summary>
    public sealed class NfsCheckAccessRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Creates the request.
        /// </summary>
        /// <param name="sourcePath">The host source path, or the opaque source identifier, of the object. Must not be empty.</param>
        /// <param name="pathKind">The kind of the object.</param>
        /// <param name="requestedRights">The rights asked for.</param>
        /// <param name="reason">The operation that asks.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="sourcePath"/> is empty.</exception>
        public NfsCheckAccessRequest(
            string sourcePath,
            NfsPathKind pathKind,
            NfsAccessRights requestedRights,
            NfsAccessCheckReason reason,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(sourcePath))
            {
                throw new ArgumentException("The check-access request must contain a non-empty source path.", nameof(sourcePath));
            }

            SourcePath = sourcePath;
            PathKind = pathKind;
            RequestedRights = requestedRights;
            Reason = reason;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Gets the host source path, or the opaque source identifier, of the object.
        /// </summary>
        public string SourcePath { get; }

        /// <summary>
        /// Gets the kind of the object.
        /// </summary>
        public NfsPathKind PathKind { get; }

        /// <summary>
        /// Gets the rights asked for: those of the ACCESS call that apply to the kind of object, or for an OPEN
        /// <see cref="NfsAccessRights.Read"/>, <see cref="NfsAccessRights.Modify"/>, or both.
        /// </summary>
        public NfsAccessRights RequestedRights { get; }

        /// <summary>
        /// Gets the operation that asks.
        /// </summary>
        public NfsAccessCheckReason Reason { get; }

        /// <summary>
        /// Gets the cancellation token.
        /// </summary>
        public CancellationToken CancellationToken { get; }

        /// <summary>
        /// Gets the identity and transport context of the protocol caller that caused this request, or null when the request
        /// does not originate from a protocol call.
        /// </summary>
        public NfsCallerContext? Caller { get; private set; }

        void INfsCallerBearingRequest.AttachCaller(NfsCallerContext caller)
        {
            Caller ??= caller;
        }
    }
}
