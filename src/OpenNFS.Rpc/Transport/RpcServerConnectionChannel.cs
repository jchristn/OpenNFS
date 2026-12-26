namespace OpenNFS.Rpc.Transport
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// One accepted TCP connection seen as a channel the server can also send calls on: the NFSv4.1 backchannel
    /// (RFC 8881 Section 2.10.3.1) runs server-to-client calls over a connection the client opened, so the connection
    /// loop routes every REPLY it reads to the call that is waiting for it and serializes every record it writes.
    /// </summary>
    /// <remarks>
    /// The connection loop of <see cref="RpcTcpServerConnection"/> creates one channel per connection and makes it
    /// <see cref="Current"/> for every call it dispatches, so a program can remember the channel a request arrived on.
    /// Thread safe: <see cref="SendAsync"/> and <see cref="CallAsync"/> may be called from any thread.
    /// </remarks>
    internal sealed class RpcServerConnectionChannel
    {
        private const int MessageTypeOffset = 4;

        private static readonly AsyncLocal<RpcServerConnectionChannel?> _Current = new AsyncLocal<RpcServerConnectionChannel?>();

        private readonly ConcurrentDictionary<uint, TaskCompletionSource<RpcMessageEnvelope>> _Pending = new ConcurrentDictionary<uint, TaskCompletionSource<RpcMessageEnvelope>>();
        private readonly SemaphoreSlim _SendGate = new SemaphoreSlim(1, 1);
        private readonly CancellationTokenSource _Closed = new CancellationTokenSource();
        private RpcTcpTransport _Transport;
        private int _NextXid;

        internal RpcServerConnectionChannel(string identity, RpcTcpTransport transport)
        {
            ArgumentException.ThrowIfNullOrEmpty(identity);
            ArgumentNullException.ThrowIfNull(transport);
            Identity = identity;
            _Transport = transport;
            _NextXid = Random.Shared.Next(1, int.MaxValue);
        }

        /// <summary>
        /// Gets the channel of the connection whose call is being dispatched on this asynchronous flow, or null outside a
        /// TCP connection loop (in-process tests, UDP).
        /// </summary>
        internal static RpcServerConnectionChannel? Current => _Current.Value;

        /// <summary>Gets the connection identity the loop hands to the program handler.</summary>
        internal string Identity { get; }

        /// <summary>Gets a value indicating whether the connection is still open.</summary>
        internal bool IsOpen => !_Closed.IsCancellationRequested;

        /// <summary>Gets a token that is canceled when the connection closes.</summary>
        internal CancellationToken ClosedToken => _Closed.Token;

        /// <summary>Gets the number of server-initiated calls waiting for a reply.</summary>
        internal int PendingCallCount => _Pending.Count;

        internal static void SetCurrent(RpcServerConnectionChannel? channel)
        {
            _Current.Value = channel;
        }

        /// <summary>
        /// Returns true when the record is an RPC REPLY (message type 1, RFC 5531 Section 9) rather than a CALL.
        /// </summary>
        /// <param name="record">The record read from the connection.</param>
        /// <returns>True for a REPLY.</returns>
        internal static bool IsReply(byte[] record)
        {
            return record is not null
                && record.Length >= MessageTypeOffset + 4
                && BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(MessageTypeOffset)) == (uint)msg_type.REPLY;
        }

        internal void ReplaceTransport(RpcTcpTransport transport)
        {
            ArgumentNullException.ThrowIfNull(transport);
            _Transport = transport;
        }

        /// <summary>
        /// Writes one record, never interleaved with another record written on this connection.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the record is written.</returns>
        internal async Task SendAsync(RpcMessageEnvelope message, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(message);
            await _SendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await _Transport.SendAsync(message, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _SendGate.Release();
            }
        }

        /// <summary>
        /// Sends a server-initiated call on this connection and waits for the client's reply.
        /// </summary>
        /// <param name="program">RPC program (the callback program the client named).</param>
        /// <param name="version">Program version.</param>
        /// <param name="procedure">Procedure number.</param>
        /// <param name="credential">Call credential.</param>
        /// <param name="payload">Encoded arguments.</param>
        /// <param name="timeout">How long to wait for the reply; greater than zero.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The reply.</returns>
        /// <exception cref="IOException">The connection is closed or closes before the reply arrives.</exception>
        /// <exception cref="TimeoutException">No reply arrived within <paramref name="timeout"/>.</exception>
        internal async Task<RpcMessageEnvelope> CallAsync(
            uint program,
            uint version,
            uint procedure,
            opaque_auth credential,
            ReadOnlyMemory<byte> payload,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(credential);
            if (timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The callback timeout must be greater than zero.");
            }

            if (!IsOpen)
            {
                throw new IOException("The connection " + Identity + " is closed.");
            }

            uint xid = unchecked((uint)Interlocked.Increment(ref _NextXid));
            TaskCompletionSource<RpcMessageEnvelope> completion = new TaskCompletionSource<RpcMessageEnvelope>(TaskCreationOptions.RunContinuationsAsynchronously);
            _Pending[xid] = completion;
            try
            {
                RpcMessageEnvelope call = RpcMessageFactory.CreateCall(xid, program, version, procedure, credential, RpcAuthenticationCodec.CreateNone(), payload);
                await SendAsync(call, cancellationToken).ConfigureAwait(false);
                using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _Closed.Token);
                linked.CancelAfter(timeout);
                try
                {
                    return await completion.Task.WaitAsync(linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    if (_Closed.IsCancellationRequested)
                    {
                        throw new IOException("The connection " + Identity + " closed before the reply to xid " + xid + " arrived.");
                    }

                    throw new TimeoutException("No reply to the callback with xid " + xid + " arrived on " + Identity + " within " + timeout + ".");
                }
            }
            finally
            {
                _Pending.TryRemove(xid, out _);
            }
        }

        /// <summary>
        /// Hands a REPLY record read by the connection loop to the call waiting for it. A reply nobody waits for (late,
        /// duplicate, or malformed) is dropped, as RFC 5531 lets a caller ignore replies it does not expect.
        /// </summary>
        /// <param name="record">The REPLY record.</param>
        /// <returns>True when a waiting call took the reply.</returns>
        internal bool TryCompleteReply(byte[] record)
        {
            ArgumentNullException.ThrowIfNull(record);
            RpcMessageEnvelope reply;
            try
            {
                reply = RpcMessageCodec.Decode(record);
            }
            catch (Exception exception) when (exception is XdrDataException || exception is InvalidDataException)
            {
                return false;
            }

            if (!_Pending.TryRemove(reply.Header.xid, out TaskCompletionSource<RpcMessageEnvelope>? completion))
            {
                return false;
            }

            return completion.TrySetResult(reply);
        }

        /// <summary>
        /// Marks the connection closed and fails every call still waiting for a reply.
        /// </summary>
        internal void Close()
        {
            try
            {
                _Closed.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            foreach (KeyValuePair<uint, TaskCompletionSource<RpcMessageEnvelope>> pending in _Pending)
            {
                pending.Value.TrySetException(new IOException("The connection " + Identity + " closed."));
            }

            _Pending.Clear();
        }
    }
}
