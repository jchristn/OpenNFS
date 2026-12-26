namespace OpenNFS.Server.Internal.StatusMonitor
{
    using System;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Security.Cryptography;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcBind;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server.State;

    /// <summary>
    /// Sends SM_NOTIFY (program 100024, version 1, procedure 6; X/Open XNFS Chapter 11) to the status monitor of one client,
    /// over UDP as Linux <c>sm-notify</c> does, and over TCP when UDP gets no answer.
    /// </summary>
    internal sealed class NsmNotifyClient
    {
        internal const uint StatusProgram = 100024;
        internal const uint StatusVersion = 1;
        internal const uint NotifyProcedure = 6;
        private const uint TcpProtocol = 6;
        private const uint UdpProtocol = 17;
        private const int MaximumReplyLength = 4096;
        private readonly NfsStatusNotifierSettings _Settings;

        internal NsmNotifyClient(NfsStatusNotifierSettings settings)
        {
            _Settings = settings;
        }

        /// <summary>
        /// Sends one notification with one server name. Throws when the client's status monitor does not confirm it.
        /// </summary>
        /// <param name="client">The client's address.</param>
        /// <param name="serverName">The name or address the client knows the server by.</param>
        /// <param name="state">The new NSM state number.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the client answered.</returns>
        internal async Task NotifyAsync(IPAddress client, string serverName, int state, CancellationToken cancellationToken)
        {
            try
            {
                await NotifyAsync(client, serverName, state, udp: true, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception udpFailure) when (IsCallFailure(udpFailure))
            {
                try
                {
                    await NotifyAsync(client, serverName, state, udp: false, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception tcpFailure) when (IsCallFailure(tcpFailure))
                {
                    throw new IOException("UDP: " + udpFailure.Message + " TCP: " + tcpFailure.Message, tcpFailure);
                }
            }
        }

        internal static bool IsCallFailure(Exception exception)
        {
            return exception is SocketException
                || exception is IOException
                || exception is TimeoutException
                || exception is InvalidDataException
                || exception is XdrDataException;
        }

        private async Task NotifyAsync(IPAddress client, string serverName, int state, bool udp, CancellationToken cancellationToken)
        {
            int port = _Settings.StatusMonitorPort;
            if (port == 0)
            {
                RpcMessageEnvelope lookup = PortmapProtocolCodec.CreateGetPortCall(
                    NewXid(),
                    new mapping { prog = StatusProgram, vers = StatusVersion, prot = udp ? UdpProtocol : TcpProtocol, port = 0 });
                RpcMessageEnvelope answer = await CallAsync(new IPEndPoint(client, _Settings.RpcBindPort), lookup, udp, cancellationToken).ConfigureAwait(false);
                uint registered = PortmapProtocolCodec.ReadPortReply(answer);
                if (registered == 0 || registered > IPEndPoint.MaxPort)
                {
                    throw new IOException("The client's rpcbind has no status monitor registered.");
                }

                port = (int)registered;
            }

            XdrWriter writer = new XdrWriter();
            writer.WriteString(serverName, NfsStatusNotifierSettings.MaximumServerNameLength);
            writer.WriteInt32(state);
            RpcMessageEnvelope call = RpcMessageFactory.CreateCall(NewXid(), StatusProgram, StatusVersion, NotifyProcedure, procedurePayload: writer.ToArray());
            RpcMessageEnvelope reply = await CallAsync(new IPEndPoint(client, port), call, udp, cancellationToken).ConfigureAwait(false);
            accept_stat? status = reply.Header.body?.rbody?.areply?.reply_data?.stat;
            if (status != accept_stat.SUCCESS)
            {
                throw new IOException("The client's status monitor refused SM_NOTIFY (" + (status?.ToString() ?? "rejected") + ").");
            }
        }

        private static uint NewXid()
        {
            return (uint)RandomNumberGenerator.GetInt32(int.MaxValue);
        }

        private async Task<RpcMessageEnvelope> CallAsync(IPEndPoint server, RpcMessageEnvelope call, bool udp, CancellationToken cancellationToken)
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_Settings.AttemptTimeout);
            try
            {
                return udp
                    ? await CallUdpAsync(server, call, timeout.Token).ConfigureAwait(false)
                    : await CallTcpAsync(server, call, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException("No answer from port " + server.Port + " within " + _Settings.AttemptTimeout.TotalSeconds + " seconds.");
            }
        }

        private async Task<RpcMessageEnvelope> CallUdpAsync(IPEndPoint server, RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            using Socket socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            BindSource(socket, server);

            // A connected socket takes datagrams from this server only, and reports an ICMP refusal at once.
            await socket.ConnectAsync(server, cancellationToken).ConfigureAwait(false);
            await socket.SendAsync(RpcMessageCodec.Encode(call), SocketFlags.None, cancellationToken).ConfigureAwait(false);
            byte[] buffer = new byte[MaximumReplyLength];
            while (true)
            {
                int received = await socket.ReceiveAsync(buffer, SocketFlags.None, cancellationToken).ConfigureAwait(false);
                RpcMessageEnvelope reply = RpcMessageCodec.Decode(buffer.AsMemory(0, received));
                if (IsReplyTo(call, reply))
                {
                    return reply;
                }
            }
        }

        private async Task<RpcMessageEnvelope> CallTcpAsync(IPEndPoint server, RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            using Socket socket = new Socket(server.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            BindSource(socket, server);
            await socket.ConnectAsync(server, cancellationToken).ConfigureAwait(false);
            using NetworkStream stream = new NetworkStream(socket, ownsSocket: false);
            RpcTcpTransport transport = new RpcTcpTransport(stream);
            await transport.SendAsync(call, cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope reply = await transport.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            return IsReplyTo(call, reply) ? reply : throw new InvalidDataException("The reply does not answer the call.");
        }

        private void BindSource(Socket socket, IPEndPoint server)
        {
            if (_Settings.SourceAddress is not null && _Settings.SourceAddress.AddressFamily == server.AddressFamily)
            {
                socket.Bind(new IPEndPoint(_Settings.SourceAddress, 0));
            }
        }

        private static bool IsReplyTo(RpcMessageEnvelope call, RpcMessageEnvelope reply)
        {
            return reply.Header.xid == call.Header.xid && reply.Header.body?.mtype == msg_type.REPLY;
        }
    }
}
