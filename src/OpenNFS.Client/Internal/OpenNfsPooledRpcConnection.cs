namespace OpenNFS.Client.Internal
{
    using System;
    using System.Collections.Concurrent;
    using System.IO;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RecordMarking;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Telemetry;

    /// <summary>
    /// One persistent TCP connection that multiplexes many outstanding ONC RPC calls.
    /// Calls are written one record at a time under a write gate; a single reader loop decodes record-marked replies
    /// (including multi-fragment records) and completes the pending call with the matching xid. Replies for xids that are
    /// no longer pending (for example because the caller cancelled or timed out) are discarded.
    /// </summary>
    /// <remarks>
    /// Any transport failure (EOF, reset, half-close, malformed record, write failure) closes the connection and fails every
    /// in-flight call with an <see cref="IOException"/>, which the client translates to <c>OpenNfsClientIoException</c>.
    /// A call that is cancelled or times out before any complete record arrived on the connection since it was sent, or
    /// while the reader is inside a partial record, marks the connection as retiring: it accepts no new calls and closes once its remaining calls complete, so a black-holed connection is
    /// replaced without failing the calls still sharing it.
    /// </remarks>
    internal sealed class OpenNfsPooledRpcConnection
    {
        private const int StateOpen = 0;
        private const int StateRetiring = 1;
        private const int StateClosed = 2;
        private const int ReadChunkLength = 64 * 1024;

        private readonly TcpClient _client;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly ConcurrentDictionary<uint, TaskCompletionSource<RpcMessageEnvelope>> _pending =
            new ConcurrentDictionary<uint, TaskCompletionSource<RpcMessageEnvelope>>();
        private readonly Stream _stream;
        private readonly object _stateLock = new object();
        private readonly SemaphoreSlim _writeGate = new SemaphoreSlim(1, 1);
        private long _lastActivityTicks;
        private long _recordsReceived;
        private int _inRecord;
        private string _retireReason = OpenNfsTelemetryNames.ReasonRetired;
        private int _state;

        private OpenNfsPooledRpcConnection(OpenNfsEndpoint endpoint, TcpClient client, Stream stream, RpcTransportSecurity security, int maximumReplyRecordLength)
        {
            Endpoint = endpoint;
            MaximumReplyRecordLength = maximumReplyRecordLength;
            _client = client;
            _stream = stream;
            Security = security;
            _lastActivityTicks = Environment.TickCount64;
            _ = Task.Run(ReadLoopAsync);
        }

        internal OpenNfsEndpoint Endpoint { get; }

        internal int MaximumReplyRecordLength { get; }

        /// <summary>
        /// Gets the transport security negotiated for this connection (test hook).
        /// </summary>
        internal RpcTransportSecurity Security { get; }

        internal bool IsUsable => Volatile.Read(ref _state) == StateOpen;

        internal bool IsClosed => Volatile.Read(ref _state) == StateClosed;

        internal int PendingCount => _pending.Count;

        internal long IdleMilliseconds => Environment.TickCount64 - Interlocked.Read(ref _lastActivityTicks);

        internal static async Task<OpenNfsPooledRpcConnection> ConnectAsync(
            OpenNfsEndpoint endpoint,
            TimeSpan connectionTimeout,
            string operationName,
            CancellationToken cancellationToken)
        {
            return await ConnectAsync(endpoint, connectionTimeout, operationName, null, 0, 0, OpenNfsClientSettings.DefaultMaximumReplyRecordLength, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<OpenNfsPooledRpcConnection> ConnectAsync(
            OpenNfsEndpoint endpoint,
            TimeSpan connectionTimeout,
            string operationName,
            RpcTlsClientOptions? tls,
            uint probeProgram,
            uint probeVersion,
            int maximumReplyRecordLength,
            CancellationToken cancellationToken)
        {
            TcpClient client = new TcpClient
            {
                NoDelay = true,
            };

            try
            {
                using CancellationTokenSource timeoutSource = new CancellationTokenSource(connectionTimeout);
                using CancellationTokenSource linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);
                try
                {
                    await client.ConnectAsync(endpoint.Host, endpoint.Port, linkedSource.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeoutSource.IsCancellationRequested)
                {
                    throw new TimeoutException(
                        "The client operation '" + operationName + " TCP connect' exceeded the configured timeout of " + connectionTimeout + ".");
                }
                catch (SocketException exception)
                {
                    throw new IOException(
                        "The TCP connection for '" + operationName + "' to "
                        + endpoint.Host + ":" + endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + " failed.",
                        exception);
                }

                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                if (tls is null)
                {
                    return new OpenNfsPooledRpcConnection(endpoint, client, client.GetStream(), RpcTransportSecurity.Cleartext, maximumReplyRecordLength);
                }

                // RFC 9289 Section 4.1: probe with AUTH_TLS on the new connection, then upgrade it in place.
                RpcTlsClientConnection upgraded = await RpcTlsClient.StartTlsAsync(
                    client.GetStream(),
                    probeProgram,
                    probeVersion,
                    tls,
                    cancellationToken).ConfigureAwait(false);
                return new OpenNfsPooledRpcConnection(endpoint, client, upgraded.Stream, upgraded.Security, maximumReplyRecordLength);
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        internal async Task<RpcMessageEnvelope> SendAndReceiveAsync(
            RpcMessageEnvelope callEnvelope,
            TimeSpan writeTimeout,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(callEnvelope);
            cancellationToken.ThrowIfCancellationRequested();

            uint xid = callEnvelope.Header.xid;
            TaskCompletionSource<RpcMessageEnvelope> completion =
                new TaskCompletionSource<RpcMessageEnvelope>(TaskCreationOptions.RunContinuationsAsynchronously);

            // Registration and the open-state check are atomic with retirement (CloseIfRetiredAndIdle) so a retiring
            // connection can never close underneath a call that was just admitted.
            lock (_stateLock)
            {
                if (Volatile.Read(ref _state) != StateOpen)
                {
                    throw new OpenNfsConnectionUnavailableException("The pooled RPC connection to " + DescribeEndpoint() + " is no longer accepting calls.");
                }

                if (!_pending.TryAdd(xid, completion))
                {
                    throw new IOException("An RPC with xid " + xid + " is already outstanding on the connection to " + DescribeEndpoint() + ".");
                }
            }

            OpenNfsClientInstrumentation.AdjustPendingCalls(1);
            try
            {
                return await SendAndReceiveCoreAsync(callEnvelope, xid, completion, writeTimeout, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                OpenNfsClientInstrumentation.AdjustPendingCalls(-1);
            }
        }

        private async Task<RpcMessageEnvelope> SendAndReceiveCoreAsync(
            RpcMessageEnvelope callEnvelope,
            uint xid,
            TaskCompletionSource<RpcMessageEnvelope> completion,
            TimeSpan writeTimeout,
            CancellationToken cancellationToken)
        {

            byte[] framedCall = RecordMarkingCodec.EncodeMessage(RpcMessageCodec.Encode(callEnvelope), 32768);
            long recordsBeforeSend;

            try
            {
                await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                _pending.TryRemove(xid, out _);
                throw;
            }

            try
            {
                recordsBeforeSend = Interlocked.Read(ref _recordsReceived);
                Interlocked.Exchange(ref _lastActivityTicks, Environment.TickCount64);
                // The caller's token is linked in so a cancelled or timed-out call stops a write that is blocked because the
                // server does not read; a record cut off mid-write leaves the stream unusable, so the connection is closed.
                using CancellationTokenSource writeTimeoutSource = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken);
                writeTimeoutSource.CancelAfter(writeTimeout);
                // Some socket implementations (.NET 8 on macOS among them) finish a cancelled send only after a delay, so the
                // connection is closed as soon as the caller cancels, which also ends the blocked write.
                // The call's own completion is removed first, so the failure is not set on a task its caller no longer awaits.
                using CancellationTokenRegistration closeOnCancel = cancellationToken.Register(() =>
                {
                    _pending.TryRemove(xid, out _);
                    Fail(new IOException("Sending the RPC with xid " + xid + " to " + DescribeEndpoint() + " was cancelled part way; the connection was closed."));
                });
                await _stream.WriteAsync(framedCall.AsMemory(), writeTimeoutSource.Token).ConfigureAwait(false);
                await _stream.FlushAsync(writeTimeoutSource.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (cancellationToken.IsCancellationRequested)
            {
                // The write ends with OperationCanceledException, or with an I/O or disposal error when the cancellation
                // registration closed the stream under it; either way the caller cancelled.
                _pending.TryRemove(xid, out _);
                Fail(new IOException("Sending the RPC with xid " + xid + " to " + DescribeEndpoint() + " was cancelled part way; the connection was closed."));
                if (exception is OperationCanceledException)
                {
                    throw;
                }

                throw new OperationCanceledException("Sending the RPC with xid " + xid + " was cancelled.", exception, cancellationToken);
            }
            catch (Exception exception)
            {
                _pending.TryRemove(xid, out _);
                IOException failure = new IOException(
                    "Sending the RPC with xid " + xid + " to " + DescribeEndpoint() + " failed; the connection was closed.",
                    exception);
                Fail(failure);
                throw failure;
            }
            finally
            {
                _writeGate.Release();
            }

            try
            {
                return await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                _pending.TryRemove(xid, out _);

                // Retire the connection when no complete record arrived since this call was sent (a black hole), or when the
                // reader is stuck inside a partial record (the stream can no longer deliver a reply in time). Counting records
                // instead of comparing millisecond tick values also catches a call sent in the same millisecond the
                // connection was opened.
                if (Interlocked.Read(ref _recordsReceived) == recordsBeforeSend || Volatile.Read(ref _inRecord) != 0)
                {
                    Retire();
                }
                else
                {
                    CloseIfRetiredAndIdle();
                }

                throw;
            }
        }

        internal void Retire(string reason = OpenNfsTelemetryNames.ReasonRetired)
        {
            lock (_stateLock)
            {
                if (Interlocked.CompareExchange(ref _state, StateRetiring, StateOpen) == StateOpen)
                {
                    _retireReason = reason;
                }
            }

            CloseIfRetiredAndIdle();
        }

        internal void Close(string reason = OpenNfsTelemetryNames.ReasonDisposed)
        {
            Fail(new IOException("The pooled RPC connection to " + DescribeEndpoint() + " was closed by the client."), reason);
        }

        private void CloseIfRetiredAndIdle()
        {
            lock (_stateLock)
            {
                if (Volatile.Read(ref _state) != StateRetiring || !_pending.IsEmpty)
                {
                    return;
                }
            }

            Fail(new IOException("The pooled RPC connection to " + DescribeEndpoint() + " was retired."), Volatile.Read(ref _retireReason));
        }

        private void Fail(Exception exception, string? reason = null)
        {
            if (Interlocked.Exchange(ref _state, StateClosed) == StateClosed)
            {
                return;
            }

            OpenNfsClientInstrumentation.RecordConnectionClosed(
                reason ?? (exception is OpenNfsConnectionClosedByPeerException ? OpenNfsTelemetryNames.ReasonPeerClosed : OpenNfsTelemetryNames.ReasonError));

            try
            {
                _lifetime.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                _stream.Dispose();
            }
            catch (Exception)
            {
            }

            try
            {
                _client.Dispose();
            }
            catch (Exception)
            {
            }

            IOException failure = exception is OpenNfsConnectionClosedByPeerException closedByPeer
                ? new OpenNfsConnectionClosedByPeerException(closedByPeer.Message, closedByPeer)
                : exception as IOException ?? new IOException("The pooled RPC connection to " + DescribeEndpoint() + " failed: " + exception.Message, exception);

            foreach (uint xid in _pending.Keys)
            {
                if (_pending.TryRemove(xid, out TaskCompletionSource<RpcMessageEnvelope>? completion))
                {
                    completion.TrySetException(failure);
                }
            }
        }

        private async Task ReadLoopAsync()
        {
            byte[] header = new byte[RecordMarkingCodec.HeaderLength];
            CancellationToken token = _lifetime.Token;

            try
            {
                while (!token.IsCancellationRequested)
                {
                    byte[] record = Array.Empty<byte>();
                    int recordLength = 0;
                    bool sawHeader = false;
                    while (true)
                    {
                        if (!await ReadExactlyAsync(header, 0, header.Length, token).ConfigureAwait(false))
                        {
                            if (!sawHeader)
                            {
                                throw new OpenNfsConnectionClosedByPeerException("The server closed the TCP connection to " + DescribeEndpoint() + ".");
                            }

                            throw new IOException("The TCP connection to " + DescribeEndpoint() + " closed in the middle of an RPC record.");
                        }

                        sawHeader = true;
                        Volatile.Write(ref _inRecord, 1);
                        RecordMarkingFragmentHeader fragmentHeader = RecordMarkingCodec.ReadHeader(header);
                        long declaredLength = (long)recordLength + fragmentHeader.FragmentLength;
                        if (declaredLength > MaximumReplyRecordLength)
                        {
                            throw new RpcRecordLimitException(declaredLength, MaximumReplyRecordLength);
                        }

                        // RFC 5531 Section 11: the fragment length comes from the peer, so the buffer grows only as bytes
                        // arrive (doubling, in chunks of at most ReadChunkLength) and a header alone never sizes an allocation.
                        // Doubling is capped by the record limit, not by the end of the current fragment, so many tiny
                        // fragments cost amortized linear copying.
                        int target = (int)declaredLength;
                        while (recordLength < target)
                        {
                            int chunk = Math.Min(ReadChunkLength, target - recordLength);
                            int needed = recordLength + chunk;
                            if (record.Length < needed)
                            {
                                int capacity = Math.Max(needed, (int)Math.Min(MaximumReplyRecordLength, (long)record.Length * 2));
                                byte[] grown = new byte[capacity];
                                Buffer.BlockCopy(record, 0, grown, 0, recordLength);
                                record = grown;
                            }

                            if (!await ReadExactlyAsync(record, recordLength, chunk, token).ConfigureAwait(false))
                            {
                                throw new IOException("The TCP connection to " + DescribeEndpoint() + " closed in the middle of an RPC record.");
                            }

                            recordLength += chunk;
                        }

                        if (fragmentHeader.IsLastFragment)
                        {
                            break;
                        }
                    }

                    RpcMessageEnvelope envelope = RpcMessageCodec.Decode(record.AsMemory(0, recordLength));
                    Volatile.Write(ref _inRecord, 0);
                    Interlocked.Increment(ref _recordsReceived);
                    Interlocked.Exchange(ref _lastActivityTicks, Environment.TickCount64);

                    if (envelope.Header.body?.mtype == msg_type.REPLY
                        && _pending.TryRemove(envelope.Header.xid, out TaskCompletionSource<RpcMessageEnvelope>? completion))
                    {
                        completion.TrySetResult(envelope);
                    }

                    CloseIfRetiredAndIdle();
                }
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
        }

        private async Task<bool> ReadExactlyAsync(byte[] buffer, int start, int count, CancellationToken cancellationToken)
        {
            int offset = start;
            int end = start + count;
            while (offset < end)
            {
                int read = await _stream.ReadAsync(buffer.AsMemory(offset, end - offset), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return false;
                }

                offset += read;
            }

            return true;
        }

        private string DescribeEndpoint()
        {
            return Endpoint.Host + ":" + Endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
