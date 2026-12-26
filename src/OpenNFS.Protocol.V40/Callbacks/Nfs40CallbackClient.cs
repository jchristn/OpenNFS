namespace OpenNFS.Protocol.V40.Callbacks
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Protocol.V40.State;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server.Internal.Delegations;

    /// <summary>
    /// The NFSv4.0 callback path to one client (RFC 7530 Sections 3.3.3, 10.2 and 16.33): a TCP connection the server
    /// opens to the client's universal address, carrying calls to the client's callback program, version 1, with CB_NULL
    /// (procedure 0) and CB_COMPOUND (procedure 1). Calls are made one at a time. A failed call closes the connection; the
    /// next call opens a new one. Thread safe.
    /// </summary>
    internal sealed class Nfs40CallbackClient : IDisposable
    {
        /// <summary>The callback program version, RFC 7531 (NFS_CB version 1).</summary>
        internal const uint CallbackVersion = 1U;

        internal const uint ProcedureNull = 0U;

        internal const uint ProcedureCompound = 1U;

        private readonly SemaphoreSlim _Gate = new SemaphoreSlim(1, 1);
        private readonly Nfs40CallbackTarget _Target;
        private TcpClient? _Connection;
        private RpcTcpTransport? _Transport;
        private uint _NextXid;
        private bool _Disposed;

        internal Nfs40CallbackClient(Nfs40CallbackTarget target)
        {
            ArgumentNullException.ThrowIfNull(target);
            _Target = target;
            _NextXid = unchecked((uint)Random.Shared.Next(1, int.MaxValue));
        }

        internal Nfs40CallbackTarget Target => _Target;

        /// <summary>
        /// Parses an RFC 5665 universal address for netid "tcp" or "tcp6": the host address followed by two more dotted
        /// decimal fields, the high and low byte of the port.
        /// </summary>
        /// <param name="netId">The netid.</param>
        /// <param name="universalAddress">The universal address.</param>
        /// <param name="endPoint">The endpoint.</param>
        /// <returns>True when the address parses.</returns>
        internal static bool TryParseUniversalAddress(string netId, string universalAddress, out IPEndPoint? endPoint)
        {
            endPoint = null;
            if (string.IsNullOrEmpty(universalAddress)
                || !(string.Equals(netId, "tcp", StringComparison.Ordinal) || string.Equals(netId, "tcp6", StringComparison.Ordinal)))
            {
                return false;
            }

            int low = universalAddress.LastIndexOf('.');
            if (low <= 0)
            {
                return false;
            }

            int high = universalAddress.LastIndexOf('.', low - 1);
            if (high <= 0)
            {
                return false;
            }

            if (!byte.TryParse(universalAddress.AsSpan(high + 1, low - high - 1), NumberStyles.None, CultureInfo.InvariantCulture, out byte portHigh)
                || !byte.TryParse(universalAddress.AsSpan(low + 1), NumberStyles.None, CultureInfo.InvariantCulture, out byte portLow)
                || !IPAddress.TryParse(universalAddress.AsSpan(0, high), out IPAddress? address))
            {
                return false;
            }

            int port = (portHigh << 8) | portLow;
            AddressFamily expected = string.Equals(netId, "tcp6", StringComparison.Ordinal) ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
            if (port == 0 || address.AddressFamily != expected)
            {
                return false;
            }

            endPoint = new IPEndPoint(address, port);
            return true;
        }

        /// <summary>
        /// Sends CB_NULL (RFC 7530 Section 16.33.5: the server probes the callback path before delegating).
        /// </summary>
        /// <param name="timeout">How long to wait for the connection and the reply.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when the client answered.</returns>
        internal async Task<bool> ProbeAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            try
            {
                RpcMessageEnvelope reply = await CallAsync(ProcedureNull, ReadOnlyMemory<byte>.Empty, timeout, cancellationToken).ConfigureAwait(false);
                return NfsCallbackCredentials.IsSuccess(reply);
            }
            catch (Exception exception) when (IsCallbackFailure(exception))
            {
                return false;
            }
        }

        /// <summary>
        /// Sends CB_COMPOUND (RFC 7530 Section 16.1 of the callback procedures, minorversion 0, with the callback_ident of
        /// SETCLIENTID) and returns the decoded result, or null when the path failed.
        /// </summary>
        /// <param name="operations">The callback operations.</param>
        /// <param name="timeout">How long to wait for the connection and the reply.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result, or null.</returns>
        internal async Task<CB_COMPOUND4res?> CompoundAsync(nfs_cb_argop4[] operations, TimeSpan timeout, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(operations);
            CB_COMPOUND4args arguments = new CB_COMPOUND4args
            {
                tag = new utf8str_cs { Value = new utf8string { Value = Array.Empty<byte>() } },
                minorversion = 0U,
                callback_ident = _Target.CallbackIdent,
                argarray = operations,
            };
            XdrWriter writer = new XdrWriter();
            arguments.WriteTo(writer);
            try
            {
                RpcMessageEnvelope reply = await CallAsync(ProcedureCompound, writer.ToArray(), timeout, cancellationToken).ConfigureAwait(false);
                if (!NfsCallbackCredentials.IsSuccess(reply))
                {
                    return null;
                }

                return CB_COMPOUND4res.ReadFrom(new XdrReader(reply.ProcedurePayload));
            }
            catch (Exception exception) when (IsCallbackFailure(exception))
            {
                return null;
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            _Gate.Wait();
            try
            {
                _Disposed = true;
                CloseUnlocked();
            }
            finally
            {
                _Gate.Release();
            }
        }

        private static bool IsCallbackFailure(Exception exception)
        {
            return exception is IOException
                || exception is SocketException
                || exception is TimeoutException
                || exception is ObjectDisposedException
                || exception is XdrDataException
                || exception is InvalidDataException
                || exception is InvalidOperationException
                || exception is ArgumentException
                || exception is RpcRecordLimitException;
        }

        private async Task<RpcMessageEnvelope> CallAsync(uint procedure, ReadOnlyMemory<byte> payload, TimeSpan timeout, CancellationToken cancellationToken)
        {
            if (!TryParseUniversalAddress(_Target.NetId, _Target.Address, out IPEndPoint? endPoint) || endPoint is null)
            {
                throw new IOException("The callback address '" + _Target.Address + "' (netid '" + _Target.NetId + "') is not a TCP universal address.");
            }

            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(timeout);
            await _Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ObjectDisposedException.ThrowIf(_Disposed, this);
                try
                {
                    if (_Transport is null)
                    {
                        TcpClient connection = new TcpClient(endPoint.AddressFamily) { NoDelay = true };
                        try
                        {
                            await connection.ConnectAsync(endPoint, deadline.Token).ConfigureAwait(false);
                        }
                        catch
                        {
                            connection.Dispose();
                            throw;
                        }

                        _Connection = connection;
                        _Transport = new RpcTcpTransport(connection.GetStream());
                    }

                    uint xid = _NextXid++;
                    RpcMessageEnvelope call = RpcMessageFactory.CreateCall(
                        xid,
                        _Target.Program,
                        CallbackVersion,
                        procedure,
                        NfsCallbackCredentials.Create(_Target.Credential),
                        RpcAuthenticationCodec.CreateNone(),
                        payload);
                    await _Transport.SendAsync(call, deadline.Token).ConfigureAwait(false);
                    while (true)
                    {
                        RpcMessageEnvelope reply = await _Transport.ReceiveAsync(deadline.Token).ConfigureAwait(false);
                        if (reply.Header.xid == xid && reply.Header.body?.mtype == msg_type.REPLY)
                        {
                            return reply;
                        }
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    CloseUnlocked();
                    throw new TimeoutException("The callback to " + endPoint + " did not answer within " + timeout + ".");
                }
                catch
                {
                    CloseUnlocked();
                    throw;
                }
            }
            finally
            {
                _Gate.Release();
            }
        }

        private void CloseUnlocked()
        {
            _Transport = null;
            try
            {
                _Connection?.Dispose();
            }
            catch (SocketException)
            {
            }

            _Connection = null;
        }
    }
}
