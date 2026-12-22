namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Net;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client.Sessions;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 client compliance cases: <see cref="OpenNfsV41ClientSession"/> and its mount facade run against the
    /// in-process OpenNFS server through <see cref="NfsV41RecordingProxy"/>, and each case checks both what the client
    /// sent (RFC 8881 Sections 2.10, 16.2, 18) and that it read the server's answer correctly.
    /// </summary>
    internal static class NfsV41ClientComplianceCases
    {
        private const uint DefinedExchangeFlags = 0x00000001U | 0x00000002U | 0x00000100U | 0x00010000U | 0x00020000U | 0x00040000U | 0x40000000U;
        private const uint ConfirmedR = 0x80000000U;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Case("Client.Establish", "RFC 8881 18.35.3, 18.36.3, 18.46.3, 2.10.6.1: the client sends EXCHANGE_ID alone with its owner, defined flags only and SP4_NONE, then CREATE_SESSION alone with the returned client ID and sequence ID, then starts every COMPOUND with SEQUENCE on the new session, a slot in the table, sequence IDs from 1 up by one per slot and sa_highest_slotid at least the slot", new[] { "COMPOUND", "EXCHANGE_ID", "CREATE_SESSION", "SEQUENCE" }, EstablishAsync),
                Case("Client.MountOperations", "RFC 8881 18.21, 18.13, 18.7, 18.16, 18.32, 18.22, 18.2, 18.23, 18.25: the mount facade sends PUTROOTFH and LOOKUP per component, GETATTR with the mask asked for, OPEN with valid share bits and CLAIM_NULL, WRITE and READ with the open stateid, CLOSE of that stateid, READDIR from cookie 0 resuming at the last cookie with the returned verifier, REMOVE; each reply is read correctly", new[] { "PUTROOTFH", "LOOKUP", "GETATTR", "OPEN", "WRITE", "READ", "CLOSE", "READDIR", "REMOVE" }, MountOperationsAsync),
                Case("Client.ReclaimComplete", "RFC 8881 18.51.3: a client with ReclaimCompleteOnEstablish sends RECLAIM_COMPLETE with rca_one_fs FALSE in its first SEQUENCE COMPOUND, before any OPEN; without it a compliant server refuses OPEN with NFS4ERR_GRACE; ReclaimCompleteAsync again accepts NFS4ERR_COMPLETE_ALREADY", new[] { "RECLAIM_COMPLETE" }, ReclaimCompleteAsync),
                Case("Client.Teardown", "RFC 8881 18.37.3, 18.50.3: disposing the session sends DESTROY_SESSION of its session and then DESTROY_CLIENTID of its client ID, after which the server knows neither", new[] { "DESTROY_SESSION", "DESTROY_CLIENTID" }, TeardownAsync),
                Case("Client.Reconnect", "RFC 8881 18.34.3, 2.10.11.2: after a reconnect the client sends BIND_CONN_TO_SESSION alone on the new connection for its session with CDFC4_FORE or CDFC4_FORE_OR_BOTH and no RDMA, then continues the slot sequence", new[] { "BIND_CONN_TO_SESSION" }, ReconnectAsync),
            };
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, string[] entries, Func<CancellationToken, Task> body)
        {
            return ComplianceCases.Client(ComplianceProtocol.NfsV41, caseId, displayName, entries, body);
        }

        private static OpenNfsV41ClientSessionOptions Options(int port, string owner, bool reclaimComplete)
        {
            OpenNfsV41ClientSessionOptions options = new OpenNfsV41ClientSessionOptions(
                new IPEndPoint(IPAddress.Loopback, port),
                new OpenNfsV41ClientOwner(new byte[] { 7, 7, 7, 7, 7, 7, 7, 7 }, Encoding.ASCII.GetBytes(owner)));
            options.RequestedSlots = 4;
            options.CallTimeout = TimeSpan.FromSeconds(15);
            options.ReclaimCompleteOnEstablish = reclaimComplete;
            return options;
        }

        private static void Expect(bool condition, string message)
        {
            Nfs41WireAssert.True(condition, message);
        }

        private static async Task EstablishAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using NfsV41RecordingProxy proxy = NfsV41RecordingProxy.Start(server.Port);
            await using (OpenNfsV41ClientSession session = await OpenNfsV41ClientSession.EstablishAsync(Options(proxy.Port, "establish-owner", false), cancellationToken).ConfigureAwait(false))
            {
                for (int index = 0; index < 6; index++)
                {
                    OpenNfsV41CompoundOutcome outcome = await session.SendCompoundAsync(new[] { Nfs41WireOps.PutRootFh() }, false, "probe", cancellationToken).ConfigureAwait(false);
                    Expect(outcome.Response.status == nfsstat4.NFS4_OK, "A SEQUENCE, PUTROOTFH COMPOUND succeeds.");
                }

                IReadOnlyList<NfsV41RecordedCall> calls = proxy.Calls();
                Expect(calls.Count >= 8, "EXCHANGE_ID, CREATE_SESSION and six COMPOUNDs were sent, saw " + calls.Count + ".");
                foreach (NfsV41RecordedCall call in calls)
                {
                    Expect(call.Procedure == 1U && call.Arguments is not null, "Every NFSv4 call is a decodable COMPOUND.");
                    Expect(call.Arguments!.minorversion == 1U, "minorversion is 1 (16.2.3).");
                }

                EXCHANGE_ID4args exchange = Single(calls[0], nfs_opnum4.OP_EXCHANGE_ID).opexchange_id!;
                Expect(exchange.eia_clientowner!.co_ownerid!.SequenceEqual(Encoding.ASCII.GetBytes("establish-owner")), "co_ownerid is the configured owner.");
                Expect(exchange.eia_clientowner.co_verifier!.Value!.SequenceEqual(new byte[] { 7, 7, 7, 7, 7, 7, 7, 7 }), "co_verifier is the configured verifier.");
                Expect((exchange.eia_flags & ~DefinedExchangeFlags) == 0U, "eia_flags carries only flags defined for the client (18.35.3); CONFIRMED_R is a reply flag.");
                Expect((exchange.eia_flags & ConfirmedR) == 0U, "The client does not send EXCHGID4_FLAG_CONFIRMED_R.");
                Expect(exchange.eia_state_protect?.spa_how == state_protect_how4.SP4_NONE, "The client asks for SP4_NONE over AUTH_SYS.");
                Expect(exchange.eia_client_impl_id is null || exchange.eia_client_impl_id.Length <= 1, "eia_client_impl_id holds at most one entry.");

                CREATE_SESSION4args create = Single(calls[1], nfs_opnum4.OP_CREATE_SESSION).opcreate_session!;
                Expect(create.csa_clientid!.Value == session.ClientId, "csa_clientid is the eir_clientid the server returned.");
                Expect(create.csa_fore_chan_attrs!.ca_headerpadsize!.Value == 0U || create.csa_fore_chan_attrs.ca_headerpadsize.Value < 4096U, "ca_headerpadsize is a sane value.");
                Expect(create.csa_fore_chan_attrs.ca_rdma_ird is null || create.csa_fore_chan_attrs.ca_rdma_ird.Length <= 1, "ca_rdma_ird holds at most one value (18.36.1).");
                Expect(create.csa_fore_chan_attrs.ca_maxrequests!.Value == 4U, "ca_maxrequests is the configured slot count.");
                Expect((create.csa_flags & ~0x7U) == 0U, "csa_flags carries only CREATE_SESSION4_FLAG_* bits.");

                Dictionary<uint, uint> lastSequence = new Dictionary<uint, uint>();
                for (int index = 2; index < calls.Count; index++)
                {
                    nfs_argop4[] operations = calls[index].Operations;
                    Expect(operations.Length > 0 && operations[0].argop == nfs_opnum4.OP_SEQUENCE, "Every COMPOUND after CREATE_SESSION starts with SEQUENCE (2.10.6.4).");
                    Expect(operations.Skip(1).All(op => op.argop != nfs_opnum4.OP_SEQUENCE), "SEQUENCE appears only first.");
                    SEQUENCE4args sequence = operations[0].opsequence!;
                    Expect(sequence.sa_sessionid!.Value!.SequenceEqual(session.SessionId.ToArray()), "sa_sessionid is the session CREATE_SESSION returned.");
                    uint slot = sequence.sa_slotid!.Value;
                    Expect(slot < session.NegotiatedSlotCount, "sa_slotid is within the negotiated table.");
                    Expect(sequence.sa_highest_slotid!.Value >= slot && sequence.sa_highest_slotid.Value < session.NegotiatedSlotCount, "sa_highest_slotid covers the slot and stays in the table (18.46.3).");
                    uint expected = lastSequence.TryGetValue(slot, out uint previous) ? previous + 1U : 1U;
                    Expect(sequence.sa_sequenceid!.Value == expected, "Slot " + slot + " must use sequence ID " + expected + ", sent " + sequence.sa_sequenceid.Value + " (2.10.6.1).");
                    lastSequence[slot] = sequence.sa_sequenceid.Value;
                }
            }
        }

        private static nfs_argop4 Single(NfsV41RecordedCall call, nfs_opnum4 operation)
        {
            Expect(call.Operations.Length == 1 && call.Operations[0].argop == operation, operation + " must be the only operation of its COMPOUND (18.35.3, 18.36.3: sessionless operations), saw " + string.Join(",", call.Operations.Select(op => op.argop)) + ".");
            return call.Operations[0];
        }

        private static async Task MountOperationsAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            System.IO.Directory.CreateDirectory(server.ExportPath("dir"));
            System.IO.File.WriteAllText(server.ExportPath("dir/existing.txt"), "existing");
            await using NfsV41RecordingProxy proxy = NfsV41RecordingProxy.Start(server.Port);
            await using OpenNfsV41ClientSession session = await OpenNfsV41ClientSession.EstablishAsync(Options(proxy.Port, "mount-owner", true), cancellationToken).ConfigureAwait(false);
            OpenNfsV41MountSession mount = session.CreateMountSession();
            bitmap4 mask = OpenNfsV41PathOperations.BuildAttributeMask(new ulong[] { 1UL, 4UL });

            OpenNfsV41CompoundResult attributes = await mount.Metadata.GetAttributesAsync("dir/existing.txt", mask, cancellationToken).ConfigureAwait(false);
            Expect(attributes.IsFullSuccess, "GETATTR of dir/existing.txt succeeds.");
            nfs_argop4[] sent = Last(proxy, nfs_opnum4.OP_GETATTR).Operations;
            Expect(sent.Select(op => op.argop).SequenceEqual(new nfs_opnum4?[] { nfs_opnum4.OP_SEQUENCE, nfs_opnum4.OP_PUTROOTFH, nfs_opnum4.OP_LOOKUP, nfs_opnum4.OP_LOOKUP, nfs_opnum4.OP_GETATTR }), "GETATTR of a path is SEQUENCE, PUTROOTFH, LOOKUP per component, GETATTR.");
            Expect(Encoding.UTF8.GetString(sent[2].oplookup!.objname!.Value!.Value!.Value!) == "dir" && Encoding.UTF8.GetString(sent[3].oplookup!.objname!.Value!.Value!.Value!) == "existing.txt", "LOOKUP carries each component in order.");
            Expect(sent[4].opgetattr!.attr_request!.Value!.SequenceEqual(mask.Value!), "GETATTR asks for exactly the mask given.");
            fattr4 returned = attributes.Outcome!.Response.resarray![4].opgetattr!.resok4!.obj_attributes!;
            Dictionary<uint, ulong> values = NfsV41ComplianceChecks.Decode(returned);
            Expect(values[1U] == (ulong)nfs_ftype4.NF4REG && values[4U] == 8UL, "The decoded reply is the file's type and size.");

            OpenNfsV41CompoundResult missing = await mount.Metadata.GetAttributesAsync("dir/absent.txt", mask, cancellationToken).ConfigureAwait(false);
            Expect(!missing.IsFullSuccess && missing.Outcome?.Response.status == nfsstat4.NFS4ERR_NOENT, "A LOOKUP failure surfaces as NFS4ERR_NOENT, not success.");

            OpenNfsV41CompoundResult opened = await mount.Files.CreateAndOpenAsync("dir/new.txt", session.ClientId, "file-owner", 0U, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, createmode4.GUARDED4, cancellationToken).ConfigureAwait(false);
            Expect(opened.IsFullSuccess, "OPEN create of dir/new.txt succeeds, status " + opened.Outcome?.Response.status + ".");
            OPEN4args open = Last(proxy, nfs_opnum4.OP_OPEN).Operations.Last().opopen!;
            Expect(open.share_access >= 1U && open.share_access <= 3U && open.share_deny <= 3U, "OPEN share_access and share_deny are valid values (18.16.3).");
            Expect(open.claim!.claim == open_claim_type4.CLAIM_NULL && Encoding.UTF8.GetString(open.claim.file!.Value!.Value!.Value!) == "new.txt", "OPEN uses CLAIM_NULL with the last component.");
            Expect(open.openhow!.opentype == opentype4.OPEN4_CREATE && open.openhow.how!.mode == createmode4.GUARDED4, "OPEN asks for the GUARDED4 create given.");
            Expect(Encoding.ASCII.GetString(open.owner!.Value!.owner!) == "file-owner", "OPEN carries the open-owner given.");
            stateid4 stateId = opened.Outcome!.Response.resarray!.Last().opopen!.resok4!.stateid!;

            byte[] data = Encoding.ASCII.GetBytes("client compliance data");
            OpenNfsV41CompoundResult written = await mount.Files.WriteAsync("dir/new.txt", stateId, 0UL, stable_how4.FILE_SYNC4, data, cancellationToken).ConfigureAwait(false);
            Expect(written.IsFullSuccess && written.Outcome!.Response.resarray!.Last().opwrite!.resok4!.count!.Value == (uint)data.Length, "WRITE succeeds for every byte.");
            WRITE4args write = Last(proxy, nfs_opnum4.OP_WRITE).Operations.Last().opwrite!;
            Expect(write.stateid!.other!.SequenceEqual(stateId.other!) && write.data!.SequenceEqual(data) && write.offset!.Value == 0UL && write.stable == stable_how4.FILE_SYNC4, "WRITE carries the open stateid, offset, stability and data given.");

            OpenNfsV41CompoundResult read = await mount.Files.ReadAsync("dir/new.txt", stateId, 0UL, 1000U, cancellationToken).ConfigureAwait(false);
            Expect(read.IsFullSuccess, "READ succeeds.");
            READ4resok readResult = read.Outcome!.Response.resarray!.Last().opread!.resok4!;
            Expect(readResult.data!.SequenceEqual(data) && readResult.eof, "READ returns the written data with eof.");
            READ4args readArguments = Last(proxy, nfs_opnum4.OP_READ).Operations.Last().opread!;
            Expect(readArguments.stateid!.other!.SequenceEqual(stateId.other!) && readArguments.count!.Value == 1000U, "READ carries the open stateid and count given.");

            OpenNfsV41CompoundResult closed = await mount.Files.CloseAsync("dir/new.txt", stateId, 0U, cancellationToken).ConfigureAwait(false);
            Expect(closed.IsFullSuccess, "CLOSE succeeds.");
            CLOSE4args close = Last(proxy, nfs_opnum4.OP_CLOSE).Operations.Last().opclose!;
            Expect(close.open_stateid!.other!.SequenceEqual(stateId.other!), "CLOSE carries the open stateid.");

            for (int index = 0; index < 30; index++)
            {
                System.IO.File.WriteAllText(server.ExportPath("dir/many-" + index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)), "m");
            }

            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            ulong cookie = 0UL;
            byte[] verifier = new byte[8];
            bool eof = false;
            int pages = 0;
            while (!eof && pages++ < 50)
            {
                OpenNfsV41CompoundResult page = await mount.Directories.ListAsync("dir", cookie, verifier, 512U, 1024U, mask, cancellationToken).ConfigureAwait(false);
                Expect(page.IsFullSuccess, "READDIR page succeeds.");
                READDIR4args sentDirectory = Last(proxy, nfs_opnum4.OP_READDIR).Operations.Last().opreaddir!;
                Expect(sentDirectory.cookie!.Value == cookie && sentDirectory.cookieverf!.Value!.SequenceEqual(verifier), "READDIR carries the cookie and verifier given (18.23.3).");
                READDIR4resok resok = page.Outcome!.Response.resarray!.Last().opreaddir!.resok4!;
                for (entry4? entry = resok.reply!.entries; entry is not null; entry = entry.nextentry)
                {
                    names.Add(NfsV41ComplianceChecks.Name(entry));
                    cookie = entry.cookie!.Value;
                }

                verifier = resok.cookieverf!.Value!;
                eof = resok.reply.eof;
            }

            Expect(eof && names.Count == 32, "Paging READDIR lists all 32 entries, saw " + names.Count + ".");

            OpenNfsV41CompoundResult removed = await mount.Directories.RemoveAsync("dir/new.txt", cancellationToken).ConfigureAwait(false);
            Expect(removed.IsFullSuccess, "REMOVE succeeds.");
            nfs_argop4[] remove = Last(proxy, nfs_opnum4.OP_REMOVE).Operations;
            Expect(remove.Last().argop == nfs_opnum4.OP_REMOVE && Encoding.UTF8.GetString(remove.Last().opremove!.target!.Value!.Value!.Value!) == "new.txt" && remove[remove.Length - 2].argop == nfs_opnum4.OP_LOOKUP, "REMOVE names the last component in its parent directory.");
            Expect(!System.IO.File.Exists(server.ExportPath("dir/new.txt")), "The file is gone on the server.");
        }

        private static NfsV41RecordedCall Last(NfsV41RecordingProxy proxy, nfs_opnum4 operation)
        {
            IReadOnlyList<NfsV41RecordedCall> calls = proxy.Calls();
            for (int index = calls.Count - 1; index >= 0; index--)
            {
                if (calls[index].Has(operation))
                {
                    return calls[index];
                }
            }

            throw new InvalidOperationException("The client sent no " + operation + ".");
        }

        private static async Task ReclaimCompleteAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using NfsV41RecordingProxy proxy = NfsV41RecordingProxy.Start(server.Port);

            await using (OpenNfsV41ClientSession without = await OpenNfsV41ClientSession.EstablishAsync(Options(proxy.Port, "no-reclaim", false), cancellationToken).ConfigureAwait(false))
            {
                OpenNfsV41CompoundResult refused = await without.CreateMountSession().Files.CreateAndOpenAsync("a.txt", without.ClientId, "o", 0U, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, createmode4.UNCHECKED4, cancellationToken).ConfigureAwait(false);
                Expect(refused.Outcome?.Response.status == nfsstat4.NFS4ERR_GRACE, "Without RECLAIM_COMPLETE the server refuses OPEN with NFS4ERR_GRACE (18.51.3), got " + refused.Outcome?.Response.status + ".");
                await without.ReclaimCompleteAsync(false, cancellationToken).ConfigureAwait(false);
                OpenNfsV41CompoundResult accepted = await without.CreateMountSession().Files.CreateAndOpenAsync("a.txt", without.ClientId, "o", 0U, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, createmode4.UNCHECKED4, cancellationToken).ConfigureAwait(false);
                Expect(accepted.IsFullSuccess, "After ReclaimCompleteAsync the OPEN succeeds, got " + accepted.Outcome?.Response.status + ".");
                await without.ReclaimCompleteAsync(false, cancellationToken).ConfigureAwait(false);
            }

            int before = proxy.Calls().Count;
            await using (OpenNfsV41ClientSession with = await OpenNfsV41ClientSession.EstablishAsync(Options(proxy.Port, "reclaim", true), cancellationToken).ConfigureAwait(false))
            {
                OpenNfsV41CompoundResult opened = await with.CreateMountSession().Files.CreateAndOpenAsync("b.txt", with.ClientId, "o", 0U, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, createmode4.UNCHECKED4, cancellationToken).ConfigureAwait(false);
                Expect(opened.IsFullSuccess, "With ReclaimCompleteOnEstablish the first OPEN succeeds, got " + opened.Outcome?.Response.status + ".");
                NfsV41RecordedCall[] calls = proxy.Calls().Skip(before).ToArray();
                Expect(calls.Length >= 4, "EXCHANGE_ID, CREATE_SESSION, RECLAIM_COMPLETE and OPEN were sent.");
                Expect(calls[2].Operations.Select(op => op.argop).SequenceEqual(new nfs_opnum4?[] { nfs_opnum4.OP_SEQUENCE, nfs_opnum4.OP_RECLAIM_COMPLETE }), "The first COMPOUND after CREATE_SESSION is SEQUENCE, RECLAIM_COMPLETE.");
                Expect(!calls[2].Operations[1].opreclaim_complete!.rca_one_fs, "rca_one_fs is FALSE: the client has nothing to reclaim on any file system.");
                Expect(calls[3].Has(nfs_opnum4.OP_OPEN), "OPEN comes after RECLAIM_COMPLETE.");
            }
        }

        private static async Task TeardownAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using NfsV41RecordingProxy proxy = NfsV41RecordingProxy.Start(server.Port);
            OpenNfsV41ClientSession session = await OpenNfsV41ClientSession.EstablishAsync(Options(proxy.Port, "teardown", false), cancellationToken).ConfigureAwait(false);
            byte[] sessionId = session.SessionId.ToArray();
            ulong clientId = session.ClientId;
            await session.DisposeAsync().ConfigureAwait(false);

            NfsV41RecordedCall[] calls = proxy.Calls().ToArray();
            int destroySession = Array.FindIndex(calls, call => call.Has(nfs_opnum4.OP_DESTROY_SESSION));
            int destroyClient = Array.FindIndex(calls, call => call.Has(nfs_opnum4.OP_DESTROY_CLIENTID));
            Expect(destroySession >= 0 && destroyClient > destroySession, "DESTROY_SESSION is sent, then DESTROY_CLIENTID (18.50.3: the client ID must have no sessions).");
            DESTROY_SESSION4args destroySessionArguments = calls[destroySession].Operations.Last().opdestroy_session!;
            Expect(destroySessionArguments.dsa_sessionid!.Value!.SequenceEqual(sessionId), "DESTROY_SESSION names the session.");
            Expect(calls[destroyClient].Operations.Last().opdestroy_clientid!.dca_clientid!.Value == clientId, "DESTROY_CLIENTID names the client ID.");
            Expect(calls[destroyClient].Operations.Length == 1 || calls[destroyClient].Operations[0].argop == nfs_opnum4.OP_SEQUENCE, "DESTROY_CLIENTID is alone or after SEQUENCE.");

            await using Nfs41WireTestClient raw = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await raw.SendAsync(new[] { Nfs41WireOps.Sequence(sessionId, 0, 1, false) }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_BADSESSION, "SEQUENCE on the destroyed session");
            Nfs41WireAssert.Final(await raw.SendAsync(new[] { Nfs41WireOps.CreateSession(clientId, 1, 0) }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_STALE_CLIENTID, "CREATE_SESSION for the destroyed client ID");
        }

        private static async Task ReconnectAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using NfsV41RecordingProxy proxy = NfsV41RecordingProxy.Start(server.Port);
            await using OpenNfsV41ClientSession session = await OpenNfsV41ClientSession.EstablishAsync(Options(proxy.Port, "reconnect", false), cancellationToken).ConfigureAwait(false);
            OpenNfsV41CompoundOutcome first = await session.SendCompoundAsync(new[] { Nfs41WireOps.PutRootFh() }, false, "before", cancellationToken).ConfigureAwait(false);
            Expect(first.Response.status == nfsstat4.NFS4_OK, "COMPOUND before the reconnect succeeds.");
            await session.ReconnectAsync(cancellationToken).ConfigureAwait(false);
            OpenNfsV41CompoundOutcome after = await session.SendCompoundAsync(new[] { Nfs41WireOps.PutRootFh() }, false, "after", cancellationToken).ConfigureAwait(false);
            Expect(after.Response.status == nfsstat4.NFS4_OK, "COMPOUND after the reconnect succeeds on the same session.");

            NfsV41RecordedCall[] second = proxy.Calls().Where(call => call.Connection == 1).ToArray();
            Expect(second.Length >= 2, "The client used a second connection.");
            BIND_CONN_TO_SESSION4args bind = Single(second[0], nfs_opnum4.OP_BIND_CONN_TO_SESSION).opbind_conn_to_session!;
            Expect(bind.bctsa_sessid!.Value!.SequenceEqual(session.SessionId.ToArray()), "BIND_CONN_TO_SESSION names the session.");
            Expect(bind.bctsa_dir == channel_dir_from_client4.CDFC4_FORE || bind.bctsa_dir == channel_dir_from_client4.CDFC4_FORE_OR_BOTH, "The client binds the fore channel.");
            Expect(!bind.bctsa_use_conn_in_rdma_mode, "No RDMA mode on TCP.");
            SEQUENCE4args before = proxy.Calls().Where(call => call.Connection == 0).Last(call => call.Has(nfs_opnum4.OP_SEQUENCE)).Operations[0].opsequence!;
            SEQUENCE4args next = second[1].Operations[0].opsequence!;
            Expect(next.sa_sessionid!.Value!.SequenceEqual(before.sa_sessionid!.Value!), "The session continues on the new connection.");
            Expect(next.sa_slotid!.Value != before.sa_slotid!.Value || next.sa_sequenceid!.Value == before.sa_sequenceid!.Value + 1U, "The slot sequence continues across the reconnect (2.10.6.1).");
        }
    }
}
