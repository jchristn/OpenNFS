namespace Test.Shared.Compliance
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// One TCP connection to an RPC program of a <see cref="V3ComplianceServer"/>: sends calls with AUTH_SYS (or AUTH_NONE)
    /// and returns the raw reply, so cases can check accept_stat as well as the procedure result. Not thread-safe.
    /// </summary>
    internal sealed class V3ComplianceConnection : IAsyncDisposable
    {
        private readonly RawRpcTestConnection _Connection;
        private readonly uint _Program;
        private readonly uint _Version;

        private V3ComplianceConnection(RawRpcTestConnection connection, uint program, uint version)
        {
            _Connection = connection;
            _Program = program;
            _Version = version;
        }

        /// <summary>Gets or sets a value indicating whether calls use AUTH_SYS (default) or AUTH_NONE.</summary>
        internal bool AuthSys { get; set; } = true;

        /// <summary>
        /// Connects to a program on a loopback port.
        /// </summary>
        /// <param name="port">TCP port.</param>
        /// <param name="program">Program number.</param>
        /// <param name="version">Program version.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The connection.</returns>
        internal static async Task<V3ComplianceConnection> ConnectAsync(int port, uint program, uint version, CancellationToken cancellationToken)
        {
            RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
            return new V3ComplianceConnection(connection, program, version);
        }

        /// <summary>
        /// Connects to NFS version 3.
        /// </summary>
        /// <param name="server">Server.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The connection.</returns>
        internal static Task<V3ComplianceConnection> ConnectNfsAsync(V3ComplianceServer server, CancellationToken cancellationToken)
        {
            return ConnectAsync(server.NfsPort, (uint)NFS_PROGRAM_Program.Program, (uint)NFS_PROGRAM_Program.Version_NFS_V3, cancellationToken);
        }

        /// <summary>
        /// Sends one call and reads the reply.
        /// </summary>
        /// <param name="procedure">Procedure number.</param>
        /// <param name="payload">Encoded arguments.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The reply.</returns>
        /// <exception cref="InvalidOperationException">The reply xid does not match the call.</exception>
        internal async Task<RpcMessageEnvelope> CallAsync(uint procedure, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope call = V3ComplianceRpc.Call(_Program, _Version, procedure, payload, AuthSys);
            RpcMessageEnvelope reply = await _Connection.CallAsync(call, cancellationToken).ConfigureAwait(false);
            if (reply.Header.xid != call.Header.xid)
            {
                throw new InvalidOperationException("RFC 5531 Section 9: the reply xid " + reply.Header.xid + " does not match the call xid " + call.Header.xid + ".");
            }

            return reply;
        }

        /// <summary>
        /// Sends one call with encoded arguments and decodes a SUCCESS reply.
        /// </summary>
        /// <typeparam name="TArgs">Argument type.</typeparam>
        /// <typeparam name="TResult">Result type.</typeparam>
        /// <param name="procedure">Procedure number.</param>
        /// <param name="arguments">Arguments.</param>
        /// <param name="write">Argument writer.</param>
        /// <param name="read">Result reader.</param>
        /// <param name="context">What is called, for failure messages.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal async Task<TResult> CallAsync<TArgs, TResult>(
            uint procedure,
            TArgs arguments,
            Action<TArgs, XdrWriter> write,
            Func<XdrReader, TResult> read,
            string context,
            CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await CallAsync(procedure, V3ComplianceRpc.Encode(arguments, write), cancellationToken).ConfigureAwait(false);
            return V3ComplianceRpc.Decode(reply, read, context);
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            return _Connection.DisposeAsync();
        }
    }
}
