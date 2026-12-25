namespace OpenNFS.Rpc.Security.RpcSecGss
{
    using System;
    using OpenNFS.Rpc.Transport;

    /// <summary>
    /// One RPCSEC_GSS context-creation token (RFC 2203 Section 5.2.2) and what the server knows about where it arrived,
    /// passed to <see cref="IRpcSecGssConnectionAwareMechanism.AcceptSecurityContextAsync(RpcSecGssAcceptRequest, System.Threading.CancellationToken)"/>.
    /// </summary>
    /// <remarks>Instances are immutable and thread safe.</remarks>
    public sealed class RpcSecGssAcceptRequest
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="RpcSecGssAcceptRequest"/> class.
        /// </summary>
        /// <param name="contextHandle">The handle of a context in creation (CONTINUE_INIT), or empty for INIT.</param>
        /// <param name="inboundToken">The GSS-API token from <c>rpc_gss_init_arg</c>.</param>
        /// <param name="connection">The connection the call arrived on, or null when the call has no transport (a test
        /// driving the processor directly).</param>
        /// <param name="exportHint">The export the client most recently named on this connection through MOUNT MNT,
        /// SECINFO or SECINFO_NO_NAME, or null when it named none.</param>
        public RpcSecGssAcceptRequest(
            ReadOnlyMemory<byte> contextHandle,
            ReadOnlyMemory<byte> inboundToken,
            RpcConnectionInfo? connection,
            string? exportHint)
        {
            ContextHandle = contextHandle;
            InboundToken = inboundToken;
            Connection = connection;
            ExportHint = string.IsNullOrEmpty(exportHint) ? null : exportHint;
        }

        /// <summary>
        /// Gets the handle of a context in creation, or empty for a fresh context.
        /// </summary>
        public ReadOnlyMemory<byte> ContextHandle { get; }

        /// <summary>
        /// Gets the GSS-API token the client sent.
        /// </summary>
        public ReadOnlyMemory<byte> InboundToken { get; }

        /// <summary>
        /// Gets the connection the call arrived on (endpoints, TLS state, client certificate), or null.
        /// </summary>
        public RpcConnectionInfo? Connection { get; }

        /// <summary>
        /// Gets the export the client most recently named on this connection, or null. RPCSEC_GSS contexts are created
        /// before any NFS operation names a file, so this is known only when the client sent MOUNT MNT, SECINFO or
        /// SECINFO_NO_NAME on the same connection first.
        /// </summary>
        public string? ExportHint { get; }
    }
}
