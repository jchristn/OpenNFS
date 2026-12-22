namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// RPC call-header rejections on every listener (RFC 5531 Sections 8.2 and 9, RFC 9289 Section 4.1).
    /// </summary>
    internal static class HardeningRpcHeaderCases
    {
        private static readonly TimeSpan _ReplyTimeout = TimeSpan.FromSeconds(10);

        internal static async Task BadRpcVersionGetsRpcMismatchAsync(CancellationToken cancellationToken)
        {
            await ForEachTargetAsync(
                async (target, socket) =>
                {
                    uint xid = 0x1000;
                    for (uint rpcVersion = 0; rpcVersion < 6; rpcVersion++)
                    {
                        if (rpcVersion == 2)
                        {
                            continue;
                        }

                        RpcMessageEnvelope? reply = await CallAsync(socket, HardeningRpcWire.Call(++xid, target.Program, target.Version, 0, rpcVersion: rpcVersion), cancellationToken).ConfigureAwait(false);
                        HardeningRpcWire.RequireDenied(reply, xid, reject_stat.RPC_MISMATCH, null, target + " rpcvers " + rpcVersion);
                        rejected_reply_mismatch_info? range = reply!.Header.body!.rbody!.rreply!.mismatch_info;
                        if (range is null || range.low != 2 || range.high != 2)
                        {
                            throw new InvalidOperationException(target + ": RPC_MISMATCH must report versions 2..2, got " + HardeningRpcWire.Describe(reply) + ".");
                        }
                    }

                    await RequireNullSucceedsAsync(target, socket, 0x1FFF, cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task UnknownProgramGetsProgUnavailAsync(CancellationToken cancellationToken)
        {
            await ForEachTargetAsync(
                async (target, socket) =>
                {
                    uint[] programs = { 0, 1, 99999999, 0xFFFFFFFF, target.Program + 1 };
                    for (int index = 0; index < programs.Length; index++)
                    {
                        uint xid = 0x2000 + (uint)index;
                        if (programs[index] == 100005 || programs[index] == 100003 || programs[index] == 100021 || programs[index] == 100024)
                        {
                            continue;
                        }

                        RpcMessageEnvelope? reply = await CallAsync(socket, HardeningRpcWire.Call(xid, programs[index], target.Version, 0), cancellationToken).ConfigureAwait(false);
                        HardeningRpcWire.RequireAccepted(reply, xid, accept_stat.PROG_UNAVAIL, target + " program " + programs[index]);
                    }

                    await RequireNullSucceedsAsync(target, socket, 0x2FFF, cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task UnsupportedVersionGetsProgMismatchAsync(CancellationToken cancellationToken)
        {
            await ForEachTargetAsync(
                async (target, socket) =>
                {
                    uint[] versions = { 0, 7, 99, 0xFFFFFFFF };
                    for (int index = 0; index < versions.Length; index++)
                    {
                        uint xid = 0x3000 + (uint)index;
                        RpcMessageEnvelope? reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, versions[index], 0), cancellationToken).ConfigureAwait(false);
                        HardeningRpcWire.RequireAccepted(reply, xid, accept_stat.PROG_MISMATCH, target + " version " + versions[index]);
                        accepted_reply_reply_data_mismatch_info? range = reply!.Header.body!.rbody!.areply!.reply_data!.mismatch_info;
                        if (range is null || range.low > range.high || target.Version < range.low || target.Version > range.high)
                        {
                            throw new InvalidOperationException(target + ": PROG_MISMATCH must carry a range holding version " + target.Version + ", got " + HardeningRpcWire.Describe(reply) + ".");
                        }
                    }

                    await RequireNullSucceedsAsync(target, socket, 0x3FFF, cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task UnknownProcedureGetsProcUnavailAsync(CancellationToken cancellationToken)
        {
            await ForEachTargetAsync(
                async (target, socket) =>
                {
                    uint[] procedures = { 999, 0x7FFFFFFF, 0xFFFFFFFF };
                    for (int index = 0; index < procedures.Length; index++)
                    {
                        uint xid = 0x4000 + (uint)index;
                        RpcMessageEnvelope? reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, target.Version, procedures[index]), cancellationToken).ConfigureAwait(false);
                        HardeningRpcWire.RequireAccepted(reply, xid, accept_stat.PROC_UNAVAIL, target + " procedure " + procedures[index]);
                    }

                    await RequireNullSucceedsAsync(target, socket, 0x4FFF, cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task OversizedOrTruncatedCredentialGetsAuthBadCredAsync(CancellationToken cancellationToken)
        {
            await ForEachTargetAsync(
                async (target, socket) =>
                {
                    // opaque_auth body<400> (RFC 5531 Section 8.2): 401 bytes and more are a bad credential.
                    uint xid = 0x5000;
                    byte[] oversized = new byte[404];
                    RpcMessageEnvelope? reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, target.Version, 0, credentialFlavor: HardeningRpcWire.AuthSys, credentialBody: oversized, credentialLengthOverride: 401), cancellationToken).ConfigureAwait(false);
                    HardeningRpcWire.RequireDenied(reply, xid, reject_stat.AUTH_ERROR, auth_stat.AUTH_BADCRED, target + " credential of 401 bytes");

                    xid++;
                    reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, target.Version, 0, credentialFlavor: HardeningRpcWire.AuthNone, credentialBody: new byte[4096], credentialLengthOverride: 4096), cancellationToken).ConfigureAwait(false);
                    HardeningRpcWire.RequireDenied(reply, xid, reject_stat.AUTH_ERROR, auth_stat.AUTH_BADCRED, target + " credential of 4096 bytes");

                    xid++;
                    reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, target.Version, 0, credentialFlavor: HardeningRpcWire.AuthSys, credentialBody: new byte[8], credentialLengthOverride: 200), cancellationToken).ConfigureAwait(false);
                    HardeningRpcWire.RequireDenied(reply, xid, reject_stat.AUTH_ERROR, auth_stat.AUTH_BADCRED, target + " credential longer than the record");

                    xid++;
                    reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, target.Version, 0, credentialFlavor: HardeningRpcWire.AuthSys, credentialBody: Array.Empty<byte>(), credentialLengthOverride: 0xFFFFFFFF), cancellationToken).ConfigureAwait(false);
                    HardeningRpcWire.RequireDenied(reply, xid, reject_stat.AUTH_ERROR, auth_stat.AUTH_BADCRED, target + " credential length 0xFFFFFFFF");

                    await RequireNullSucceedsAsync(target, socket, 0x5FFF, cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task OversizedVerifierGetsAuthBadVerfAsync(CancellationToken cancellationToken)
        {
            await ForEachTargetAsync(
                async (target, socket) =>
                {
                    uint xid = 0x6000;
                    RpcMessageEnvelope? reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, target.Version, 0, verifierBody: new byte[404], verifierLengthOverride: 401), cancellationToken).ConfigureAwait(false);
                    HardeningRpcWire.RequireDenied(reply, xid, reject_stat.AUTH_ERROR, auth_stat.AUTH_BADVERF, target + " verifier of 401 bytes");

                    xid++;
                    reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, target.Version, 0, verifierBody: Array.Empty<byte>(), verifierLengthOverride: 64), cancellationToken).ConfigureAwait(false);
                    HardeningRpcWire.RequireDenied(reply, xid, reject_stat.AUTH_ERROR, auth_stat.AUTH_BADVERF, target + " verifier longer than the record");

                    await RequireNullSucceedsAsync(target, socket, 0x6FFF, cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task MalformedAuthSysGetsAuthBadCredAsync(CancellationToken cancellationToken)
        {
            await ForEachTargetAsync(
                async (target, socket) =>
                {
                    // RFC 5531 Appendix A: machinename<255>, gids<16>. A body that breaks either, or that ends early, is a
                    // bad credential.
                    List<byte[]> bodies = new List<byte[]>
                    {
                        HardeningRpcWire.AuthSysBody(new string('m', 256), 0, 0, Array.Empty<uint>()),
                        HardeningRpcWire.AuthSysBody("host", 0, 0, new uint[17]),
                        new byte[] { 0, 0, 0, 1 },
                        Array.Empty<byte>(),
                    };
                    for (int index = 0; index < bodies.Count; index++)
                    {
                        uint xid = 0x7000 + (uint)index;
                        RpcMessageEnvelope? reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, target.Version, 0, credentialFlavor: HardeningRpcWire.AuthSys, credentialBody: bodies[index]), cancellationToken).ConfigureAwait(false);
                        HardeningRpcWire.RequireDenied(reply, xid, reject_stat.AUTH_ERROR, auth_stat.AUTH_BADCRED, target + " malformed AUTH_SYS body " + index);
                    }

                    await RequireNullSucceedsAsync(target, socket, 0x7FFF, cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task AuthTlsOutsideProbeGetsAuthBadCredAsync(CancellationToken cancellationToken)
        {
            await ForEachTargetAsync(
                async (target, socket) =>
                {
                    // RFC 9289 Section 4.1: AUTH_TLS is only for the NULL probe; on any other procedure it is AUTH_BADCRED.
                    uint xid = 0x8000;
                    RpcMessageEnvelope? reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, target.Version, 1, credentialFlavor: HardeningRpcWire.AuthTls), cancellationToken).ConfigureAwait(false);
                    HardeningRpcWire.RequireDenied(reply, xid, reject_stat.AUTH_ERROR, auth_stat.AUTH_BADCRED, target + " AUTH_TLS on procedure 1");

                    // A probe to a server without TLS is answered without the STARTTLS verifier, and the connection stays
                    // in cleartext.
                    xid++;
                    reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, target.Version, 0, credentialFlavor: HardeningRpcWire.AuthTls), cancellationToken).ConfigureAwait(false);
                    HardeningRpcWire.RequireAccepted(reply, xid, accept_stat.SUCCESS, target + " AUTH_TLS probe without TLS");
                    byte[]? verifier = reply!.Header.body!.rbody!.areply!.verf?.body;
                    if (verifier is not null && verifier.Length != 0)
                    {
                        throw new InvalidOperationException(target + ": a server without TLS must not answer the probe with a STARTTLS verifier.");
                    }

                    await RequireNullSucceedsAsync(target, socket, 0x8FFF, cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task<RpcMessageEnvelope?> CallAsync(HardeningRawSocket socket, byte[] call, CancellationToken cancellationToken)
        {
            if (!await socket.TryWriteAsync(HardeningRawSocket.Frame(call), cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The server closed the connection before the call was written.");
            }

            HardeningReadResult result = await socket.ReadReplyAsync(_ReplyTimeout, cancellationToken).ConfigureAwait(false);
            if (result.Outcome != HardeningReadOutcome.Reply)
            {
                throw new InvalidOperationException("Expected a reply but the connection was " + result.Outcome + ".");
            }

            return result.Reply;
        }

        internal static async Task RequireNullSucceedsAsync(HardeningRpcTarget target, HardeningRawSocket socket, uint xid, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope? reply = await CallAsync(socket, HardeningRpcWire.Call(xid, target.Program, target.Version, 0), cancellationToken).ConfigureAwait(false);
            HardeningRpcWire.RequireAccepted(reply, xid, accept_stat.SUCCESS, target + " NULL after the rejections");
        }

        private static async Task ForEachTargetAsync(Func<HardeningRpcTarget, HardeningRawSocket, Task> body, CancellationToken cancellationToken)
        {
            await using HardeningRpcServer server = await HardeningRpcServer.StartAsync(cancellationToken).ConfigureAwait(false);
            List<string> failures = new List<string>();
            foreach (HardeningRpcTarget target in server.Targets)
            {
                await using HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(target.Port, cancellationToken).ConfigureAwait(false);
                try
                {
                    await body(target, socket).ConfigureAwait(false);
                }
                catch (InvalidOperationException exception)
                {
                    failures.Add(target.Name + ": " + exception.Message);
                }
            }

            if (failures.Count != 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            }
        }
    }
}
