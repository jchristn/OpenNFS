namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Decode-hardening cases over a real TCP connection to a started server application (single NFS port 46610): hostile
    /// arguments get their specification replies and the connection keeps serving calls afterwards.
    /// </summary>
    internal static class HardeningDecodeTcpCases
    {
        private const int SinglePort = 46610;
        private const uint NfsProgram = 100003U;

        internal static async Task HostileArgumentsOverTcpAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(
                cancellationToken,
                singlePort: true,
                singlePortNumber: SinglePort).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(SinglePort, cancellationToken).ConfigureAwait(false);
            uint xid = 0x48445400U;

            // NFSv3 GETATTR with a 65-byte handle, and LOOKUP with a hostile name length: GARBAGE_ARGS (RFC 5531 Section 9).
            XdrWriter getattr = new XdrWriter();
            getattr.WriteVariableOpaque(new byte[65]);
            await ExpectAcceptAsync(connection, Call(xid++, 3U, 1U, getattr.ToArray()), accept_stat.GARBAGE_ARGS, "NFSv3 GETATTR with a 65-byte handle", cancellationToken).ConfigureAwait(false);

            XdrWriter lookup = new XdrWriter();
            lookup.WriteVariableOpaque(new byte[8]);
            lookup.WriteUInt32(0xFFFFFFF0U);
            await ExpectAcceptAsync(connection, Call(xid++, 3U, 3U, lookup.ToArray()), accept_stat.GARBAGE_ARGS, "NFSv3 LOOKUP with name length 0xFFFFFFF0", cancellationToken).ConfigureAwait(false);

            // NFSv4.0 COMPOUND declaring 0xFFFFFFFF operations with one present: PUTROOTFH runs, then NFS4ERR_BADXDR.
            List<byte[]> one = new List<byte[]> { HardeningDecodeCompoundFuzz.EncodeOperation(HardeningDecodeCompoundFuzz.OpPutRootFh, writer => { }) };
            RpcMessageEnvelope huge = await ExpectAcceptAsync(
                connection,
                Call(xid++, 4U, 1U, HardeningDecodeCompoundFuzz.EncodeCompound(Encoding.ASCII.GetBytes("tcp"), 0U, 0xFFFFFFFFU, one)),
                accept_stat.SUCCESS,
                "NFSv4.0 numops 0xFFFFFFFF",
                cancellationToken).ConfigureAwait(false);
            ExpectStatuses(huge, new int[] { 0, HardeningDecodeCompoundFuzz.BadXdr }, "NFSv4.0 numops 0xFFFFFFFF");

            // An unknown operation number: OP_ILLEGAL with NFS4ERR_OP_ILLEGAL (RFC 7530 Section 15.2.4).
            List<byte[]> illegal = new List<byte[]>
            {
                HardeningDecodeCompoundFuzz.EncodeOperation(HardeningDecodeCompoundFuzz.OpPutRootFh, writer => { }),
                HardeningDecodeCompoundFuzz.EncodeOperation(9999U, writer => writer.WriteUInt32(1U)),
            };
            RpcMessageEnvelope illegalReply = await ExpectAcceptAsync(
                connection,
                Call(xid++, 4U, 1U, HardeningDecodeCompoundFuzz.EncodeCompound(Encoding.ASCII.GetBytes("tcp"), 0U, 2U, illegal)),
                accept_stat.SUCCESS,
                "NFSv4.0 operation 9999",
                cancellationToken).ConfigureAwait(false);
            ExpectStatuses(illegalReply, new int[] { 0, HardeningDecodeCompoundFuzz.OpIllegalStatus }, "NFSv4.0 operation 9999");

            // NULL with argument bytes, then plain NULL: the connection still answers.
            await ExpectAcceptAsync(connection, Call(xid++, 3U, 0U, new byte[] { 0, 0, 0, 1 }), accept_stat.GARBAGE_ARGS, "NFSv3 NULL with an argument", cancellationToken).ConfigureAwait(false);
            await ExpectAcceptAsync(connection, Call(xid++, 3U, 0U, Array.Empty<byte>()), accept_stat.SUCCESS, "NFSv3 NULL after hostile calls", cancellationToken).ConfigureAwait(false);
            await ExpectAcceptAsync(connection, Call(xid++, 4U, 0U, Array.Empty<byte>()), accept_stat.SUCCESS, "NFSv4 NULL after hostile calls", cancellationToken).ConfigureAwait(false);
        }

        private static RpcMessageEnvelope Call(uint xid, uint version, uint procedure, byte[] payload)
        {
            return RpcMessageFactory.CreateCall(
                xid: xid,
                program: NfsProgram,
                version: version,
                procedure: procedure,
                credential: HardeningDecodeHarness.CreateAuthSys(),
                verifier: RpcAuthenticationCodec.CreateNone(),
                procedurePayload: payload);
        }

        private static async Task<RpcMessageEnvelope> ExpectAcceptAsync(
            RawRpcTestConnection connection,
            RpcMessageEnvelope call,
            accept_stat expected,
            string context,
            CancellationToken cancellationToken)
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(HardeningDecodeHarness.CallTimeout);
            RpcMessageEnvelope reply = await connection.CallAsync(call, timeout.Token).ConfigureAwait(false);
            if (reply.Header.xid != call.Header.xid)
            {
                throw new InvalidOperationException(context + ": the reply xid " + reply.Header.xid + " does not match the call " + call.Header.xid + ".");
            }

            HardeningDecodeProgramCases.ExpectAccept(reply, expected, context + " over TCP");
            return reply;
        }

        private static void ExpectStatuses(RpcMessageEnvelope reply, int[] expected, string context)
        {
            XdrReader reader = new XdrReader(reply.ProcedurePayload);
            int status = reader.ReadInt32();
            reader.ReadVariableOpaque();
            uint count = reader.ReadUInt32();
            List<int> statuses = new List<int>();
            for (uint index = 0; index < count; index++)
            {
                reader.ReadUInt32();
                // PUTROOTFH4res and every failed result here carry only their status.
                statuses.Add(reader.ReadInt32());
            }

            if (statuses.Count != expected.Length || status != expected[expected.Length - 1])
            {
                throw new InvalidOperationException(context + " over TCP: expected [" + string.Join(",", expected) + "], got [" + string.Join(",", statuses) + "] status " + status + ".");
            }

            for (int index = 0; index < expected.Length; index++)
            {
                if (statuses[index] != expected[index])
                {
                    throw new InvalidOperationException(context + " over TCP: expected [" + string.Join(",", expected) + "], got [" + string.Join(",", statuses) + "].");
                }
            }
        }
    }
}
