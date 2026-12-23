namespace OpenNFS.Client.Internal
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client.Internal.TransportPipeline;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Telemetry;

    internal sealed class OpenNfsNetworkRpcExecutor : IOpenNfsRpcExecutor, IAsyncDisposable
    {
        private readonly OpenNfsTcpRpcExecutor _tcpRpcExecutor;
        private readonly OpenNfsUdpRpcExecutor _udpRpcExecutor = new OpenNfsUdpRpcExecutor();
        private readonly bool _tlsEnabled;

        internal OpenNfsNetworkRpcExecutor()
            : this(OpenNfsTcpRpcExecutor.DefaultMaxConnectionsPerEndpoint, OpenNfsTcpRpcExecutor.DefaultIdleConnectionTimeout)
        {
        }

        internal OpenNfsNetworkRpcExecutor(int maxConnectionsPerEndpoint, TimeSpan idleConnectionTimeout)
            : this(maxConnectionsPerEndpoint, idleConnectionTimeout, null)
        {
        }

        internal OpenNfsNetworkRpcExecutor(int maxConnectionsPerEndpoint, TimeSpan idleConnectionTimeout, RpcTlsClientOptions? tls)
            : this(maxConnectionsPerEndpoint, idleConnectionTimeout, tls, OpenNfsClientSettings.DefaultMaximumReplyRecordLength)
        {
        }

        internal OpenNfsNetworkRpcExecutor(int maxConnectionsPerEndpoint, TimeSpan idleConnectionTimeout, RpcTlsClientOptions? tls, int maximumReplyRecordLength)
        {
            _tcpRpcExecutor = new OpenNfsTcpRpcExecutor(maxConnectionsPerEndpoint, idleConnectionTimeout, tls, maximumReplyRecordLength);
            _tlsEnabled = tls is not null;
        }

        internal OpenNfsRpcConnectionPool TcpPool => _tcpRpcExecutor.Pool;

        public ValueTask DisposeAsync()
        {
            return _tcpRpcExecutor.DisposeAsync();
        }

        public async Task<RpcMessageEnvelope> ExecuteAsync(
            OpenNfsRpcExecutionRequest request,
            OpenNfsTransportPipelineAttempt attempt,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentNullException.ThrowIfNull(attempt);

            OpenNfsClientInstrumentation.SetPeer(attempt.Endpoint.Host, attempt.Endpoint.Port);
            // RPC-with-TLS protects TCP only (DTLS is not implemented), so a TLS client never falls back to cleartext UDP.
            if (_tlsEnabled || !ShouldUseUdpFallback(request))
            {
                return await ExecuteTcpAsync(request, attempt, cancellationToken).ConfigureAwait(false);
            }

            try
            {
                return await ExecuteTcpAsync(request, attempt, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (TimeoutException)
            {
                OpenNfsClientInstrumentation.RecordUdpFallback();
                return await ExecuteUdpAsync(request, attempt, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
                OpenNfsClientInstrumentation.RecordUdpFallback();
                return await ExecuteUdpAsync(request, attempt, cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task<RpcMessageEnvelope> ExecuteTcpAsync(
            OpenNfsRpcExecutionRequest request,
            OpenNfsTransportPipelineAttempt attempt,
            CancellationToken cancellationToken)
        {
            long startTimestamp = Stopwatch.GetTimestamp();
            try
            {
                RpcMessageEnvelope reply = await _tcpRpcExecutor.ExecuteAsync(request, attempt, cancellationToken).ConfigureAwait(false);
                OpenNfsClientInstrumentation.RecordAttempt(OpenNfsTelemetryNames.TransportTcp, startTimestamp, null);
                return reply;
            }
            catch (Exception exception)
            {
                OpenNfsClientInstrumentation.RecordAttempt(OpenNfsTelemetryNames.TransportTcp, startTimestamp, GetAttemptFailure(request, attempt, exception));
                throw;
            }
        }

        private async Task<RpcMessageEnvelope> ExecuteUdpAsync(
            OpenNfsRpcExecutionRequest request,
            OpenNfsTransportPipelineAttempt attempt,
            CancellationToken cancellationToken)
        {
            long startTimestamp = Stopwatch.GetTimestamp();
            try
            {
                RpcMessageEnvelope reply = await _udpRpcExecutor.ExecuteAsync(request, attempt, cancellationToken).ConfigureAwait(false);
                OpenNfsClientInstrumentation.RecordAttempt(OpenNfsTelemetryNames.TransportUdp, startTimestamp, null);
                return reply;
            }
            catch (Exception exception)
            {
                OpenNfsClientInstrumentation.RecordAttempt(OpenNfsTelemetryNames.TransportUdp, startTimestamp, GetAttemptFailure(request, attempt, exception));
                throw;
            }
        }

        private static Exception GetAttemptFailure(OpenNfsRpcExecutionRequest request, OpenNfsTransportPipelineAttempt attempt, Exception exception)
        {
            // The pipeline cancels the attempt's token when the response timeout elapses; the attempt failed by timing out.
            if (exception is OperationCanceledException && attempt.IsTimedOut)
            {
                return new TimeoutException(
                    "The client operation '" + request.OperationName + "' exceeded the configured response timeout of " + attempt.ResponseTimeout + ".",
                    exception);
            }

            return exception;
        }

        private static bool ShouldUseUdpFallback(OpenNfsRpcExecutionRequest request)
        {
            return request.TransportPolicy == OpenNfsClientTransportPolicy.TcpWithUdpFallbackForNfsV3
                && RpcTransportPolicy.IsUdpSupported(request.ProgramBinding);
        }
    }
}
