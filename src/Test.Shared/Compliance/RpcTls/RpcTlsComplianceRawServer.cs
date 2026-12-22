namespace Test.Shared.Compliance
{
    using System;
    using System.IO;
    using System.Net;
    using System.Net.Security;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;

    /// <summary>
    /// A one-connection RPC-with-TLS peer for client cases: it answers the AUTH_TLS probe with STARTTLS
    /// (RFC 9289 Section 4.1) and then runs the TLS handshake with server options the case chooses, so a client can
    /// be shown a TLS 1.2 server or one that selects no ALPN identifier.
    /// </summary>
    internal sealed class RpcTlsComplianceRawServer : IAsyncDisposable
    {
        private readonly TcpListener _Listener;
        private readonly Task _Serve;

        private RpcTlsComplianceRawServer(SslServerAuthenticationOptions options)
        {
            _Listener = new TcpListener(IPAddress.Loopback, 0);
            _Listener.Start();
            _Serve = ServeAsync(options);
        }

        internal int Port => ((IPEndPoint)_Listener.LocalEndpoint).Port;

        internal static RpcTlsComplianceRawServer Start(SslServerAuthenticationOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            return new RpcTlsComplianceRawServer(options);
        }

        public async ValueTask DisposeAsync()
        {
            _Listener.Stop();
            try
            {
                await _Serve.ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }

        private async Task ServeAsync(SslServerAuthenticationOptions options)
        {
            using CancellationTokenSource timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using TcpClient client = await _Listener.AcceptTcpClientAsync(timeout.Token).ConfigureAwait(false);
            NetworkStream stream = client.GetStream();
            RpcTcpTransport transport = new RpcTcpTransport(stream);
            RpcMessageEnvelope probe = await transport.ReceiveAsync(timeout.Token).ConfigureAwait(false);
            opaque_auth startTls = new opaque_auth { flavor = auth_flavor.AUTH_NONE, body = Encoding.ASCII.GetBytes("STARTTLS") };
            await transport.SendAsync(RpcMessageFactory.CreateAcceptedReply(probe.Header.xid, accept_stat.SUCCESS, verifier: startTls), timeout.Token).ConfigureAwait(false);
            using SslStream ssl = new SslStream(stream, leaveInnerStreamOpen: true);
            try
            {
                await ssl.AuthenticateAsServerAsync(options, timeout.Token).ConfigureAwait(false);
                RpcTcpTransport protectedTransport = new RpcTcpTransport(ssl);
                RpcMessageEnvelope call = await protectedTransport.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                await protectedTransport.SendAsync(RpcMessageFactory.CreateAcceptedReply(call.Header.xid, accept_stat.SUCCESS), timeout.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException || exception is System.Security.Authentication.AuthenticationException || exception is OperationCanceledException || exception is InvalidDataException)
            {
            }
        }
    }
}
