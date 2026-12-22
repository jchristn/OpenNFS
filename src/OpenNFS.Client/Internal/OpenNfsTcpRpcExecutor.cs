namespace OpenNFS.Client.Internal
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client.Internal.TransportPipeline;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport.Tls;

    /// <summary>
    /// Executes ONC RPC calls over persistent, pooled TCP connections that multiplex outstanding calls by xid.
    /// </summary>
    internal sealed class OpenNfsTcpRpcExecutor : IOpenNfsRpcExecutor, IAsyncDisposable
    {
        internal const int DefaultMaxConnectionsPerEndpoint = 4;

        internal static readonly TimeSpan DefaultIdleConnectionTimeout = TimeSpan.FromSeconds(30);

        private readonly OpenNfsRpcConnectionPool _pool;

        internal OpenNfsTcpRpcExecutor()
            : this(DefaultMaxConnectionsPerEndpoint, DefaultIdleConnectionTimeout)
        {
        }

        internal OpenNfsTcpRpcExecutor(int maxConnectionsPerEndpoint, TimeSpan idleConnectionTimeout)
            : this(maxConnectionsPerEndpoint, idleConnectionTimeout, null)
        {
        }

        internal OpenNfsTcpRpcExecutor(int maxConnectionsPerEndpoint, TimeSpan idleConnectionTimeout, RpcTlsClientOptions? tls)
            : this(maxConnectionsPerEndpoint, idleConnectionTimeout, tls, OpenNfsClientSettings.DefaultMaximumReplyRecordLength)
        {
        }

        internal OpenNfsTcpRpcExecutor(int maxConnectionsPerEndpoint, TimeSpan idleConnectionTimeout, RpcTlsClientOptions? tls, int maximumReplyRecordLength)
        {
            _pool = new OpenNfsRpcConnectionPool(maxConnectionsPerEndpoint, idleConnectionTimeout, tls, maximumReplyRecordLength);
        }

        internal OpenNfsRpcConnectionPool Pool => _pool;

        public Task<RpcMessageEnvelope> ExecuteAsync(
            OpenNfsRpcExecutionRequest request,
            OpenNfsTransportPipelineAttempt attempt,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(attempt);

            return _pool.ExecuteAsync(
                attempt.Endpoint,
                request.CallEnvelope,
                attempt.ConnectionTimeout,
                attempt.ResponseTimeout,
                request.OperationName,
                cancellationToken);
        }

        public ValueTask DisposeAsync()
        {
            return _pool.DisposeAsync();
        }
    }
}
