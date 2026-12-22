namespace Test.Shared.Infrastructure
{
    using System;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// One reply as the RPCSEC_GSS test client saw it: what came back (a reply, nothing, or a closed connection), whether its
    /// verifier carried the checksum RFC 2203 requires, and the procedure results after the integrity or privacy body was
    /// verified and unwrapped.
    /// </summary>
    internal sealed class HardeningGssReply
    {
        internal HardeningGssReply(HardeningReadOutcome outcome, RpcMessageEnvelope? envelope, bool verifierValid, bool bodyValid, byte[] results, string? problem)
        {
            Outcome = outcome;
            Envelope = envelope;
            VerifierValid = verifierValid;
            BodyValid = bodyValid;
            Results = results;
            Problem = problem;
        }

        internal HardeningReadOutcome Outcome { get; }

        internal RpcMessageEnvelope? Envelope { get; }

        /// <summary>
        /// Gets a value indicating whether an accepted reply's verifier is RPCSEC_GSS carrying the checksum of the expected
        /// value (RFC 2203 Section 5.3.3.2 or Section 5.2.3.1).
        /// </summary>
        internal bool VerifierValid { get; }

        /// <summary>
        /// Gets a value indicating whether a SUCCESS reply's body verified, unwrapped and carried the request's sequence
        /// number (RFC 2203 Section 5.3.3.2); true for services that wrap nothing.
        /// </summary>
        internal bool BodyValid { get; }

        internal byte[] Results { get; }

        internal string? Problem { get; }

        internal bool IsAccepted(accept_stat status)
        {
            return Envelope?.Header.body?.rbody?.stat == reply_stat.MSG_ACCEPTED
                && Envelope.Header.body.rbody.areply?.reply_data?.stat == status;
        }

        internal bool IsDenied(auth_stat status)
        {
            rejected_reply? rejected = Envelope?.Header.body?.rbody?.stat == reply_stat.MSG_DENIED ? Envelope.Header.body.rbody.rreply : null;
            return rejected?.stat == reject_stat.AUTH_ERROR && rejected.stat_value == status;
        }

        internal string Describe()
        {
            if (Outcome != HardeningReadOutcome.Reply)
            {
                return Outcome.ToString();
            }

            return HardeningRpcWire.Describe(Envelope) + " verifierValid=" + VerifierValid + " bodyValid=" + BodyValid
                + (Problem is null ? string.Empty : " problem=" + Problem) + " results=" + Convert.ToHexString(Results.AsSpan(0, Math.Min(Results.Length, 32)));
        }
    }
}
