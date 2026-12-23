namespace Test.Shared
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Assertions shared by the RPCSEC_GSS hardening cases.
    /// </summary>
    internal static class HardeningGssSupport
    {
        internal static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        /// <summary>
        /// Requires an accepted SUCCESS whose verifier and body verify (RFC 2203 Section 5.3.3.2) and returns the results.
        /// </summary>
        internal static byte[] RequireSuccess(HardeningGssReply reply, string context)
        {
            Require(
                reply.IsAccepted(accept_stat.SUCCESS) && reply.VerifierValid && reply.BodyValid,
                context + ": expected MSG_ACCEPTED SUCCESS with a verifier holding the checksum of the sequence number and a verified body, got " + reply.Describe() + ".");
            return reply.Results;
        }

        /// <summary>
        /// Requires an accepted reply with the given status and a verifier holding the checksum of the sequence number.
        /// </summary>
        internal static void RequireAccepted(HardeningGssReply reply, accept_stat status, string context)
        {
            Require(
                reply.IsAccepted(status) && reply.VerifierValid,
                context + ": expected MSG_ACCEPTED " + status + " with a verifier holding the checksum of the sequence number, got " + reply.Describe() + ".");
        }

        internal static void RequireDenied(HardeningGssReply reply, auth_stat status, string context)
        {
            Require(reply.IsDenied(status), context + ": expected MSG_DENIED AUTH_ERROR " + status + ", got " + reply.Describe() + ".");
        }

        internal static void RequireDenied(HardeningGssInitReply reply, auth_stat status, string context)
        {
            Require(reply.IsDenied(status), context + ": expected MSG_DENIED AUTH_ERROR " + status + ", got " + reply.Describe() + ".");
        }

        /// <summary>
        /// Requires that the server sent nothing and kept the connection open (RFC 2203 Sections 5.3.3.1 and 5.3.3.4).
        /// </summary>
        internal static void RequireSilent(HardeningGssReply reply, string context)
        {
            Require(reply.Outcome == HardeningReadOutcome.Silent, context + ": expected the request to be dropped without a reply, got " + reply.Describe() + ".");
        }

        internal static async Task<HardeningGssTestClient> ConnectEstablishedAsync(int port, uint program, uint version, string principal, CancellationToken cancellationToken)
        {
            HardeningGssTestClient client = await HardeningGssTestClient.ConnectAsync(port, program, version, cancellationToken).ConfigureAwait(false);
            try
            {
                await client.EstablishAsync(principal, twoStep: true, cancellationToken).ConfigureAwait(false);
                return client;
            }
            catch
            {
                await client.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        internal static string ServiceName(uint service)
        {
            return service == HardeningGssTestClient.ServiceNone ? "none" : service == HardeningGssTestClient.ServiceIntegrity ? "integrity" : "privacy";
        }
    }
}
