namespace Test.Shared.Compliance
{
    using System;
    using System.Threading;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// RPC call construction and reply checks shared by the MOUNT, NFSv3, NLM and NSM compliance cases (RFC 5531).
    /// </summary>
    internal static class V3ComplianceRpc
    {
        /// <summary>Machine name sent in the AUTH_SYS credential.</summary>
        internal const string MachineName = "onfs-comp-v3-client";

        private static int _NextXid = 0x5C300000;

        /// <summary>Gets a fresh transaction id.</summary>
        /// <returns>The xid.</returns>
        internal static uint NextXid()
        {
            return unchecked((uint)Interlocked.Increment(ref _NextXid));
        }

        /// <summary>
        /// Builds a call with an AUTH_SYS (uid 0, gid 0) or AUTH_NONE credential.
        /// </summary>
        /// <param name="program">Program number.</param>
        /// <param name="version">Program version.</param>
        /// <param name="procedure">Procedure number.</param>
        /// <param name="payload">Encoded arguments.</param>
        /// <param name="authSys">True for AUTH_SYS, false for AUTH_NONE.</param>
        /// <returns>The call.</returns>
        internal static RpcMessageEnvelope Call(uint program, uint version, uint procedure, ReadOnlyMemory<byte> payload, bool authSys)
        {
            opaque_auth credential = authSys
                ? RpcAuthenticationCodec.CreateSystem(new authsys_parms
                {
                    stamp = 1,
                    machinename = MachineName,
                    uid = 0,
                    gid = 0,
                    gids = Array.Empty<uint>(),
                })
                : RpcAuthenticationCodec.CreateNone();
            return RpcMessageFactory.CreateCall(
                xid: NextXid(),
                program: program,
                version: version,
                procedure: procedure,
                credential: credential,
                verifier: RpcAuthenticationCodec.CreateNone(),
                procedurePayload: payload);
        }

        /// <summary>
        /// Encodes a value with its generated XDR writer.
        /// </summary>
        /// <typeparam name="T">Value type.</typeparam>
        /// <param name="value">Value.</param>
        /// <param name="write">Writer.</param>
        /// <returns>The bytes.</returns>
        internal static byte[] Encode<T>(T value, Action<T, XdrWriter> write)
        {
            XdrWriter writer = new XdrWriter();
            write(value, writer);
            return writer.ToArray();
        }

        /// <summary>
        /// Gets the accept_stat of an accepted reply, or throws when the reply was denied.
        /// </summary>
        /// <param name="reply">Reply.</param>
        /// <returns>The accept status.</returns>
        /// <exception cref="InvalidOperationException">The reply is not MSG_ACCEPTED.</exception>
        internal static accept_stat AcceptStatus(RpcMessageEnvelope reply)
        {
            ArgumentNullException.ThrowIfNull(reply);
            accept_stat? status = reply.Header.body?.rbody?.stat == reply_stat.MSG_ACCEPTED ? reply.Header.body.rbody.areply?.reply_data?.stat : null;
            if (status is null)
            {
                throw new InvalidOperationException("Expected an accepted RPC reply (RFC 5531 Section 9), got " + DescribeReply(reply) + ".");
            }

            return status.Value;
        }

        /// <summary>
        /// Checks that a reply is accepted with the given status.
        /// </summary>
        /// <param name="reply">Reply.</param>
        /// <param name="expected">Expected accept_stat.</param>
        /// <param name="context">What was called.</param>
        /// <exception cref="InvalidOperationException">The status differs.</exception>
        internal static void ExpectAccepted(RpcMessageEnvelope reply, accept_stat expected, string context)
        {
            accept_stat actual = AcceptStatus(reply);
            if (actual != expected)
            {
                throw new InvalidOperationException(context + ": expected accept_stat " + expected + ", got " + actual + ".");
            }
        }

        /// <summary>
        /// Checks that a reply was denied with AUTH_ERROR and the given auth_stat.
        /// </summary>
        /// <param name="reply">Reply.</param>
        /// <param name="expected">Expected auth_stat.</param>
        /// <param name="context">What was called.</param>
        /// <exception cref="InvalidOperationException">The reply differs.</exception>
        internal static void ExpectAuthError(RpcMessageEnvelope reply, auth_stat expected, string context)
        {
            rejected_reply? rejected = reply.Header.body?.rbody?.rreply;
            if (reply.Header.body?.rbody?.stat != reply_stat.MSG_DENIED || rejected?.stat != reject_stat.AUTH_ERROR || rejected.stat_value != expected)
            {
                throw new InvalidOperationException(context + ": expected MSG_DENIED AUTH_ERROR " + expected + ", got " + DescribeReply(reply) + ".");
            }
        }

        /// <summary>
        /// Decodes the result of an accepted SUCCESS reply.
        /// </summary>
        /// <typeparam name="T">Result type.</typeparam>
        /// <param name="reply">Reply.</param>
        /// <param name="read">Reader.</param>
        /// <param name="context">What was called.</param>
        /// <returns>The result.</returns>
        /// <exception cref="InvalidOperationException">The reply is not SUCCESS or has trailing bytes.</exception>
        internal static T Decode<T>(RpcMessageEnvelope reply, Func<XdrReader, T> read, string context)
        {
            ExpectAccepted(reply, accept_stat.SUCCESS, context);
            XdrReader reader = new XdrReader(reply.ProcedurePayload);
            T value = read(reader);
            if (reader.Position != reply.ProcedurePayload.Length)
            {
                throw new InvalidOperationException(context + ": the result has " + (reply.ProcedurePayload.Length - reader.Position) + " bytes after the XDR value.");
            }

            return value;
        }

        /// <summary>
        /// Describes a reply for failure messages.
        /// </summary>
        /// <param name="reply">Reply.</param>
        /// <returns>The description.</returns>
        internal static string DescribeReply(RpcMessageEnvelope reply)
        {
            reply_body? body = reply.Header.body?.rbody;
            if (body?.stat == reply_stat.MSG_ACCEPTED)
            {
                return "MSG_ACCEPTED " + body.areply?.reply_data?.stat;
            }

            return "MSG_DENIED " + body?.rreply?.stat + " " + body?.rreply?.stat_value;
        }
    }
}
