namespace Test.Shared
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Wire cases for the server-owned NFSv4.1 host: COMPOUND rules, EXCHANGE_ID, CREATE_SESSION, SEQUENCE and the
    /// slot reply cache, session and client ID teardown, RECLAIM_COMPLETE and grace, leases, and the operations
    /// RFC 8881 Section 17 marks as not supported in minor version 1.
    /// </summary>
    internal static class NfsV41ServerSessionCases
    {
        private const uint ExchangeIdUseNonPnfs = 0x00010000;
        private const uint ExchangeIdUsePnfsMds = 0x00020000;
        private const uint ExchangeIdUsePnfsDs = 0x00040000;
        private const uint ExchangeIdConfirmedResult = 0x80000000;
        private const uint ExchangeIdUpdateConfirmed = 0x40000000;
        private const uint SequenceRestartReclaimNeeded = 0x00000100;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new TestCaseDescriptor[]
            {
                Create("Nfs41ServerMinorVersionMismatch", "RFC 8881 16.2.3: an unsupported minor version returns NFS4ERR_MINOR_VERS_MISMATCH with no results", MinorVersionMismatchAsync),
                Create("Nfs41ServerEmptyCompoundIsOk", "RFC 8881 16.2.3: a COMPOUND with no operations returns NFS4_OK", EmptyCompoundAsync),
                Create("Nfs41ServerOperationOutsideSessionIsOpNotInSession", "RFC 8881 2.10.6.4: a non-session operation not preceded by SEQUENCE returns NFS4ERR_OP_NOT_IN_SESSION", OpNotInSessionAsync),
                Create("Nfs41ServerSessionlessOperationMustBeOnlyOp", "RFC 8881 18.35.3: EXCHANGE_ID followed by another operation without SEQUENCE returns NFS4ERR_NOT_ONLY_OP", NotOnlyOpAsync),
                Create("Nfs41ServerIllegalOpcodeIsOpIllegal", "RFC 8881 15.2 and 18.52: an undefined opcode yields an OP_ILLEGAL result with NFS4ERR_OP_ILLEGAL", IllegalOpcodeAsync),
                Create("Nfs41ServerExchangeIdFlags", "RFC 8881 18.35.3: EXCHANGE_ID reports USE_NON_PNFS without pNFS roles and CONFIRMED_R once the client ID is confirmed", ExchangeIdFlagsAsync),
                Create("Nfs41ServerExchangeIdUndefinedFlagIsInval", "RFC 8881 18.35.3: an undefined EXCHANGE_ID flag returns NFS4ERR_INVAL", ExchangeIdUndefinedFlagAsync),
                Create("Nfs41ServerExchangeIdUpdateUnknownOwnerIsNoent", "RFC 8881 18.35.4 case 7: UPD_CONFIRMED_REC_A for an unknown owner returns NFS4ERR_NOENT", ExchangeIdUpdateUnknownAsync),
                Create("Nfs41ServerExchangeIdNewVerifierReplacesClient", "RFC 8881 18.35.4 case 5: a confirmed owner with a new verifier gets a new client ID and the old one stops working", ExchangeIdRebootAsync),
                Create("Nfs41ServerCreateSessionStaleClientId", "RFC 8881 18.36.3: CREATE_SESSION for an unknown client ID returns NFS4ERR_STALE_CLIENTID", CreateSessionStaleAsync),
                Create("Nfs41ServerCreateSessionReplayReturnsSameSession", "RFC 8881 18.36.4: replaying CREATE_SESSION with the previous csa_sequence returns the cached session", CreateSessionReplayAsync),
                Create("Nfs41ServerCreateSessionMisorderedSequence", "RFC 8881 18.36.4: a csa_sequence that is neither the next nor the previous value returns NFS4ERR_SEQ_MISORDERED", CreateSessionMisorderedAsync),
                Create("Nfs41ServerSequenceBadSession", "RFC 8881 18.46.3: SEQUENCE with an unknown session returns NFS4ERR_BADSESSION", SequenceBadSessionAsync),
                Create("Nfs41ServerSequenceBadSlot", "RFC 8881 18.46.3: SEQUENCE with a slot beyond the table returns NFS4ERR_BADSLOT", SequenceBadSlotAsync),
                Create("Nfs41ServerSequenceMisordered", "RFC 8881 2.10.6.1: a sequence id more than one past the slot's returns NFS4ERR_SEQ_MISORDERED", SequenceMisorderedAsync),
                Create("Nfs41ServerSequenceReplayReturnsCachedBytes", "RFC 8881 2.10.6.1.3: a retry of a cached request returns the original reply byte for byte without re-executing", SequenceReplayCachedAsync),
                Create("Nfs41ServerSequenceReplayUncached", "RFC 8881 2.10.6.1.3: a retry of a request sent with sa_cachethis false returns NFS4ERR_RETRY_UNCACHED_REP", SequenceReplayUncachedAsync),
                Create("Nfs41ServerSequenceNotFirstIsSequencePos", "RFC 8881 18.46.3: SEQUENCE anywhere but first returns NFS4ERR_SEQUENCE_POS", SequencePosAsync),
                Create("Nfs41ServerTooManyOperations", "RFC 8881 18.46.3: a COMPOUND longer than ca_maxoperations returns NFS4ERR_TOO_MANY_OPS", TooManyOpsAsync),
                Create("Nfs41ServerSequenceStatusFlagsClear", "RFC 8881 18.46.3: an ordinary session without a backchannel request reports no SEQUENCE status flags", SequenceFlagsAsync),
                Create("Nfs41ServerDestroySessionMustBeLast", "RFC 8881 18.37.3: DESTROY_SESSION of the SEQUENCE session must be the last operation", DestroySessionLastAsync),
                Create("Nfs41ServerDestroySessionThenBadSession", "RFC 8881 18.37: after DESTROY_SESSION the session id returns NFS4ERR_BADSESSION", DestroySessionAsync),
                Create("Nfs41ServerDestroyClientIdBusyThenStale", "RFC 8881 18.50.3: DESTROY_CLIENTID with sessions is NFS4ERR_CLIENTID_BUSY; once they are gone it succeeds and the client ID is stale", DestroyClientIdAsync),
                Create("Nfs41ServerBindConnectionToSession", "RFC 8881 18.34: BIND_CONN_TO_SESSION binds a second connection, and must be the only operation", BindConnectionAsync),
                Create("Nfs41ServerSecinfoNoName", "RFC 8881 18.45: SECINFO_NO_NAME lists AUTH_SYS, consumes the current filehandle, and PARENT of the root is NFS4ERR_NOENT", SecinfoNoNameAsync),
                Create("Nfs41ServerMinorVersionZeroOperationsNotSupported", "RFC 8881 Section 17: SETCLIENTID, SETCLIENTID_CONFIRM, OPEN_CONFIRM, RENEW and RELEASE_LOCKOWNER return NFS4ERR_NOTSUPP", RemovedOperationsAsync),
                Create("Nfs41ServerOptionalOperationsNotSupported", "RFC 8881 Section 17: unimplemented OPTIONAL operations (DELEGPURGE, OPENATTR, WANT_DELEGATION) return NFS4ERR_NOTSUPP", OptionalOperationsAsync),
                Create("Nfs41ServerOpenBeforeReclaimCompleteIsGrace", "RFC 8881 18.51.3: a non-reclaim OPEN before RECLAIM_COMPLETE returns NFS4ERR_GRACE", OpenBeforeReclaimCompleteAsync),
                Create("Nfs41ServerReclaimCompleteTwiceIsCompleteAlready", "RFC 8881 18.51.3: a second global RECLAIM_COMPLETE returns NFS4ERR_COMPLETE_ALREADY and a later CLAIM_PREVIOUS is NFS4ERR_NO_GRACE", ReclaimCompleteTwiceAsync),
                Create("Nfs41ServerReclaimAfterRestart", "RFC 8881 8.4.2: after a restart the client reclaims its open with CLAIM_PREVIOUS during grace while new opens get NFS4ERR_GRACE", ReclaimAfterRestartAsync),
                Create("Nfs41ServerLeaseExpiryRemovesClient", "RFC 8881 8.3: a client that does not renew within the lease loses its sessions and state", LeaseExpiryAsync),
                Create("Nfs41ServerUnconfirmedClientExpires", "RFC 8881 18.35.4: an unconfirmed client ID not confirmed within a lease period is removed, so CREATE_SESSION gets NFS4ERR_STALE_CLIENTID even before the periodic sweep", UnconfirmedClientExpiresAsync),
                Create("Nfs41ServerSequenceRenewsLease", "RFC 8881 8.3: each SEQUENCE renews the lease", SequenceRenewsLeaseAsync),
            };
        }

        private static TestCaseDescriptor Create(string caseId, string displayName, Func<CancellationToken, Task> body)
        {
            return new TestCaseDescriptor(
                suiteId: NfsV41ServerSuites.SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: body);
        }

        private static async Task MinorVersionMismatchAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(new[] { Nfs41WireOps.PutRootFh() }, 7, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Compound(result, nfsstat4.NFS4ERR_MINOR_VERS_MISMATCH, "minor version 7");
            Nfs41WireAssert.ResultCount(result, 0, "minor version 7");
        }

        private static async Task EmptyCompoundAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(Array.Empty<nfs_argop4>(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Compound(result, nfsstat4.NFS4_OK, "empty COMPOUND");
            Nfs41WireAssert.ResultCount(result, 0, "empty COMPOUND");
        }

        private static async Task OpNotInSessionAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(new[] { Nfs41WireOps.PutRootFh(), Nfs41WireOps.GetFh() }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_OP_NOT_IN_SESSION, "PUTROOTFH without SEQUENCE");
            Nfs41WireAssert.ResultCount(result, 1, "PUTROOTFH without SEQUENCE");
        }

        private static async Task NotOnlyOpAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(
                new[] { Nfs41WireOps.ExchangeId(Encoding.UTF8.GetBytes("not-only-op"), new byte[8], 0), Nfs41WireOps.PutRootFh() },
                cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Compound(result, nfsstat4.NFS4ERR_NOT_ONLY_OP, "EXCHANGE_ID plus PUTROOTFH");
        }

        private static async Task IllegalOpcodeAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("illegal-opcode", cancellationToken).ConfigureAwait(false);

            COMPOUND4args arguments = new COMPOUND4args
            {
                tag = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes("wire") } },
                minorversion = 1,
                argarray = new[] { client.NextSequence(0, false) },
            };
            XdrWriter writer = new XdrWriter();
            arguments.WriteTo(writer);
            byte[] encoded = writer.ToArray();
            byte[] payload = new byte[encoded.Length + 4];
            encoded.CopyTo(payload, 0);
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(12, 4), 2);
            BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(encoded.Length, 4), 9999);

            COMPOUND4res result = Nfs41WireTestClient.Decode(await client.SendRawCompoundAsync(payload, cancellationToken).ConfigureAwait(false));
            Nfs41WireAssert.Status(result, 0, nfsstat4.NFS4_OK, "SEQUENCE before the illegal opcode");
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_OP_ILLEGAL, "opcode 9999");
            Nfs41WireAssert.True(result.resarray![1].resop == nfs_opnum4.OP_ILLEGAL, "The illegal opcode must be answered with an OP_ILLEGAL result.");
        }

        private static async Task ExchangeIdFlagsAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            byte[] owner = Encoding.UTF8.GetBytes("exchange-flags");
            byte[] verifier = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
            EXCHANGE_ID4resok first = await client.ExchangeIdAsync(owner, verifier, 0, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True((first.eir_flags & ExchangeIdUseNonPnfs) != 0, "EXCHANGE_ID must report EXCHGID4_FLAG_USE_NON_PNFS.");
            Nfs41WireAssert.True((first.eir_flags & (ExchangeIdUsePnfsMds | ExchangeIdUsePnfsDs)) == 0, "EXCHANGE_ID must not claim a pNFS role.");
            Nfs41WireAssert.True((first.eir_flags & ExchangeIdConfirmedResult) == 0, "An unconfirmed client ID must not report CONFIRMED_R.");
            Nfs41WireAssert.True(first.eir_server_impl_id is not null && first.eir_server_impl_id.Length == 1, "The server must report one implementation id.");

            await client.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
            ulong clientId = client.ClientId;
            EXCHANGE_ID4resok second = await client.ExchangeIdAsync(owner, verifier, 0, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(second.eir_clientid!.Value == clientId, "The same owner and verifier must keep the confirmed client ID (18.35.4 case 2).");
            Nfs41WireAssert.True((second.eir_flags & ExchangeIdConfirmedResult) != 0, "A confirmed client ID must report CONFIRMED_R.");
        }

        private static async Task ExchangeIdUndefinedFlagAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(
                new[] { Nfs41WireOps.ExchangeId(Encoding.UTF8.GetBytes("undefined-flag"), new byte[8], 0x00000010) },
                cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_INVAL, "EXCHANGE_ID with flag 0x10");
        }

        private static async Task ExchangeIdUpdateUnknownAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(
                new[] { Nfs41WireOps.ExchangeId(Encoding.UTF8.GetBytes("update-unknown"), new byte[8], ExchangeIdUpdateConfirmed) },
                cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_NOENT, "EXCHANGE_ID update of an unknown owner");
        }

        private static async Task ExchangeIdRebootAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            byte[] owner = Encoding.UTF8.GetBytes("client-reboot");
            await client.ExchangeIdAsync(owner, new byte[] { 1, 1, 1, 1, 1, 1, 1, 1 }, 0, cancellationToken).ConfigureAwait(false);
            await client.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
            ulong oldClientId = client.ClientId;
            byte[] oldSession = client.SessionId;

            EXCHANGE_ID4resok rebooted = await client.ExchangeIdAsync(owner, new byte[] { 2, 2, 2, 2, 2, 2, 2, 2 }, 0, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(rebooted.eir_clientid!.Value != oldClientId, "A new verifier must produce a new client ID.");
            await client.CreateSessionAsync(cancellationToken).ConfigureAwait(false);

            COMPOUND4res stale = await client.SendAsync(new[] { Nfs41WireOps.Sequence(oldSession, 0, 1, false) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(stale, nfsstat4.NFS4ERR_BADSESSION, "SEQUENCE on the replaced client's session");
        }

        private static async Task CreateSessionStaleAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(new[] { Nfs41WireOps.CreateSession(0x1234567890ABCDEFUL, 1, 0) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_STALE_CLIENTID, "CREATE_SESSION with an unknown client ID");
        }

        private static async Task CreateSessionReplayAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.ExchangeIdAsync(Encoding.UTF8.GetBytes("create-session-replay"), new byte[8], 0, cancellationToken).ConfigureAwait(false);
            uint sequence = client.CreateSessionSequence;
            CREATE_SESSION4resok first = await client.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res replay = await client.SendAsync(new[] { Nfs41WireOps.CreateSession(client.ClientId, sequence, 0) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(replay, nfsstat4.NFS4_OK, "CREATE_SESSION replay");
            byte[] replayed = replay.resarray![0].opcreate_session!.csr_resok4!.csr_sessionid!.Value!;
            Nfs41WireAssert.True(replayed.SequenceEqual(first.csr_sessionid!.Value!), "The CREATE_SESSION replay must return the cached session id.");
        }

        private static async Task CreateSessionMisorderedAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.ExchangeIdAsync(Encoding.UTF8.GetBytes("create-session-misordered"), new byte[8], 0, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(
                new[] { Nfs41WireOps.CreateSession(client.ClientId, client.CreateSessionSequence + 5, 0) },
                cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_SEQ_MISORDERED, "CREATE_SESSION with csa_sequence + 5");
        }

        private static async Task SequenceBadSessionAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(new[] { Nfs41WireOps.Sequence(new byte[16], 0, 1, false) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_BADSESSION, "SEQUENCE with an unknown session");
        }

        private static async Task SequenceBadSlotAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("bad-slot", cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(new[] { Nfs41WireOps.Sequence(client.SessionId, 99, 1, false) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_BADSLOT, "SEQUENCE on slot 99");
        }

        private static async Task SequenceMisorderedAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("misordered", cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendAsync(
                new[] { Nfs41WireOps.Sequence(client.SessionId, 0, client.CurrentSlotSequence(0) + 5, false) },
                cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_SEQ_MISORDERED, "SEQUENCE with sequence id + 5");
        }

        private static async Task SequenceReplayCachedAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("replay-cached", cancellationToken).ConfigureAwait(false);

            byte[] payload = EncodeCompound(new[] { client.NextSequence(0, true), Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateDirectory("replayed-dir") });
            byte[] first = await client.SendRawCompoundAsync(payload, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(Nfs41WireTestClient.Decode(first), nfsstat4.NFS4_OK, "cached CREATE");
            byte[] second = await client.SendRawCompoundAsync(payload, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(first.AsSpan().SequenceEqual(second), "The replayed reply must be the cached bytes; re-executing CREATE would have returned NFS4ERR_EXIST.");
        }

        private static async Task SequenceReplayUncachedAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("replay-uncached", cancellationToken).ConfigureAwait(false);

            byte[] payload = EncodeCompound(new[] { client.NextSequence(0, false), Nfs41WireOps.PutRootFh(), Nfs41WireOps.GetFh() });
            Nfs41WireAssert.Final(Nfs41WireTestClient.Decode(await client.SendRawCompoundAsync(payload, cancellationToken).ConfigureAwait(false)), nfsstat4.NFS4_OK, "first send");
            COMPOUND4res retry = Nfs41WireTestClient.Decode(await client.SendRawCompoundAsync(payload, cancellationToken).ConfigureAwait(false));
            Nfs41WireAssert.Compound(retry, nfsstat4.NFS4ERR_RETRY_UNCACHED_REP, "retry of an uncached request");
        }

        private static async Task SequencePosAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("sequence-pos", cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.Sequence(client.SessionId, 1, 1, false)).ConfigureAwait(false);
            Nfs41WireAssert.Status(result, 0, nfsstat4.NFS4_OK, "first SEQUENCE");
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_SEQUENCE_POS, "second SEQUENCE");
        }

        private static async Task TooManyOpsAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("too-many-ops", cancellationToken).ConfigureAwait(false);
            nfs_argop4[] operations = Enumerable.Range(0, 20).Select(_ => Nfs41WireOps.PutRootFh()).ToArray();
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, operations).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_TOO_MANY_OPS, "21-operation COMPOUND on a 16-operation session");
            Nfs41WireAssert.ResultCount(result, 1, "TOO_MANY_OPS reply");
        }

        private static async Task SequenceFlagsAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("sequence-flags", cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "SEQUENCE");
            SEQUENCE4resok resok = result.resarray![0].opsequence!.sr_resok4!;
            Nfs41WireAssert.True(resok.sr_status_flags == 0, "Expected no SEQUENCE status flags but got 0x" + resok.sr_status_flags.ToString("X8") + ".");
            Nfs41WireAssert.True(resok.sr_sessionid!.Value!.SequenceEqual(client.SessionId), "SEQUENCE must echo the session id.");
        }

        private static async Task DestroySessionLastAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("destroy-session-last", cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.DestroySession(client.SessionId), Nfs41WireOps.PutRootFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_NOT_ONLY_OP, "DESTROY_SESSION followed by PUTROOTFH");
            COMPOUND4res still = await client.SendInSessionAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(still, nfsstat4.NFS4_OK, "the session must still exist");
        }

        private static async Task DestroySessionAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("destroy-session", cancellationToken).ConfigureAwait(false);
            COMPOUND4res destroyed = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.DestroySession(client.SessionId)).ConfigureAwait(false);
            Nfs41WireAssert.Final(destroyed, nfsstat4.NFS4_OK, "DESTROY_SESSION");
            COMPOUND4res after = await client.SendInSessionAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(after, nfsstat4.NFS4ERR_BADSESSION, "SEQUENCE after DESTROY_SESSION");
        }

        private static async Task DestroyClientIdAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("destroy-clientid", cancellationToken).ConfigureAwait(false);

            COMPOUND4res busy = await client.SendAsync(new[] { Nfs41WireOps.DestroyClientId(client.ClientId) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(busy, nfsstat4.NFS4ERR_CLIENTID_BUSY, "DESTROY_CLIENTID with a live session");

            COMPOUND4res destroyed = await client.SendAsync(new[] { Nfs41WireOps.DestroySession(client.SessionId) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(destroyed, nfsstat4.NFS4_OK, "sessionless DESTROY_SESSION");
            COMPOUND4res gone = await client.SendAsync(new[] { Nfs41WireOps.DestroyClientId(client.ClientId) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(gone, nfsstat4.NFS4_OK, "DESTROY_CLIENTID without sessions");
            COMPOUND4res stale = await client.SendAsync(new[] { Nfs41WireOps.CreateSession(client.ClientId, client.CreateSessionSequence, 0) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(stale, nfsstat4.NFS4ERR_STALE_CLIENTID, "CREATE_SESSION after DESTROY_CLIENTID");
        }

        private static async Task BindConnectionAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("bind-connection", cancellationToken).ConfigureAwait(false);

            await using Nfs41WireTestClient second = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res bound = await second.SendAsync(
                new[] { Nfs41WireOps.BindConnection(client.SessionId, channel_dir_from_client4.CDFC4_FORE) },
                cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(bound, nfsstat4.NFS4_OK, "BIND_CONN_TO_SESSION");
            BIND_CONN_TO_SESSION4resok resok = bound.resarray![0].opbind_conn_to_session!.bctsr_resok4!;
            Nfs41WireAssert.True(resok.bctsr_dir == channel_dir_from_server4.CDFS4_FORE, "The server must bind the connection to the fore channel.");

            COMPOUND4res withSequence = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.BindConnection(client.SessionId, channel_dir_from_client4.CDFC4_FORE)).ConfigureAwait(false);
            Nfs41WireAssert.Final(withSequence, nfsstat4.NFS4ERR_NOT_ONLY_OP, "BIND_CONN_TO_SESSION after SEQUENCE");
        }

        private static async Task SecinfoNoNameAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("secinfo-no-name", cancellationToken).ConfigureAwait(false);

            COMPOUND4res current = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.SecInfoNoName(secinfo_style4.SECINFO_STYLE4_CURRENT_FH),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Status(current, 2, nfsstat4.NFS4_OK, "SECINFO_NO_NAME(CURRENT_FH)");
            secinfo4[] flavors = current.resarray![2].opsecinfo_no_name!.Value!.resok4!.Value!;
            Nfs41WireAssert.True(flavors.Any(flavor => flavor.flavor == 1), "SECINFO_NO_NAME must list AUTH_SYS.");
            Nfs41WireAssert.Final(current, nfsstat4.NFS4ERR_NOFILEHANDLE, "GETFH after SECINFO_NO_NAME (18.45.3 consumes the filehandle)");

            COMPOUND4res parent = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.SecInfoNoName(secinfo_style4.SECINFO_STYLE4_PARENT)).ConfigureAwait(false);
            Nfs41WireAssert.Final(parent, nfsstat4.NFS4ERR_NOENT, "SECINFO_NO_NAME(PARENT) of the root");
        }

        private static async Task RemovedOperationsAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("removed-operations", cancellationToken).ConfigureAwait(false);

            nfs_argop4[] operations = new[]
            {
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_RENEW,
                    oprenew = new RENEW4args { clientid = new clientid4 { Value = client.ClientId } },
                },
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_SETCLIENTID_CONFIRM,
                    opsetclientid_confirm = new SETCLIENTID_CONFIRM4args { clientid = new clientid4 { Value = client.ClientId }, setclientid_confirm = new verifier4 { Value = new byte[8] } },
                },
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_RELEASE_LOCKOWNER,
                    oprelease_lockowner = new RELEASE_LOCKOWNER4args { lock_owner = new lock_owner4 { Value = new state_owner4 { clientid = new clientid4 { Value = client.ClientId }, owner = new byte[] { 1 } } } },
                },
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_OPEN_CONFIRM,
                    opopen_confirm = new OPEN_CONFIRM4args { open_stateid = Nfs41WireOps.Anonymous(), seqid = new seqid4 { Value = 1 } },
                },
            };
            for (int index = 0; index < operations.Length; index++)
            {
                COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, operations[index]).ConfigureAwait(false);
                Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_NOTSUPP, operations[index].argop + " in minor version 1");
            }
        }

        private static async Task OptionalOperationsAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("optional-operations", cancellationToken).ConfigureAwait(false);

            COMPOUND4res purge = await client.SendInSessionAsync(
                cancellationToken,
                new nfs_argop4 { argop = nfs_opnum4.OP_DELEGPURGE, opdelegpurge = new DELEGPURGE4args { clientid = new clientid4 { Value = client.ClientId } } }).ConfigureAwait(false);
            Nfs41WireAssert.Final(purge, nfsstat4.NFS4ERR_NOTSUPP, "DELEGPURGE");

            COMPOUND4res openAttr = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                new nfs_argop4 { argop = nfs_opnum4.OP_OPENATTR, opopenattr = new OPENATTR4args { createdir = false } }).ConfigureAwait(false);
            Nfs41WireAssert.Final(openAttr, nfsstat4.NFS4ERR_NOTSUPP, "OPENATTR");

            COMPOUND4res want = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                new nfs_argop4
                {
                    argop = nfs_opnum4.OP_WANT_DELEGATION,
                    opwant_delegation = new WANT_DELEGATION4args
                    {
                        wda_want = 1,
                        wda_claim = new deleg_claim4 { dc_claim = open_claim_type4.CLAIM_FH },
                    },
                }).ConfigureAwait(false);
            Nfs41WireAssert.Final(want, nfsstat4.NFS4ERR_NOTSUPP, "WANT_DELEGATION");
        }

        private static async Task OpenBeforeReclaimCompleteAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishWithoutReclaimCompleteAsync("open-before-reclaim-complete", cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open("early.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, new byte[] { 1 }, true, createmode4.UNCHECKED4, null)).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_GRACE, "OPEN before RECLAIM_COMPLETE");
        }

        private static async Task ReclaimCompleteTwiceAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("reclaim-complete-twice", cancellationToken).ConfigureAwait(false);
            COMPOUND4res again = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false);
            Nfs41WireAssert.Final(again, nfsstat4.NFS4ERR_COMPLETE_ALREADY, "second RECLAIM_COMPLETE");

            System.IO.File.WriteAllText(server.ExportPath("previous.txt"), "data");
            COMPOUND4res handle = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("previous.txt"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(handle, nfsstat4.NFS4_OK, "LOOKUP previous.txt");
            byte[] fileHandle = handle.resarray![3].opgetfh!.resok4!.@object!.Value!;
            COMPOUND4res previous = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(fileHandle),
                Nfs41WireOps.OpenWith(
                    Nfs41WireOps.ShareAccessRead,
                    Nfs41WireOps.ShareDenyNone,
                    new byte[] { 2 },
                    new openflag4 { opentype = opentype4.OPEN4_NOCREATE },
                    new open_claim4 { claim = open_claim_type4.CLAIM_PREVIOUS, delegate_type = open_delegation_type4.OPEN_DELEGATE_NONE })).ConfigureAwait(false);
            Nfs41WireAssert.Final(previous, nfsstat4.NFS4ERR_NO_GRACE, "CLAIM_PREVIOUS after RECLAIM_COMPLETE");
        }

        private static async Task ReclaimAfterRestartAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            System.IO.File.WriteAllText(server.ExportPath("reclaim.txt"), "data");
            byte[] owner = Encoding.UTF8.GetBytes("reclaim-owner");
            byte[] verifier = new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 };
            byte[] fileHandle;
            await using (Nfs41WireTestClient before = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false))
            {
                await before.ExchangeIdAsync(owner, verifier, 0, cancellationToken).ConfigureAwait(false);
                await before.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(await before.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false), nfsstat4.NFS4_OK, "RECLAIM_COMPLETE");
                COMPOUND4res opened = await before.SendInSessionAsync(
                    cancellationToken,
                    Nfs41WireOps.PutRootFh(),
                    Nfs41WireOps.Open("reclaim.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, new byte[] { 3 }, false, createmode4.UNCHECKED4, null),
                    Nfs41WireOps.GetFh()).ConfigureAwait(false);
                Nfs41WireAssert.Final(opened, nfsstat4.NFS4_OK, "OPEN before restart");
                fileHandle = opened.resarray![3].opgetfh!.resok4!.@object!.Value!;
            }

            server.Services.State.SimulateRestart(TimeSpan.FromSeconds(60));

            await using Nfs41WireTestClient after = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await after.ExchangeIdAsync(owner, verifier, 0, cancellationToken).ConfigureAwait(false);
            await after.CreateSessionAsync(cancellationToken).ConfigureAwait(false);

            COMPOUND4res flags = await after.SendInSessionAsync(cancellationToken).ConfigureAwait(false);
            uint statusFlags = flags.resarray![0].opsequence!.sr_resok4!.sr_status_flags;
            Nfs41WireAssert.True((statusFlags & SequenceRestartReclaimNeeded) != 0, "SEQUENCE must report SEQ4_STATUS_RESTART_RECLAIM_NEEDED while the client may reclaim.");

            COMPOUND4res fresh = await after.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open("reclaim.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, new byte[] { 4 }, false, createmode4.UNCHECKED4, null)).ConfigureAwait(false);
            Nfs41WireAssert.Final(fresh, nfsstat4.NFS4ERR_GRACE, "non-reclaim OPEN during grace");

            COMPOUND4res reclaimed = await after.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(fileHandle),
                Nfs41WireOps.OpenWith(
                    Nfs41WireOps.ShareAccessRead,
                    Nfs41WireOps.ShareDenyNone,
                    new byte[] { 3 },
                    new openflag4 { opentype = opentype4.OPEN4_NOCREATE },
                    new open_claim4 { claim = open_claim_type4.CLAIM_PREVIOUS, delegate_type = open_delegation_type4.OPEN_DELEGATE_NONE })).ConfigureAwait(false);
            Nfs41WireAssert.Final(reclaimed, nfsstat4.NFS4_OK, "CLAIM_PREVIOUS during grace");

            Nfs41WireAssert.Final(await after.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false), nfsstat4.NFS4_OK, "RECLAIM_COMPLETE after reclaim");
            server.Clock.Advance(TimeSpan.FromSeconds(61));
            COMPOUND4res afterGrace = await after.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open("reclaim.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, new byte[] { 4 }, false, createmode4.UNCHECKED4, null)).ConfigureAwait(false);
            Nfs41WireAssert.Final(afterGrace, nfsstat4.NFS4_OK, "OPEN after grace");
        }

        private static async Task LeaseExpiryAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(TimeSpan.FromSeconds(30), TimeSpan.Zero, readOnly: false);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("lease-expiry", cancellationToken).ConfigureAwait(false);
            server.Clock.Advance(TimeSpan.FromSeconds(31));
            server.Services.State.ExpireLeases();
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_BADSESSION, "SEQUENCE after the lease expired");
        }

        private static async Task UnconfirmedClientExpiresAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(TimeSpan.FromSeconds(30), TimeSpan.Zero, readOnly: false);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.ExchangeIdAsync(Encoding.UTF8.GetBytes("unconfirmed-expiry-early"), new byte[8], 0, cancellationToken).ConfigureAwait(false);
            server.Clock.Advance(TimeSpan.FromSeconds(10));
            await client.CreateSessionAsync(cancellationToken).ConfigureAwait(false);

            await client.ExchangeIdAsync(Encoding.UTF8.GetBytes("unconfirmed-expiry-late"), new byte[8], 0, cancellationToken).ConfigureAwait(false);
            server.Clock.Advance(TimeSpan.FromSeconds(31));
            COMPOUND4res late = await client.SendAsync(new[] { Nfs41WireOps.CreateSession(client.ClientId, client.CreateSessionSequence, 0) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(late, nfsstat4.NFS4ERR_STALE_CLIENTID, "CREATE_SESSION after the unconfirmed record outlived the lease");
        }

        private static async Task SequenceRenewsLeaseAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start(TimeSpan.FromSeconds(30), TimeSpan.Zero, readOnly: false);
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishAsync("lease-renew", cancellationToken).ConfigureAwait(false);
            for (int round = 0; round < 3; round++)
            {
                server.Clock.Advance(TimeSpan.FromSeconds(20));
                server.Services.State.ExpireLeases();
                COMPOUND4res result = await client.SendInSessionAsync(cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "SEQUENCE " + round + " within the lease");
            }
        }

        private static byte[] EncodeCompound(nfs_argop4[] operations)
        {
            COMPOUND4args arguments = new COMPOUND4args
            {
                tag = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes("wire") } },
                minorversion = 1,
                argarray = operations,
            };
            XdrWriter writer = new XdrWriter();
            arguments.WriteTo(writer);
            return writer.ToArray();
        }
    }
}
