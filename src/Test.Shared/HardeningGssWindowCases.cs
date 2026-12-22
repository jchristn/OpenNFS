namespace Test.Shared
{
    using System;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using Test.Shared.Infrastructure;
    using static Test.Shared.HardeningGssSupport;

    /// <summary>
    /// The sequence window and replay rules (RFC 2203 Sections 5.3.3.1 and 7.2), header checksum failures, unknown and
    /// pending contexts, and RPCSEC_GSS_DESTROY (Section 5.4).
    /// </summary>
    internal static class HardeningGssWindowCases
    {
        /// <summary>
        /// A replayed sequence number, with the same or a new XID, gets no reply on every listener and the connection keeps
        /// serving; numbers inside the window not yet seen are answered out of order.
        /// </summary>
        internal static async Task ReplayIsDiscardedOnEveryListenerAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            foreach (HardeningRpcTarget target in server.Targets)
            {
                await using HardeningGssTestClient client = await ConnectEstablishedAsync(target.Port, target.Program, target.Version, "replay", cancellationToken).ConfigureAwait(false);
                uint xid = HardeningGssTestClient.NewXid();
                RequireSuccess(await client.CallWithSequenceAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceIntegrity, 10U, xid, HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false), target.Name + " seq 10");
                RequireSilent(await client.CallWithSequenceAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceIntegrity, 10U, xid, HardeningGssTestClient.SilenceTimeout, cancellationToken).ConfigureAwait(false), target.Name + " seq 10 again with the same XID");
                RequireSilent(await client.CallWithSequenceAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, 10U, HardeningGssTestClient.NewXid(), HardeningGssTestClient.SilenceTimeout, cancellationToken).ConfigureAwait(false), target.Name + " seq 10 again with a new XID");
                RequireSuccess(await client.CallWithSequenceAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServicePrivacy, 8U, HardeningGssTestClient.NewXid(), HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false), target.Name + " seq 8 after 10 (inside the window, unseen)");
                RequireSuccess(await client.CallWithSequenceAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, 11U, HardeningGssTestClient.NewXid(), HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false), target.Name + " seq 11 after the discards");
            }
        }

        /// <summary>
        /// A sequence number below the window gets no reply; the lowest number still inside is answered. Checked for the
        /// default window of 128 and a configured window of 4.
        /// </summary>
        internal static async Task BelowWindowIsDiscardedAsync(CancellationToken cancellationToken)
        {
            await using (HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false))
            {
                await RequireWindowAsync(server.Application.NfsPort, 100003U, 3U, 128U, cancellationToken).ConfigureAwait(false);
            }

            await using (HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken, options: new RpcSecGssServerOptions { SequenceWindowSize = 4U }).ConfigureAwait(false))
            {
                await RequireWindowAsync(server.Application.Nfs42Port, 100003U, 4U, 4U, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// A header checksum that does not verify gets RPCSEC_GSS_CREDPROBLEM (RFC 2203 Section 5.3.3.3) and does not use up
        /// the sequence number; a DATA request without an RPCSEC_GSS verifier gets the same.
        /// </summary>
        internal static async Task BadHeaderChecksumGetsCredProblemAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using HardeningGssTestClient client = await ConnectEstablishedAsync(server.Application.Nfs40Port, 100003U, 4U, "mallory", cancellationToken).ConfigureAwait(false);
            uint xid = HardeningGssTestClient.NewXid();
            byte[] tampered = client.BuildDataCall(xid, 0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, 5U, HardeningGssTestClient.GssProcData, tamperHeaderChecksum: true, bodySequence: 5U);
            HardeningGssReply reply = client.CheckReply(await client.SendAsync(tampered, HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false), xid, 5U, HardeningGssTestClient.ServiceNone);
            RequireDenied(reply, auth_stat.RPCSEC_GSS_CREDPROBLEM, "a header checksum that does not verify");

            xid = HardeningGssTestClient.NewXid();
            byte[] noVerifier = client.EncodeCall(xid, 0U, HardeningGssTestClient.EncodeCredential(HardeningGssTestClient.GssProcData, 5U, HardeningGssTestClient.ServiceNone, client.Handle), null, Array.Empty<byte>());
            HardeningGssReply missing = client.CheckReply(await client.SendAsync(noVerifier, HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false), xid, 5U, HardeningGssTestClient.ServiceNone);
            RequireDenied(missing, auth_stat.RPCSEC_GSS_CREDPROBLEM, "a DATA request with the NULL verifier");

            RequireSuccess(await client.CallWithSequenceAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, 5U, HardeningGssTestClient.NewXid(), HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false), "seq 5 with a good checksum after the rejected ones");
        }

        /// <summary>
        /// DATA on a handle the server never issued or on a context still being created gets RPCSEC_GSS_CREDPROBLEM, and a
        /// sequence number past MAXSEQ gets RPCSEC_GSS_CTXPROBLEM (RFC 2203 Section 5.3.3.3).
        /// </summary>
        internal static async Task UnknownPendingAndExhaustedContextsAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using HardeningGssTestClient client = await HardeningGssTestClient.ConnectAsync(server.Application.NfsPort, 100003U, 3U, cancellationToken).ConfigureAwait(false);
            client.UseForeignContext(System.Text.Encoding.ASCII.GetBytes("never-issued"));
            RequireDenied(await client.CallAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, cancellationToken).ConfigureAwait(false), auth_stat.RPCSEC_GSS_CREDPROBLEM, "DATA on an unknown handle");

            HardeningGssInitReply pending = await client.InitAsync(HardeningGssTestClient.GssProcInit, Array.Empty<byte>(), System.Text.Encoding.UTF8.GetBytes(HardeningGssTestMechanism.TwoStepPrefix + "pending"), cancellationToken).ConfigureAwait(false);
            Require(pending.Major == HardeningGssTestClient.GssContinueNeeded, "Expected GSS_S_CONTINUE_NEEDED, got " + pending.Describe() + ".");
            client.UseForeignContext(pending.Handle);
            RequireDenied(await client.CallAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, cancellationToken).ConfigureAwait(false), auth_stat.RPCSEC_GSS_CREDPROBLEM, "DATA on a context still being created");

            await client.EstablishAsync("max", twoStep: false, cancellationToken).ConfigureAwait(false);
            uint xid = HardeningGssTestClient.NewXid();
            HardeningGssReply exhausted = await client.CallWithSequenceAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, 0x80000000U, xid, HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false);
            RequireDenied(exhausted, auth_stat.RPCSEC_GSS_CTXPROBLEM, "a sequence number past MAXSEQ");
        }

        /// <summary>
        /// RPCSEC_GSS_DESTROY gets an accepted reply with the checksum of its sequence number, removes the context from the
        /// server and the mechanism, and later DATA gets RPCSEC_GSS_CREDPROBLEM; DESTROY on another procedure gets
        /// AUTH_BADCRED and DESTROY with a bad checksum gets RPCSEC_GSS_CREDPROBLEM, both leaving the context in place.
        /// </summary>
        internal static async Task DestroyRemovesContextAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            foreach (HardeningRpcTarget target in server.Targets)
            {
                await using HardeningGssTestClient client = await ConnectEstablishedAsync(target.Port, target.Program, target.Version, "destroy", cancellationToken).ConfigureAwait(false);
                string handle = Convert.ToHexString(client.Handle);

                RequireDenied(await client.DestroyAsync(1U, cancellationToken).ConfigureAwait(false), auth_stat.AUTH_BADCRED, target.Name + " DESTROY on procedure 1");
                uint xid = HardeningGssTestClient.NewXid();
                byte[] tampered = client.BuildDataCall(xid, 0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, client.NextSequence, HardeningGssTestClient.GssProcDestroy, tamperHeaderChecksum: true, bodySequence: client.NextSequence);
                RequireDenied(client.CheckReply(await client.SendAsync(tampered, HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false), xid, client.NextSequence, HardeningGssTestClient.ServiceNone), auth_stat.RPCSEC_GSS_CREDPROBLEM, target.Name + " DESTROY with a bad checksum");
                RequireSuccess(await client.CallAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceIntegrity, cancellationToken).ConfigureAwait(false), target.Name + " DATA after the rejected DESTROYs");
                Require(!server.Mechanism!.DeletedHandles.Contains(handle), target.Name + ": a rejected DESTROY deleted the context.");

                HardeningGssReply destroyed = await client.DestroyAsync(0U, cancellationToken).ConfigureAwait(false);
                RequireSuccess(destroyed, target.Name + " DESTROY");
                Require(destroyed.Results.Length == 0, target.Name + ": DESTROY returned results.");
                Require(server.Mechanism.DeletedHandles.Contains(handle), target.Name + ": DESTROY did not delete the mechanism context.");
                RequireDenied(await client.CallAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, cancellationToken).ConfigureAwait(false), auth_stat.RPCSEC_GSS_CREDPROBLEM, target.Name + " DATA after DESTROY");
            }
        }

        /// <summary>
        /// With RpcSecGssServerOptions.MaximumContexts 2, a third context evicts the least recently used one, whose DATA then
        /// gets RPCSEC_GSS_CREDPROBLEM, and the mechanism is told to delete it.
        /// </summary>
        internal static async Task ContextLimitEvictsLeastRecentlyUsedAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken, options: new RpcSecGssServerOptions { MaximumContexts = 2 }).ConfigureAwait(false);
            int port = server.Application.NfsPort;
            await using HardeningGssTestClient first = await ConnectEstablishedAsync(port, 100003U, 3U, "first", cancellationToken).ConfigureAwait(false);
            await using HardeningGssTestClient second = await ConnectEstablishedAsync(port, 100003U, 3U, "second", cancellationToken).ConfigureAwait(false);
            RequireSuccess(await first.CallAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, cancellationToken).ConfigureAwait(false), "first context, used last");
            await using HardeningGssTestClient third = await ConnectEstablishedAsync(port, 100003U, 3U, "third", cancellationToken).ConfigureAwait(false);
            RequireSuccess(await first.CallAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, cancellationToken).ConfigureAwait(false), "first context after the third was created");
            RequireSuccess(await third.CallAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, cancellationToken).ConfigureAwait(false), "third context");
            RequireDenied(await second.CallAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, cancellationToken).ConfigureAwait(false), auth_stat.RPCSEC_GSS_CREDPROBLEM, "the evicted second context");
            string evicted = Convert.ToHexString(second.Handle);
            for (int attempt = 0; attempt < 50 && !server.Mechanism!.DeletedHandles.Contains(evicted); attempt++)
            {
                await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            }

            Require(server.Mechanism!.DeletedHandles.Contains(evicted), "The mechanism was not told to delete the evicted context.");
        }

        private static async Task RequireWindowAsync(int port, uint program, uint version, uint window, CancellationToken cancellationToken)
        {
            await using HardeningGssTestClient client = await ConnectEstablishedAsync(port, program, version, "window", cancellationToken).ConfigureAwait(false);
            Require(client.Window == window, "Expected seq_window " + window + ", got " + client.Window + ".");
            uint top = window + 300U;
            RequireSuccess(await client.CallWithSequenceAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, top, HardeningGssTestClient.NewXid(), HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false), "seq " + top);
            uint below = top - window;
            RequireSilent(await client.CallWithSequenceAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, below, HardeningGssTestClient.NewXid(), HardeningGssTestClient.SilenceTimeout, cancellationToken).ConfigureAwait(false), "seq " + below + " just below a window of " + window + " ending at " + top);
            RequireSilent(await client.CallWithSequenceAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, 1U, HardeningGssTestClient.NewXid(), HardeningGssTestClient.SilenceTimeout, cancellationToken).ConfigureAwait(false), "seq 1 far below the window");
            uint lowest = top - window + 1U;
            RequireSuccess(await client.CallWithSequenceAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, lowest, HardeningGssTestClient.NewXid(), HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false), "seq " + lowest + ", the lowest inside the window");
        }
    }
}
