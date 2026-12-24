namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System;

    /// <summary>
    /// Represents an RPCSEC_GSS context tracked by the server-side context store: either one whose creation is still in
    /// progress (the mechanism answered GSS_S_CONTINUE_NEEDED, RFC 2203 Section 5.2.3.1) or an established one that DATA
    /// and DESTROY requests may use.
    /// </summary>
    /// <remarks>
    /// Instances are immutable apart from the sequence window, which is thread safe. A context that completes creation is
    /// replaced in the store by a new established instance with the same handle.
    /// </remarks>
    public sealed class RpcSecGssContext
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="RpcSecGssContext"/> class for an established context.
        /// </summary>
        /// <param name="contextHandle">The opaque context handle the server returns to the client. Must not be empty.</param>
        /// <param name="mechanismName">The mechanism that owns the underlying GSS-API context.</param>
        /// <param name="initiatorPrincipal">The authenticated initiator principal name. Must not be <c>null</c>.</param>
        /// <param name="sequenceWindow">The replay-protection sequence window. Must not be <c>null</c>.</param>
        /// <exception cref="ArgumentNullException"><paramref name="initiatorPrincipal"/> or <paramref name="sequenceWindow"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="contextHandle"/> is empty.</exception>
        public RpcSecGssContext(
            ReadOnlyMemory<byte> contextHandle,
            RpcSecGssMechanismName mechanismName,
            string initiatorPrincipal,
            RpcSecGssSequenceWindow sequenceWindow)
            : this(contextHandle, mechanismName, initiatorPrincipal, sequenceWindow, isEstablished: true)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcSecGssContext"/> class.
        /// </summary>
        /// <param name="contextHandle">The opaque context handle the server returns to the client. Must not be empty.</param>
        /// <param name="mechanismName">The mechanism that owns the underlying GSS-API context.</param>
        /// <param name="initiatorPrincipal">
        /// The authenticated initiator principal name, or an empty string while creation is in progress. Must not be <c>null</c>.
        /// </param>
        /// <param name="sequenceWindow">The replay-protection sequence window. Must not be <c>null</c>.</param>
        /// <param name="isEstablished">
        /// <c>true</c> when context creation completed (GSS_S_COMPLETE); <c>false</c> while RPCSEC_GSS_CONTINUE_INIT
        /// requests are still expected.
        /// </param>
        /// <exception cref="ArgumentNullException"><paramref name="initiatorPrincipal"/> or <paramref name="sequenceWindow"/> is <c>null</c>.</exception>
        /// <exception cref="ArgumentException"><paramref name="contextHandle"/> is empty.</exception>
        public RpcSecGssContext(
            ReadOnlyMemory<byte> contextHandle,
            RpcSecGssMechanismName mechanismName,
            string initiatorPrincipal,
            RpcSecGssSequenceWindow sequenceWindow,
            bool isEstablished)
        {
            ArgumentNullException.ThrowIfNull(initiatorPrincipal);
            ArgumentNullException.ThrowIfNull(sequenceWindow);
            if (contextHandle.Length == 0)
            {
                throw new ArgumentException("The context handle must contain at least one byte.", nameof(contextHandle));
            }

            ContextHandle = new ReadOnlyMemory<byte>(contextHandle.ToArray());
            MechanismName = mechanismName;
            InitiatorPrincipal = initiatorPrincipal;
            SequenceWindow = sequenceWindow;
            IsEstablished = isEstablished;
        }

        /// <summary>
        /// Gets the opaque context handle the server returns to the client.
        /// </summary>
        public ReadOnlyMemory<byte> ContextHandle { get; }

        /// <summary>
        /// Gets the mechanism that owns the underlying GSS-API context.
        /// </summary>
        public RpcSecGssMechanismName MechanismName { get; }

        /// <summary>
        /// Gets the authenticated initiator principal name; empty while creation is in progress.
        /// </summary>
        public string InitiatorPrincipal { get; }

        /// <summary>
        /// Gets the replay-protection sequence window.
        /// </summary>
        public RpcSecGssSequenceWindow SequenceWindow { get; }

        /// <summary>
        /// Gets a value indicating whether context creation completed. Only established contexts accept DATA and DESTROY
        /// requests (RFC 2203 Section 5.3).
        /// </summary>
        public bool IsEstablished { get; }

        /// <summary>
        /// Gets the realm of the authenticated initiator, or null when the mechanism reported none (see
        /// <see cref="RpcSecGssAcceptResult.InitiatorRealm"/>).
        /// </summary>
        public string? InitiatorRealm { get; init; }

        /// <summary>
        /// Gets the service principal the initiator authenticated to, or null when the mechanism reported none (see
        /// <see cref="RpcSecGssAcceptResult.ServicePrincipal"/>).
        /// </summary>
        public string? ServicePrincipal { get; init; }
    }
}
