namespace OpenNFS.Client.Internal
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;

    /// <summary>
    /// One call and its reply on a connection that carries a single outstanding call at a time (the NFSv4.1 session
    /// connection and the grouped NFSv4.2 session connection).
    /// </summary>
    /// <remarks>
    /// The reply is the first REPLY whose xid matches the call; any other record (a stale reply, a reply with a wrong xid,
    /// a CALL) is discarded, as RFC 5531 Section 9 has the client match replies to calls by xid. The whole exchange, send
    /// and every record read until the matching reply, is bounded by one call timeout. A record that does not decode as an
    /// RPC message surfaces as an <see cref="IOException"/>. After any failure the record stream may be out of step, so the
    /// caller must stop using the connection.
    /// </remarks>
    internal static class OpenNfsSingleCallRpcExchange
    {
        internal static RpcTransportOptions CreateTransportOptions(TimeSpan callTimeout, int maximumReplyRecordLength)
        {
            return new RpcTransportOptions(
                timeouts: new RpcTransportTimeouts(
                    readTimeout: callTimeout,
                    writeTimeout: callTimeout))
            {
                MaximumRecordLength = maximumReplyRecordLength,
            };
        }

        internal static async Task<RpcMessageEnvelope> ExchangeAsync(
            RpcTcpTransport transport,
            RpcMessageEnvelope call,
            TimeSpan callTimeout,
            string operationName,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(transport);
            ArgumentNullException.ThrowIfNull(call);
            ArgumentNullException.ThrowIfNull(operationName);
            cancellationToken.ThrowIfCancellationRequested();

            using CancellationTokenSource deadline = new CancellationTokenSource(callTimeout);
            using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
            uint xid = call.Header.xid;

            try
            {
                await transport.SendAsync(call, linked.Token).ConfigureAwait(false);
                while (true)
                {
                    RpcMessageEnvelope reply;
                    try
                    {
                        reply = await transport.ReceiveAsync(linked.Token).ConfigureAwait(false);
                    }
                    catch (Exception exception) when (exception is FormatException || exception is InvalidDataException || exception is ArgumentException)
                    {
                        throw new IOException("The " + operationName + " connection delivered a record that is not an RPC message.", exception);
                    }

                    if (reply.Header.xid == xid && reply.Header.body?.mtype == msg_type.REPLY)
                    {
                        return reply;
                    }
                }
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                throw new TimeoutException(
                    "The " + operationName + " call did not receive its reply within the call timeout of " + callTimeout + ".",
                    exception);
            }
        }
    }
}
