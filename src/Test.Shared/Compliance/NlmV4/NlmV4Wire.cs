namespace Test.Shared.Compliance
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// Builders and calls for the NLM v4 compliance cases (RFC 1813 6.1 and 6.2).
    /// </summary>
    internal static class NlmV4Wire
    {
        /// <summary>The caller_name the cases use.</summary>
        internal const string CallerName = "onfs-comp-v3-client";

        /// <summary>
        /// Connects to the NLM v4 listener of a server.
        /// </summary>
        /// <param name="server">Server.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The connection.</returns>
        internal static Task<V3ComplianceConnection> ConnectAsync(V3ComplianceServer server, CancellationToken cancellationToken)
        {
            return V3ComplianceConnection.ConnectAsync(server.NlmPort, (uint)NLM_PROG_Program.Program, (uint)NLM_PROG_Program.Version_NLM4_VERS, cancellationToken);
        }

        /// <summary>Builds a netobj.</summary>
        /// <param name="value">Bytes.</param>
        /// <returns>The netobj.</returns>
        internal static netobj Net(byte[] value)
        {
            return new netobj { Value = value };
        }

        /// <summary>Builds an nlm4_lock.</summary>
        /// <param name="fileHandle">File handle.</param>
        /// <param name="owner">Owner handle byte.</param>
        /// <param name="offset">Offset.</param>
        /// <param name="length">Length (0 means to end of file).</param>
        /// <returns>The lock.</returns>
        internal static nlm4_lock Lock(byte[] fileHandle, byte owner, ulong offset, ulong length)
        {
            return new nlm4_lock
            {
                caller_name = CallerName,
                fh = Net(fileHandle),
                oh = Net(new byte[] { owner, 0x4F, 0x48 }),
                svid = new int32 { Value = 1000 + owner },
                l_offset = new uint64 { Value = offset },
                l_len = new uint64 { Value = length },
            };
        }

        /// <summary>Calls LOCK (or NM_LOCK).</summary>
        /// <param name="nlm">Connection.</param>
        /// <param name="procedure">LOCK or NM_LOCK.</param>
        /// <param name="alock">Lock.</param>
        /// <param name="block">Whether to block.</param>
        /// <param name="exclusive">Whether exclusive.</param>
        /// <param name="reclaim">Whether a reclaim.</param>
        /// <param name="cookie">Cookie.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<nlm4_res> LockAsync(V3ComplianceConnection nlm, uint procedure, nlm4_lock alock, bool block, bool exclusive, bool reclaim, byte[] cookie, CancellationToken cancellationToken)
        {
            nlm4_lockargs arguments = new nlm4_lockargs { cookie = Net(cookie), block = block, exclusive = exclusive, alock = alock, reclaim = reclaim, state = new int32 { Value = 1 } };
            return nlm.CallAsync(procedure, arguments, static (v, w) => v.WriteTo(w), nlm4_res.ReadFrom, "NLM LOCK", cancellationToken);
        }

        /// <summary>Calls TEST.</summary>
        /// <param name="nlm">Connection.</param>
        /// <param name="alock">Lock.</param>
        /// <param name="exclusive">Whether exclusive.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<nlm4_testres> TestAsync(V3ComplianceConnection nlm, nlm4_lock alock, bool exclusive, CancellationToken cancellationToken)
        {
            nlm4_testargs arguments = new nlm4_testargs { cookie = Net(new byte[] { 7 }), exclusive = exclusive, alock = alock };
            return nlm.CallAsync((uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_TEST, arguments, static (v, w) => v.WriteTo(w), nlm4_testres.ReadFrom, "NLM TEST", cancellationToken);
        }

        /// <summary>Calls CANCEL.</summary>
        /// <param name="nlm">Connection.</param>
        /// <param name="alock">Lock.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<nlm4_res> CancelAsync(V3ComplianceConnection nlm, nlm4_lock alock, CancellationToken cancellationToken)
        {
            nlm4_cancargs arguments = new nlm4_cancargs { cookie = Net(new byte[] { 8 }), block = true, exclusive = true, alock = alock };
            return nlm.CallAsync((uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_CANCEL, arguments, static (v, w) => v.WriteTo(w), nlm4_res.ReadFrom, "NLM CANCEL", cancellationToken);
        }

        /// <summary>Calls UNLOCK.</summary>
        /// <param name="nlm">Connection.</param>
        /// <param name="alock">Lock.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<nlm4_res> UnlockAsync(V3ComplianceConnection nlm, nlm4_lock alock, CancellationToken cancellationToken)
        {
            nlm4_unlockargs arguments = new nlm4_unlockargs { cookie = Net(new byte[] { 9 }), alock = alock };
            return nlm.CallAsync((uint)NLM_PROG_Program.Procedure_NLM4_VERS_NLMPROC4_UNLOCK, arguments, static (v, w) => v.WriteTo(w), nlm4_res.ReadFrom, "NLM UNLOCK", cancellationToken);
        }

        /// <summary>Calls SHARE or UNSHARE.</summary>
        /// <param name="nlm">Connection.</param>
        /// <param name="procedure">SHARE or UNSHARE.</param>
        /// <param name="fileHandle">File handle.</param>
        /// <param name="owner">Owner handle byte.</param>
        /// <param name="mode">Deny mode.</param>
        /// <param name="access">Access mode.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The result.</returns>
        internal static Task<nlm4_shareres> ShareAsync(V3ComplianceConnection nlm, uint procedure, byte[] fileHandle, byte owner, fsh4_mode mode, fsh4_access access, CancellationToken cancellationToken)
        {
            nlm4_shareargs arguments = new nlm4_shareargs
            {
                cookie = Net(new byte[] { 5, owner }),
                share = new nlm4_share { caller_name = CallerName, fh = Net(fileHandle), oh = Net(new byte[] { owner }), mode = mode, access = access },
                reclaim = false,
            };
            return nlm.CallAsync(procedure, arguments, static (v, w) => v.WriteTo(w), nlm4_shareres.ReadFrom, "NLM SHARE", cancellationToken);
        }

        /// <summary>Checks an nlm4_stats.</summary>
        /// <param name="actual">Actual.</param>
        /// <param name="expected">Expected.</param>
        /// <param name="context">Situation.</param>
        internal static void Expect(nlm4_stats? actual, nlm4_stats expected, string context)
        {
            V3Expect.True(actual == expected, context + ": expected " + expected + ", got " + (actual?.ToString() ?? "no status") + ".");
        }

        /// <summary>Sends raw bytes to an NLM procedure.</summary>
        /// <param name="nlm">Connection.</param>
        /// <param name="procedure">Procedure.</param>
        /// <param name="payload">Payload.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The reply.</returns>
        internal static Task<RpcMessageEnvelope> RawAsync(V3ComplianceConnection nlm, uint procedure, byte[] payload, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(nlm);
            return nlm.CallAsync(procedure, payload, cancellationToken);
        }
    }
}
