namespace OpenNFS.Server.Internal.V41
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// The NFSv4.1 request handler for a listener shared with other versions (single NFS port), together with the lease
    /// sweep that expires clients which stop renewing (RFC 8881 Section 8.3). Disposing stops the sweep.
    /// </summary>
    internal sealed class Nfs41RequestHandlerHost : IAsyncDisposable
    {
        private readonly CancellationTokenSource _CancellationTokenSource = new CancellationTokenSource();
        private readonly Task _LeaseLoopTask;

        internal Nfs41RequestHandlerHost(
            Nfs41CompoundService service,
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> handler)
        {
            ArgumentNullException.ThrowIfNull(service);
            ArgumentNullException.ThrowIfNull(handler);
            Service = service;
            Handler = handler;
            _LeaseLoopTask = OpenNfsTcpNfs41ServerHost.RunLeaseLoopAsync(service, _CancellationTokenSource.Token);
        }

        internal Nfs41CompoundService Service { get; }

        internal Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>> Handler { get; }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            _CancellationTokenSource.Cancel();
            try
            {
                await _LeaseLoopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            _CancellationTokenSource.Dispose();
        }
    }
}
