namespace Test.Shared
{
    using System;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.Security.RpcSecGss;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;
    using static Test.Shared.HardeningGssSupport;

    /// <summary>
    /// RPCSEC_GSS context creation (RFC 2203 Section 5.2) on every listener.
    /// </summary>
    internal static class HardeningGssCreationCases
    {
        /// <summary>
        /// One-round and two-round creation succeed on every listener, the completing reply carries the checksum of
        /// seq_window, and a NULLPROC DATA call on the new context is answered with the checksum of its sequence number.
        /// </summary>
        internal static async Task ContextCreationOnEveryListenerAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            foreach (HardeningRpcTarget target in server.Targets)
            {
                foreach (bool twoStep in new[] { false, true })
                {
                    await using HardeningGssTestClient client = await HardeningGssTestClient.ConnectAsync(target.Port, target.Program, target.Version, cancellationToken).ConfigureAwait(false);
                    await client.EstablishAsync("alice@" + target.Name, twoStep, cancellationToken).ConfigureAwait(false);
                    Require(client.Window == 128U, target.Name + ": expected the default seq_window 128, got " + client.Window + ".");
                    foreach (uint service in new[] { HardeningGssTestClient.ServiceNone, HardeningGssTestClient.ServiceIntegrity, HardeningGssTestClient.ServicePrivacy })
                    {
                        HardeningGssReply reply = await client.CallAsync(0U, Array.Empty<byte>(), service, cancellationToken).ConfigureAwait(false);
                        byte[] results = RequireSuccess(reply, target.Name + " NULL " + ServiceName(service) + (twoStep ? " (two rounds)" : " (one round)"));
                        Require(results.Length == 0, target.Name + ": NULL returned " + results.Length + " result bytes.");
                    }
                }
            }
        }

        /// <summary>
        /// A rejected token gets an accepted reply whose init_res has the major status, an empty handle and token, and the
        /// NULL verifier (RFC 2203 Section 5.2.3.1), and no context is kept.
        /// </summary>
        internal static async Task FailedCreationReturnsNullHandleAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using HardeningGssTestClient client = await HardeningGssTestClient.ConnectAsync(server.Application.NfsPort, 100003U, 3U, cancellationToken).ConfigureAwait(false);
            HardeningGssInitReply reply = await client.InitAsync(HardeningGssTestClient.GssProcInit, Array.Empty<byte>(), Encoding.UTF8.GetBytes("bad"), cancellationToken).ConfigureAwait(false);
            Require(
                reply.HasResult && reply.Major == (uint)RpcSecGssMajorStatus.DefectiveToken && reply.Handle.Length == 0 && reply.Token.Length == 0 && reply.VerifierFlavor == auth_flavor.AUTH_NONE,
                "RFC 2203 Section 5.2.3.1: a failed creation must return the major status with a NULL handle and token and the NULL verifier; got " + reply.Describe() + ".");

