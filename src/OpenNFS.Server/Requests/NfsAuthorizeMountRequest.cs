namespace OpenNFS.Server.Requests
{
    using System;
    using System.Threading;
    using OpenNFS.Server.Internal;

    /// <summary>
    /// Request context for evaluating mount-related export visibility or access.
    /// </summary>
    public sealed class NfsAuthorizeMountRequest : INfsCallerBearingRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsAuthorizeMountRequest"/> class.
        /// </summary>
        /// <param name="operation">The mount-related operation being evaluated.</param>
        /// <param name="clientHostName">The caller host name associated with the request.</param>
        /// <param name="exportDefinition">The export definition under evaluation.</param>
        /// <param name="cancellationToken">Cancellation token for the authorization operation.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="clientHostName"/> is empty or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="exportDefinition"/> is null.</exception>
        public NfsAuthorizeMountRequest(
            NfsMountOperation operation,
            string clientHostName,
            OpenNfsExportDefinition exportDefinition,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(clientHostName))
            {
                throw new ArgumentException("The mount-authorization request must contain a non-empty client host name.", nameof(clientHostName));
            }

            ArgumentNullException.ThrowIfNull(exportDefinition);

            Operation = operation;
            ClientHostName = clientHostName;
            ExportDefinition = exportDefinition;
            CancellationToken = cancellationToken;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsAuthorizeMountRequest"/> class with the context of the protocol caller that caused it.
        /// </summary>
        /// <param name="operation">The mount-related operation being evaluated.</param>
        /// <param name="clientHostName">The caller host name associated with the request.</param>
        /// <param name="exportDefinition">The export definition under evaluation.</param>
        /// <param name="cancellationToken">Cancellation token for the authorization operation.</param>
        /// <param name="caller">
        /// Identity and transport context of the protocol caller that caused this request,
        /// or <c>null</c> when the request does not originate from a protocol call (for example export validation at startup).
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="clientHostName"/> is empty or whitespace.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="exportDefinition"/> is null.</exception>
        public NfsAuthorizeMountRequest(
            NfsMountOperation operation,
            string clientHostName,
            OpenNfsExportDefinition exportDefinition,
            CancellationToken cancellationToken,
            NfsCallerContext? caller)
            : this(operation, clientHostName, exportDefinition, cancellationToken)
        {
            Caller = caller;
        }

        /// <summary>
        /// Gets the mount-related operation being evaluated.
        /// </summary>
        public NfsMountOperation Operation { get; }

        /// <summary>
        /// Gets the caller host name associated with the request.
        /// </summary>
        public string ClientHostName { get; }

        /// <summary>
        /// Gets the export definition under evaluation.
        /// </summary>
        public OpenNfsExportDefinition ExportDefinition { get; }

        /// <summary>
        /// Gets the cancellation token for the authorization operation.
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
