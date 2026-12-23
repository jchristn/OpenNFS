namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Client-side ONC RPC (RFC 5531) cases: OpenNFS.Client against the in-process server and against a scripted peer
    /// that returns each reply status RFC 5531 Section 9 defines.
    /// </summary>
    internal static class OncRpcClientComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            ComplianceProtocol p = ComplianceProtocol.OncRpc;
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Client(p, "ClientPingsNfsMountAndNlmWithNullProcedure",
                    "OpenNFS.Client NULL pings of NFSv3, MOUNT and NLM on the in-process server succeed (RFC 5531 9, 12.1)",
                    new[] { "CALL_REPLY", "NULL_PROCEDURE" }, PingInProcessAsync),
                ComplianceCases.Client(p, "ClientSendsWellFormedCallHeaders",
                    "Calls from OpenNFS.Client carry rpcvers 2, the program, version and procedure, a decodable AUTH_SYS credential with the configured uid and gid (or AUTH_NONE), and an AUTH_NONE verifier (RFC 5531 9, 10.1, Appendix A)",
                    new[] { "CALL_REPLY", "AUTH_SYS", "AUTH_NONE" }, CallHeaderAsync),
                ComplianceCases.Client(p, "ClientReassemblesFragmentedReplies",
                    "OpenNFS.Client reassembles a reply sent in 4-byte fragments (RFC 5531 11)",
                    new[] { "RECORD_MARKING" }, FragmentedReplyAsync),
                ComplianceCases.Client(p, "ClientRejectsReplyWithAnotherXid",
                    "OpenNFS.Client does not complete a call with a reply whose xid is not the call's; it waits for the matching reply and times out (RFC 5531 9)",
                    new[] { "CALL_REPLY" }, WrongXidAsync),
                ComplianceCases.Client(p, "ClientSurfacesRpcMismatch",
                    "OpenNFS.Client reports MSG_DENIED RPC_MISMATCH with the supported range (RFC 5531 9)",
                    new[] { "RPC_MISMATCH" }, RpcMismatchAsync),
                ComplianceCases.Client(p, "ClientSurfacesProgUnavail",
                    "OpenNFS.Client reports PROG_UNAVAIL from the in-process MOUNT listener asked for NFS (RFC 5531 9)",
                    new[] { "PROG_UNAVAIL" }, ProgUnavailAsync),
                ComplianceCases.Client(p, "ClientSurfacesProgMismatchRange",
                    "OpenNFS.Client reports PROG_MISMATCH with versions 4 through 4 from the in-process NFSv4.0 listener asked for NFSv3 (RFC 5531 9)",
                    new[] { "PROG_MISMATCH" }, ProgMismatchAsync),
                ComplianceCases.Client(p, "ClientSurfacesProcUnavail",
                    "OpenNFS.Client reports PROC_UNAVAIL (RFC 5531 9)",
                    new[] { "PROC_UNAVAIL" }, ProcUnavailAsync),
                ComplianceCases.Client(p, "ClientSurfacesAuthError",
                    "OpenNFS.Client reports MSG_DENIED AUTH_ERROR with its auth_stat (RFC 5531 9)",
                    new[] { "AUTH_ERROR" }, AuthErrorAsync),
            };
        }

        private static async Task PingInProcessAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await PingAsync(server.Application.NfsPort, client => client.Administration.PingNfsV3Async(cancellationToken), cancellationToken).ConfigureAwait(false);
            await PingAsync(server.Application.MountPort, client => client.Administration.PingMountV3Async(cancellationToken), cancellationToken).ConfigureAwait(false);
            await PingAsync(server.Application.NlmPort, client => client.Administration.PingNlmV4Async(cancellationToken), cancellationToken).ConfigureAwait(false);
        }

        private static async Task PingAsync(int port, Func<OpenNfsClient, Task> ping, CancellationToken cancellationToken)
        {
            await using OpenNfsClient client = Build(port, authSys: true);
            await client.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ping(client).ConfigureAwait(false);
        }

        private static async Task CallHeaderAsync(CancellationToken cancellationToken)
        {
            await using RpcComplianceScriptedPeer peer = RpcComplianceScriptedPeer.Start(call => Encode(RpcMessageFactory.CreateAcceptedReply(call.Header.xid, accept_stat.SUCCESS)));
            await PingAsync(peer.Port, client => client.Administration.PingNfsV3Async(cancellationToken), cancellationToken).ConfigureAwait(false);
            await using (OpenNfsClient anonymous = Build(peer.Port, authSys: false))
            {
                await anonymous.OpenAsync(cancellationToken).ConfigureAwait(false);
                await anonymous.Administration.PingMountV3Async(cancellationToken).ConfigureAwait(false);
            }

            IReadOnlyList<RpcMessageEnvelope> calls = peer.Calls;
            if (calls.Count < 2)
            {
                throw new InvalidOperationException("The scripted peer saw " + calls.Count + " calls; expected two NULL pings.");
            }

            RequireHeader(calls[0], 100003, 3, "NFSv3 NULL");
            authsys_parms parameters = RpcAuthenticationCodec.ReadSystem(calls[0].Header.body!.cbody!.cred!);
            if (parameters.uid != 1234 || parameters.gid != 5678 || string.IsNullOrEmpty(parameters.machinename) || parameters.machinename!.Length > 255
                || parameters.gids is null || parameters.gids.Length > 16)
            {
                throw new InvalidOperationException("The AUTH_SYS credential did not carry uid 1234, gid 5678 and a machinename within 255 bytes and at most 16 gids.");
            }

            RequireHeader(calls[calls.Count - 1], 100005, 3, "MOUNT NULL");
            if (calls[calls.Count - 1].Header.body!.cbody!.cred!.flavor != auth_flavor.AUTH_NONE)
            {
                throw new InvalidOperationException("A client configured for AUTH_NONE sent flavor " + calls[calls.Count - 1].Header.body!.cbody!.cred!.flavor + ".");
            }
        }

        private static void RequireHeader(RpcMessageEnvelope call, uint program, uint version, string subject)
        {
            call_body body = call.Header.body!.cbody!;
            if (body.rpcvers != 2 || body.prog != program || body.vers != version || body.proc != 0)
            {
                throw new InvalidOperationException(subject + ": the call header was rpcvers " + body.rpcvers + " prog " + body.prog + " vers " + body.vers + " proc " + body.proc + ".");
            }

            if (body.verf?.flavor != auth_flavor.AUTH_NONE || (body.verf.body?.Length ?? 0) != 0)
            {
                throw new InvalidOperationException(subject + ": the call verifier was not an empty AUTH_NONE verifier.");
            }
        }

        private static async Task FragmentedReplyAsync(CancellationToken cancellationToken)
        {
            await using RpcComplianceScriptedPeer peer = RpcComplianceScriptedPeer.Start(
                call => Encode(RpcMessageFactory.CreateAcceptedReply(call.Header.xid, accept_stat.SUCCESS)),
                fragmentSize: 4);
            await PingAsync(peer.Port, client => client.Administration.PingNfsV3Async(cancellationToken), cancellationToken).ConfigureAwait(false);
        }

        private static async Task WrongXidAsync(CancellationToken cancellationToken)
        {
            await using RpcComplianceScriptedPeer peer = RpcComplianceScriptedPeer.Start(call => Encode(RpcMessageFactory.CreateAcceptedReply(call.Header.xid + 1, accept_stat.SUCCESS)));
            // The client either reports the mismatch or ignores the stray reply and times out; it never completes the call.
            await ExpectFailureAsync(peer.Port, "timeout", cancellationToken).ConfigureAwait(false);
        }

        private static async Task RpcMismatchAsync(CancellationToken cancellationToken)
        {
            await using RpcComplianceScriptedPeer peer = RpcComplianceScriptedPeer.Start(
                call => Encode(RpcMessageFactory.CreateRejectedReply(call.Header.xid, reject_stat.RPC_MISMATCH, mismatchLowVersion: 3, mismatchHighVersion: 4)));
            await ExpectFailureAsync(peer.Port, "RPC_MISMATCH", cancellationToken).ConfigureAwait(false);
        }

        private static async Task ProgUnavailAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await ExpectFailureAsync(server.Application.MountPort, "PROG_UNAVAIL", cancellationToken).ConfigureAwait(false);
        }

        private static async Task ProgMismatchAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken).ConfigureAwait(false);
            await ExpectFailureAsync(server.Application.Nfs40Port, "PROG_MISMATCH. Supported versions: 4 through 4", cancellationToken).ConfigureAwait(false);
        }

        private static async Task ProcUnavailAsync(CancellationToken cancellationToken)
        {
            await using RpcComplianceScriptedPeer peer = RpcComplianceScriptedPeer.Start(call => Encode(RpcMessageFactory.CreateAcceptedReply(call.Header.xid, accept_stat.PROC_UNAVAIL)));
            await ExpectFailureAsync(peer.Port, "PROC_UNAVAIL", cancellationToken).ConfigureAwait(false);
        }

        private static async Task AuthErrorAsync(CancellationToken cancellationToken)
        {
            await using RpcComplianceScriptedPeer peer = RpcComplianceScriptedPeer.Start(
                call => Encode(RpcMessageFactory.CreateRejectedReply(call.Header.xid, reject_stat.AUTH_ERROR, authenticationStatus: auth_stat.AUTH_TOOWEAK)));
            await ExpectFailureAsync(peer.Port, "AUTH_TOOWEAK", cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExpectFailureAsync(int port, string expectedText, CancellationToken cancellationToken)
        {
            await using OpenNfsClient client = Build(port, authSys: true);
            try
            {
                await client.OpenAsync(cancellationToken).ConfigureAwait(false);
                await client.Administration.PingNfsV3Async(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                string text = Describe(exception);
                if (!text.Contains(expectedText, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("OpenNFS.Client failed without reporting '" + expectedText + "': " + text, exception);
                }

                return;
            }

            throw new InvalidOperationException("OpenNFS.Client accepted a reply that should have reported '" + expectedText + "'.");
        }

        private static string Describe(Exception exception)
        {
            string text = string.Empty;
            for (Exception? current = exception; current is not null; current = current.InnerException)
            {
                text += current.GetType().Name + ": " + current.Message + " | ";
            }

            return text;
        }

        private static OpenNfsClient Build(int port, bool authSys)
        {
            OpenNfsClientBuilder builder = new OpenNfsClientBuilder()
                .WithPrimaryEndpoint("127.0.0.1", port)
                .WithResponseTimeout(TimeSpan.FromSeconds(3))
                .WithRetryPolicy(new OpenNfsRetryPolicy(maximumAttempts: 1));
            if (authSys)
            {
                builder.WithAuthSysCredentials("compliance-client", 1234, 5678, new uint[] { 5678, 27 });
            }
            else
            {
                builder.WithAuthenticationFlavor(OpenNfsAuthenticationFlavor.AuthNone);
            }

            return builder.Build();
        }

        private static byte[] Encode(RpcMessageEnvelope reply)
        {
            return RpcMessageCodec.Encode(reply);
        }
    }
}
