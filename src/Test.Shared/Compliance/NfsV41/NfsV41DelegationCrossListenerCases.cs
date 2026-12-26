namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using V40 = OpenNFS.Protocol.V40.Generated;

    /// <summary>
    /// One server with an NFSv4.0 and an NFSv4.1 listener: each listener keeps its own clients, so a client of one is
    /// another client to the other, and delegations must be recalled and refused across them (RFC 7530 10.4.4, RFC 8881
    /// 10.4.4 and 10.2).
    /// </summary>
    internal static class NfsV41DelegationCrossListenerCases
    {
        private const uint Read = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_READ;
        private const uint Both = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_BOTH;
        private const uint WantRead = (uint)Nfs41Constants.OPEN4_SHARE_ACCESS_WANT_READ_DELEG;
        private static readonly TimeSpan _Wait = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(ComplianceProtocol.NfsV41, "Deleg.CrossListenerRecallV40", "RFC 8881 10.4.4 and RFC 7530 10.4.4: an NFSv4.1 client's OPEN for write of a file an NFSv4.0 client of the same server holds a read delegation for is NFS4ERR_DELAY while the NFSv4.0 client gets CB_RECALL; after DELEGRETURN the OPEN succeeds", new[] { "OPEN" }, NfsV41RecallsNfsV40Async, new[] { "OPEN:NFS4ERR_DELAY" }),
                ComplianceCases.Server(ComplianceProtocol.NfsV41, "Deleg.CrossListenerRecallV41", "RFC 7530 10.4.4 and RFC 8881 10.4.4: an NFSv4.0 client's OPEN of a file an NFSv4.1 client of the same server holds a write delegation for is NFS4ERR_DELAY while the NFSv4.1 client gets CB_RECALL on its backchannel; after DELEGRETURN the OPEN succeeds", new[] { "CB_RECALL", "DELEGRETURN" }, NfsV40RecallsNfsV41Async, null),
                ComplianceCases.Server(ComplianceProtocol.NfsV41, "Deleg.CrossListenerRefusal", "RFC 8881 10.4 and 18.16.3: while an NFSv4.0 client of the same server has the file open for write, an NFSv4.1 OPEN that wants a read delegation gets OPEN_DELEGATE_NONE_EXT with WND4_CONTENTION", new[] { "OPEN" }, RefusalAsync, null),
            };
        }

        private static async Task NfsV41RecallsNfsV40Async(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationTwoListeners server = NfsV41DelegationTwoListeners.Start();
            using TestNfs40CallbackListener callbacks = new TestNfs40CallbackListener();
            await using Nfs40ComplianceClient holder = await server.V40ClientAsync("holder", callbacks.CreateCallback(), cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile opened = await holder.OpenAsync(string.Empty, "file.txt", "v40-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(opened.OpenResult.delegation?.delegation_type == V40.open_delegation_type4.OPEN_DELEGATE_READ, "The NFSv4.0 client holds a read delegation, got " + opened.OpenResult.delegation?.delegation_type + ".");

            Nfs41BackchannelTestClient other = await server.V41ClientAsync("other", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen delayed = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Both, 0U, Encoding.ASCII.GetBytes("v41-owner"), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(delayed.Status == nfsstat4.NFS4ERR_DELAY, "The NFSv4.1 OPEN for write is NFS4ERR_DELAY, got " + delayed.Status + ".");
            Nfs41WireAssert.True(await callbacks.WaitForRecallAsync(opened.Handle, _Wait, cancellationToken).ConfigureAwait(false) is not null, "The NFSv4.0 client gets CB_RECALL.");

            V40.stateid4 delegation = opened.OpenResult.delegation!.read!.stateid!;
            Nfs40Check.Ok(await holder.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.DelegReturn(delegation)).ConfigureAwait(false), "DELEGRETURN by the NFSv4.0 client");
            NfsV41DelegatedOpen after = await NfsV41DelegationFixture.OpenAsync(other, "file.txt", Both, 0U, Encoding.ASCII.GetBytes("v41-owner"), cancellationToken).ConfigureAwait(false);
            after.ExpectOk("The NFSv4.1 OPEN after DELEGRETURN");
        }

        private static async Task NfsV40RecallsNfsV41Async(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationTwoListeners server = NfsV41DelegationTwoListeners.Start();
            Nfs41BackchannelTestClient holder = await server.V41ClientAsync("holder", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen held = await NfsV41DelegationFixture.OpenAsync(holder, "file.txt", Both, 0U, Encoding.ASCII.GetBytes("v41-owner"), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(held.Type == open_delegation_type4.OPEN_DELEGATE_WRITE, "The NFSv4.1 client holds a write delegation, got " + held.Type + ".");

            using TestNfs40CallbackListener callbacks = new TestNfs40CallbackListener();
            await using Nfs40ComplianceClient other = await server.V40ClientAsync("other", callbacks.CreateCallback(), cancellationToken).ConfigureAwait(false);
            V40.COMPOUND4res delayed = await other.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(other.ClientId, "v40-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false);
            Nfs40Check.Fails(delayed, V40.nfs_opnum4.OP_OPEN, V40.nfsstat4.NFS4ERR_DELAY, "The NFSv4.0 OPEN of a file write-delegated through NFSv4.1");
            await holder.WaitForAsync(() => holder.CallsOf(nfs_cb_opnum4.OP_CB_RECALL).Count > 0, _Wait, "CB_RECALL on the NFSv4.1 backchannel", cancellationToken).ConfigureAwait(false);

            COMPOUND4res returned = await holder.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutFh(held.Handle), NfsV41DelegationFixture.DelegReturn(held.DelegationStateId!)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(returned, nfsstat4.NFS4_OK, "DELEGRETURN by the NFSv4.1 client");

            // RFC 7530 9.1.7: NFS4ERR_DELAY advanced the open-owner seqid.
            V40.COMPOUND4res opened = await other.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Open(other.ClientId, "v40-owner", 1U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, "file.txt", false)).ConfigureAwait(false);
            Nfs40Check.Ok(opened, "The NFSv4.0 OPEN after DELEGRETURN");
        }

        private static async Task RefusalAsync(CancellationToken cancellationToken)
        {
            await using NfsV41DelegationTwoListeners server = NfsV41DelegationTwoListeners.Start();
            await using Nfs40ComplianceClient writer = await server.V40ClientAsync("writer", Unreachable(), cancellationToken).ConfigureAwait(false);
            Nfs40OpenedFile opened = await writer.OpenAsync(string.Empty, "file.txt", "v40-writer", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(opened.OpenResult.delegation?.delegation_type == V40.open_delegation_type4.OPEN_DELEGATE_NONE, "The NFSv4.0 client without a callback path holds no delegation.");

            Nfs41BackchannelTestClient reader = await server.V41ClientAsync("reader", cancellationToken).ConfigureAwait(false);
            NfsV41DelegatedOpen wanted = await NfsV41DelegationFixture.OpenAsync(reader, "file.txt", Read | WantRead, 0U, Encoding.ASCII.GetBytes("v41-reader"), cancellationToken).ConfigureAwait(false);
            wanted.ExpectOk("The NFSv4.1 OPEN for read");
            Nfs41WireAssert.True(wanted.Type == open_delegation_type4.OPEN_DELEGATE_NONE_EXT && wanted.WhyNone == why_no_delegation4.WND4_CONTENTION, "No read delegation while the NFSv4.0 client has the file open for write: OPEN_DELEGATE_NONE_EXT with WND4_CONTENTION, got " + wanted.Type + "/" + wanted.WhyNone + ".");
        }

        private static V40.cb_client4 Unreachable()
        {
            TcpListener closed = new TcpListener(IPAddress.Loopback, 0);
            closed.Start();
            int port = ((IPEndPoint)closed.LocalEndpoint).Port;
            closed.Stop();
            return new V40.cb_client4 { cb_program = TestNfs40CallbackListener.Program, cb_location = new V40.clientaddr4 { r_netid = "tcp", r_addr = "127.0.0.1." + (port >> 8) + "." + (port & 0xFF) } };
        }
    }
}
