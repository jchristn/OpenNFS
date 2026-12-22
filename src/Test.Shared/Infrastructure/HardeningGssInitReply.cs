namespace Test.Shared.Infrastructure
{
    using System;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// A reply to an RPCSEC_GSS creation request, with <c>rpc_gss_init_res</c> (RFC 2203 Section 5.2.3.1) decoded when the
    /// reply is an accepted SUCCESS.
    /// </summary>
    internal sealed class HardeningGssInitReply
    {
        private HardeningGssInitReply(HardeningReadOutcome outcome, RpcMessageEnvelope? envelope)
        {
            Outcome = outcome;
            Envelope = envelope;
        }

        internal HardeningReadOutcome Outcome { get; }

        internal RpcMessageEnvelope? Envelope { get; }

        internal bool HasResult { get; private set; }

        internal byte[] Handle { get; private set; } = Array.Empty<byte>();

        internal uint Major { get; private set; } = uint.MaxValue;

        internal uint Minor { get; private set; }

        internal uint Window { get; private set; }

        internal byte[] Token { get; private set; } = Array.Empty<byte>();

        internal auth_flavor? VerifierFlavor { get; private set; }

        internal byte[] VerifierBody { get; private set; } = Array.Empty<byte>();

        internal static HardeningGssInitReply From(HardeningReadResult read, uint xid)
        {
            HardeningGssInitReply result = new HardeningGssInitReply(read.Outcome, read.Reply);
            accepted_reply? accepted = read.Reply?.Header.body?.rbody?.stat == reply_stat.MSG_ACCEPTED ? read.Reply.Header.body.rbody.areply : null;
            if (read.Reply is null || read.Reply.Header.xid != xid || accepted is null)
            {
                return result;
            }

            result.VerifierFlavor = accepted.verf?.flavor;
            result.VerifierBody = accepted.verf?.body ?? Array.Empty<byte>();
            if (accepted.reply_data?.stat != accept_stat.SUCCESS)
            {
                return result;
            }

            try
            {
                XdrReader reader = new XdrReader(read.Reply.ProcedurePayload);
                result.Handle = reader.ReadVariableOpaque();
                result.Major = reader.ReadUInt32();
                result.Minor = reader.ReadUInt32();
                result.Window = reader.ReadUInt32();
                result.Token = reader.ReadVariableOpaque();
                reader.EnsureFullyConsumed();
                result.HasResult = true;
            }
            catch (XdrDataException)
            {
                result.HasResult = false;
            }

            return result;
        }

        internal bool IsDenied(auth_stat status)
        {
            rejected_reply? rejected = Envelope?.Header.body?.rbody?.stat == reply_stat.MSG_DENIED ? Envelope.Header.body.rbody.rreply : null;
            return rejected?.stat == reject_stat.AUTH_ERROR && rejected.stat_value == status;
        }

        internal string Describe()
        {
            return HardeningRpcWire.Describe(Envelope) + (HasResult
                ? " init_res handle=" + Convert.ToHexString(Handle) + " major=" + Major + " minor=" + Minor + " window=" + Window
                    + " token=" + Convert.ToHexString(Token) + " verf=" + VerifierFlavor + "/" + Convert.ToHexString(VerifierBody)
                : " (no init_res)");
        }
    }
}