            HardeningGssInitReply first = await client.InitAsync(HardeningGssTestClient.GssProcInit, Array.Empty<byte>(), Encoding.UTF8.GetBytes(HardeningGssTestMechanism.TwoStepPrefix + "carol"), cancellationToken).ConfigureAwait(false);
            Require(first.Major == HardeningGssTestClient.GssContinueNeeded, "Expected GSS_S_CONTINUE_NEEDED, got " + first.Describe() + ".");
            HardeningGssInitReply failed = await client.InitAsync(HardeningGssTestClient.GssProcContinueInit, first.Handle, Encoding.UTF8.GetBytes("wrong"), cancellationToken).ConfigureAwait(false);
            Require(failed.HasResult && failed.Major == (uint)RpcSecGssMajorStatus.DefectiveToken && failed.Handle.Length == 0, "A failed CONTINUE_INIT must return a failure major status and a NULL handle; got " + failed.Describe() + ".");
            HardeningGssInitReply again = await client.InitAsync(HardeningGssTestClient.GssProcContinueInit, first.Handle, Encoding.UTF8.GetBytes(HardeningGssTestMechanism.ContinueToken), cancellationToken).ConfigureAwait(false);
            RequireDenied(again, auth_stat.AUTH_REJECTEDCRED, "CONTINUE_INIT on the handle of a failed creation");
        }

        /// <summary>
        /// Creation requests that break RFC 2203 Section 5.2: CONTINUE_INIT with an unknown handle (AUTH_REJECTEDCRED),
        /// CONTINUE_INIT without a handle, CONTINUE_INIT on an established context, INIT with a handle, INIT on a procedure other than NULLPROC, INIT with a
        /// non-NULL verifier (AUTH_BADCRED), an unsupported version (AUTH_REJECTEDCRED, Section 5.2.3.2) and an undecodable
        /// rpc_gss_init_arg (GARBAGE_ARGS).
        /// </summary>
        internal static async Task MalformedCreationIsRejectedAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await using HardeningGssTestClient client = await HardeningGssTestClient.ConnectAsync(server.Application.Nfs41Port, 100003U, 4U, cancellationToken).ConfigureAwait(false);
            byte[] token = Encoding.UTF8.GetBytes(HardeningGssTestMechanism.OneStepPrefix + "dave");

            HardeningGssInitReply unknown = await client.InitAsync(HardeningGssTestClient.GssProcContinueInit, Encoding.ASCII.GetBytes("no-such-handle"), token, cancellationToken).ConfigureAwait(false);
            RequireDenied(unknown, auth_stat.AUTH_REJECTEDCRED, "CONTINUE_INIT with a handle the server never issued");
            HardeningGssInitReply noHandle = await client.InitAsync(HardeningGssTestClient.GssProcContinueInit, Array.Empty<byte>(), token, cancellationToken).ConfigureAwait(false);
            RequireDenied(noHandle, auth_stat.AUTH_BADCRED, "RFC 2203 Section 5.2.2: CONTINUE_INIT without the handle the server returned");

            await client.EstablishAsync("dave", twoStep: false, cancellationToken).ConfigureAwait(false);
            HardeningGssInitReply established = await client.InitAsync(HardeningGssTestClient.GssProcContinueInit, client.Handle, token, cancellationToken).ConfigureAwait(false);
            RequireDenied(established, auth_stat.AUTH_BADCRED, "CONTINUE_INIT on an established context");
            HardeningGssInitReply initWithHandle = await client.InitAsync(HardeningGssTestClient.GssProcInit, client.Handle, token, cancellationToken).ConfigureAwait(false);
            RequireDenied(initWithHandle, auth_stat.AUTH_BADCRED, "INIT carrying a handle");

            XdrWriter arguments = new XdrWriter();
            arguments.WriteVariableOpaque(token);
            byte[] initCredential = HardeningGssTestClient.EncodeCredential(HardeningGssTestClient.GssProcInit, 0U, HardeningGssTestClient.ServiceNone, Array.Empty<byte>());

            uint xid = HardeningGssTestClient.NewXid();
            HardeningReadResult wrongProcedure = await client.SendAsync(client.EncodeCall(xid, 1U, initCredential, null, arguments.ToArray()), HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false);
            HardeningRpcWire.RequireDenied(wrongProcedure.Reply, xid, reject_stat.AUTH_ERROR, auth_stat.AUTH_BADCRED, "RFC 2203 Section 5.2.2: INIT on COMPOUND instead of NULLPROC");

            xid = HardeningGssTestClient.NewXid();
            HardeningReadResult wrongVerifier = await client.SendAsync(client.EncodeCall(xid, 0U, initCredential, new byte[] { 1, 2, 3, 4 }, arguments.ToArray()), HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false);
            HardeningRpcWire.RequireDenied(wrongVerifier.Reply, xid, reject_stat.AUTH_ERROR, auth_stat.AUTH_BADCRED, "RFC 2203 Section 5.2.2: INIT with an RPCSEC_GSS verifier instead of the NULL verifier");

            XdrWriter version2 = new XdrWriter();
            version2.WriteUInt32(2U);
            version2.WriteUInt32(HardeningGssTestClient.GssProcInit);
            version2.WriteUInt32(0U);
            version2.WriteUInt32(HardeningGssTestClient.ServiceNone);
            version2.WriteVariableOpaque(Array.Empty<byte>());
            xid = HardeningGssTestClient.NewXid();
            HardeningReadResult wrongVersion = await client.SendAsync(client.EncodeCall(xid, 0U, version2.ToArray(), null, arguments.ToArray()), HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false);
            HardeningRpcWire.RequireDenied(wrongVersion.Reply, xid, reject_stat.AUTH_ERROR, auth_stat.AUTH_REJECTEDCRED, "RFC 2203 Section 5.2.3.2: INIT with RPCSEC_GSS version 2");

            xid = HardeningGssTestClient.NewXid();
            HardeningReadResult garbage = await client.SendAsync(client.EncodeCall(xid, 0U, initCredential, null, new byte[] { 0, 0, 1, 0, 1 }), HardeningGssTestClient.ReplyTimeout, cancellationToken).ConfigureAwait(false);
            HardeningRpcWire.RequireAccepted(garbage.Reply, xid, accept_stat.GARBAGE_ARGS, "INIT whose rpc_gss_init_arg token runs past the record");

            HardeningGssReply stillWorks = await client.CallAsync(0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceIntegrity, cancellationToken).ConfigureAwait(false);
            RequireSuccess(stillWorks, "NULL on the established context after the rejected creation requests");
        }

        /// <summary>
        /// Without a mechanism every RPCSEC_GSS call gets AUTH_TOOWEAK on every listener, and MOUNT and SECINFO offer only
        /// AUTH_NONE and AUTH_SYS.
        /// </summary>
        internal static async Task WithoutMechanismGssIsRefusedAndNotAdvertisedAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken, withMechanism: false).ConfigureAwait(false);
            byte[] token = Encoding.UTF8.GetBytes(HardeningGssTestMechanism.OneStepPrefix + "erin");
            foreach (HardeningRpcTarget target in server.Targets)
            {
                await using HardeningGssTestClient client = await HardeningGssTestClient.ConnectAsync(target.Port, target.Program, target.Version, cancellationToken).ConfigureAwait(false);
                HardeningGssInitReply init = await client.InitAsync(HardeningGssTestClient.GssProcInit, Array.Empty<byte>(), token, cancellationToken).ConfigureAwait(false);
                RequireDenied(init, auth_stat.AUTH_TOOWEAK, target.Name + ": INIT without a mechanism");
                client.UseForeignContext(Encoding.ASCII.GetBytes("forged"));
                HardeningGssReply data = await client.CallAsync(target.Name == "nfs3" ? 1U : 0U, Array.Empty<byte>(), HardeningGssTestClient.ServiceNone, cancellationToken).ConfigureAwait(false);
                RequireDenied(data, auth_stat.AUTH_TOOWEAK, target.Name + ": DATA without a mechanism");
            }

            await using HardeningGssTestClient mount = await HardeningGssTestClient.ConnectAsync(server.Application.MountPort, 100005U, 3U, cancellationToken).ConfigureAwait(false);
            uint xid = HardeningGssTestClient.NewXid();
            HardeningReadResult mnt = await mount.CallAuthSysAsync(xid, HardeningGssNfs3Payloads.MountProcMnt, HardeningGssNfs3Payloads.Mount("/data"), cancellationToken).ConfigureAwait(false);
            HardeningRpcWire.RequireAccepted(mnt.Reply, xid, accept_stat.SUCCESS, "MNT /data with AUTH_SYS");
            HardeningGssNfs3Payloads.ReadMount(mnt.Reply!.ProcedurePayload.ToArray(), out System.Collections.Generic.IReadOnlyList<int> flavors);
            Require(string.Join(",", flavors) == "0,1", "Without a mechanism MNT must offer AUTH_NONE and AUTH_SYS only; got " + string.Join(",", flavors) + ".");

            await using HardeningGssTestClient nfs40 = await HardeningGssTestClient.ConnectAsync(server.Application.Nfs40Port, 100003U, 4U, cancellationToken).ConfigureAwait(false);
            xid = HardeningGssTestClient.NewXid();
            HardeningReadResult secinfo = await nfs40.CallAuthNoneAsync(xid, HardeningGssNfs40Payloads.CompoundProcedure, HardeningGssNfs40Payloads.SecurityInfo("hello.txt"), cancellationToken).ConfigureAwait(false);
            HardeningRpcWire.RequireAccepted(secinfo.Reply, xid, accept_stat.SUCCESS, "NFSv4.0 SECINFO with AUTH_NONE");
            string described = HardeningGssNfs40Payloads.Describe(HardeningGssNfs40Payloads.ReadSecurityInfo(secinfo.Reply!.ProcedurePayload.ToArray()));
            Require(!described.Contains('6'), "Without a mechanism SECINFO must not offer RPCSEC_GSS; got " + described + ".");
        }

        /// <summary>
        /// RpcSecGssServerOptions defaults and ranges, and the window the server reports in seq_window.
        /// </summary>
        internal static async Task OptionsDefaultsRangesAndWindowAsync(CancellationToken cancellationToken)
        {
            OpenNFS.Rpc.Security.RpcSecGss.RpcSecGssServerOptions defaults = new OpenNFS.Rpc.Security.RpcSecGss.RpcSecGssServerOptions();
            Require(defaults.SequenceWindowSize == 128 && defaults.MaximumContexts == 4096, "Expected defaults 128 and 4096, got " + defaults.SequenceWindowSize + " and " + defaults.MaximumContexts + ".");
            foreach (uint bad in new[] { 0U, 65537U, uint.MaxValue })
            {
                RequireThrows(() => defaults.SequenceWindowSize = bad, "SequenceWindowSize = " + bad);
            }

            foreach (int bad in new[] { 0, -1, 1048577 })
            {
                RequireThrows(() => defaults.MaximumContexts = bad, "MaximumContexts = " + bad);
            }

            RequireThrows(() => _ = new OpenNFS.Rpc.Security.RpcSecGss.RpcSecGssInMemoryContextStore(0), "RpcSecGssInMemoryContextStore(0)");
            defaults.SequenceWindowSize = 1U;
            defaults.SequenceWindowSize = 65536U;
            defaults.MaximumContexts = 1;
            defaults.MaximumContexts = 1048576;

            OpenNFS.Rpc.Security.RpcSecGss.RpcSecGssServerOptions options = new OpenNFS.Rpc.Security.RpcSecGss.RpcSecGssServerOptions { SequenceWindowSize = 4U };
            await using HardeningGssServer server = await HardeningGssServer.StartAsync(cancellationToken, options: options).ConfigureAwait(false);
            await using HardeningGssTestClient client = await HardeningGssTestClient.ConnectAsync(server.Application.Nfs40Port, 100003U, 4U, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("frank", twoStep: false, cancellationToken).ConfigureAwait(false);
            Require(client.Window == 4U, "Expected seq_window 4 from RpcSecGssServerOptions.SequenceWindowSize, got " + client.Window + ".");
        }

        private static void RequireThrows(Action action, string context)
        {
            try
            {
                action();
            }
            catch (ArgumentOutOfRangeException)
            {
                return;
            }

            throw new InvalidOperationException(context + " should throw ArgumentOutOfRangeException.");
        }
    }
}
