namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcBind;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server.Internal.Datagrams;

    /// <summary>
    /// The status monitor and the rpcbind of a test NFS client on loopback UDP.
    /// </summary>
    internal sealed class StatusMonitorFakeClient : IAsyncDisposable
    {
        private readonly object _SyncRoot = new object();
        private readonly List<stat_chge> _Notifications = new List<stat_chge>();
        private readonly RpcUdpServerHost _Monitor;
        private readonly RpcUdpServerHost _RpcBind;
        private int _CallsToDrop;

        internal StatusMonitorFakeClient(bool registered = true, int callsToDrop = 0)
        {
            _CallsToDrop = callsToDrop;
            _Monitor = RpcUdpServerHost.Start("127.0.0.1", 0, "test-statd", HandleAsync);
            RpcBindService bindings = new RpcBindService();
            if (registered)
            {
                bindings.Register(new mapping { prog = 100024U, vers = 1U, prot = 17U, port = (uint)_Monitor.Port });
            }

            _RpcBind = RpcUdpServerHost.Start("127.0.0.1", 0, "test-rpcbind", (request, token) => Task.FromResult(bindings.Dispatch(request)));
        }

        internal int RpcBindPort => _RpcBind.Port;

        internal IReadOnlyList<stat_chge> Notifications
        {
            get
            {
                lock (_SyncRoot)
                {
                    return _Notifications.ToArray();
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _Monitor.DisposeAsync().ConfigureAwait(false);
            await _RpcBind.DisposeAsync().ConfigureAwait(false);
        }

        private Task<RpcMessageEnvelope> HandleAsync(RpcMessageEnvelope request, CancellationToken cancellationToken)
        {
            if (Interlocked.Decrement(ref _CallsToDrop) >= 0)
            {
                throw new OperationCanceledException("The test client loses this call.");
            }

            call_body call = request.Header.body!.cbody!;
            if (call.prog != 100024U || call.vers != 1U || call.proc != 6U)
            {
                return Task.FromResult(RpcMessageFactory.CreateAcceptedReply(request.Header.xid, accept_stat.PROC_UNAVAIL));
            }

            lock (_SyncRoot)
            {
                _Notifications.Add(stat_chge.ReadFrom(new XdrReader(request.ProcedurePayload)));
            }

            return Task.FromResult(RpcMessageFactory.CreateAcceptedReply(request.Header.xid, accept_stat.SUCCESS));
        }
    }
}
