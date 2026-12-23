namespace Test.Shared
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using Test.Shared.Infrastructure;
    using static Test.Shared.HardeningGssSupport;

    /// <summary>
    /// Damaged integrity and privacy bodies (RFC 2203 Section 5.3.3.1) and mechanism failures while sealing a reply
    /// (Section 5.3.3.4).
    /// </summary>
    internal static class HardeningGssFaultCases
    {
        /// <summary>
        /// An integrity body whose sequence number differs from the credential's, an integrity checksum that does not verify,
        /// and a privacy body that does not unwrap each get GARBAGE_ARGS with a verifier holding the checksum of the sequence
        /// number, and the connection keeps serving.
        /// </summary>
        internal static async Task DamagedBodiesGetGarbageArgsAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using HardeningGssTestClient client = await ConnectEstablishedAsync(server.Application.Nfs40Port, 100003U, 4U, "trent", cancellationToken).ConfigureAwait(false);
            byte[] compound = HardeningGssNfs40Payloads.ReadFile("hello.txt", 64U);
            foreach (uint service in new[] { HardeningGssTestClient.ServiceIntegrity, HardeningGssTestClient.ServicePrivacy })
            {
                uint sequence = client.NextSequence++;
                uint xid = HardeningGssTestClient.NewXid();
                byte[] mismatched = client.BuildDataCall(xid, 1U, compound, service, sequence, HardeningGssTestClient.GssProcData, tamperHeaderChecksum: false, bodySequence: sequence + 1U);
                RequireAccepted(client.CheckReply(await client.SendAsync(mismatched, HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false), xid, sequence, service), accept_stat.GARBAGE_ARGS, ServiceName(service) + " body with another sequence number");

                sequence = client.NextSequence++;
                xid = HardeningGssTestClient.NewXid();
                byte[] damaged = client.BuildDataCall(xid, 1U, compound, service, sequence, HardeningGssTestClient.GssProcData, tamperHeaderChecksum: false, bodySequence: sequence);
                damaged[damaged.Length - 1] ^= 0x5A;
                RequireAccepted(client.CheckReply(await client.SendAsync(damaged, HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false), xid, sequence, service), accept_stat.GARBAGE_ARGS, ServiceName(service) + " body with a damaged checksum or wrap token");
            }

            RequireSuccess(await client.CallAsync(1U, compound, HardeningGssTestClient.ServicePrivacy, cancellationToken).ConfigureAwait(false), "READ after the damaged bodies");
        }

        /// <summary>
        /// When GSS_GetMIC fails for the reply verifier the reply is MSG_DENIED RPCSEC_GSS_CTXPROBLEM (Section 5.3.3.4.1);
        /// when it fails for integrity results, or GSS_Wrap fails for privacy results, no reply is sent (Sections 5.3.3.4.1
        /// and 5.3.3.4.4). The service none is unaffected by body failures.
        /// </summary>
        internal static async Task MechanismFailuresWhileSealingAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            HardeningGssTestMechanism mechanism = server.Mechanism!;
            await using HardeningGssTestClient client = await ConnectEstablishedAsync(server.Application.Nfs40Port, 100003U, 4U, "victor", cancellationToken).ConfigureAwait(false);
            byte[] compound = HardeningGssNfs40Payloads.ReadFile("hello.txt", 64U);
            try
            {
                mechanism.FailBodyMic = true;
                RequireSilent(await CallQuietlyAsync(client, compound, HardeningGssTestClient.ServiceIntegrity, cancellationToken).ConfigureAwait(false), "integrity results whose GSS_GetMIC fails");
                RequireSuccess(await client.CallAsync(1U, compound, HardeningGssTestClient.ServiceNone, cancellationToken).ConfigureAwait(false), "service none while GSS_GetMIC fails for bodies");
                mechanism.FailBodyMic = false;

                mechanism.FailWrap = true;
                RequireSilent(await CallQuietlyAsync(client, compound, HardeningGssTestClient.ServicePrivacy, cancellationToken).ConfigureAwait(false), "privacy results whose GSS_Wrap fails");
                RequireSuccess(await client.CallAsync(1U, compound, HardeningGssTestClient.ServiceIntegrity, cancellationToken).ConfigureAwait(false), "integrity while GSS_Wrap fails");
                mechanism.FailWrap = false;

                mechanism.FailVerifierMic = true;
                RequireDenied(await client.CallAsync(1U, compound, HardeningGssTestClient.ServiceNone, cancellationToken).ConfigureAwait(false), auth_stat.RPCSEC_GSS_CTXPROBLEM, "a reply verifier whose GSS_GetMIC fails");
                mechanism.FailVerifierMic = false;

                RequireSuccess(await client.CallAsync(1U, compound, HardeningGssTestClient.ServicePrivacy, cancellationToken).ConfigureAwait(false), "privacy after the failures");
            }
            finally
            {
                mechanism.FailBodyMic = false;
                mechanism.FailWrap = false;
                mechanism.FailVerifierMic = false;
            }
        }

        private static Task<HardeningGssReply> CallQuietlyAsync(HardeningGssTestClient client, byte[] compound, uint service, CancellationToken cancellationToken)
        {
            uint sequence = client.NextSequence++;
            return client.CallWithSequenceAsync(1U, compound, service, sequence, HardeningGssTestClient.NewXid(), HardeningGssTestClient.SilenceTimeout, cancellationToken);
        }
    }
}
