namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 compliance cases for the procedures, COMPOUND rules, client ID and session operations (RFC 8881
    /// Sections 2.10, 16, 18.33 to 18.37, 18.46, 18.47, 18.50 to 18.52): every reply field the specification defines
    /// on success and each listed error the server can be driven to return.
    /// </summary>
    internal static class NfsV41SessionComplianceCases
    {
        private const uint UseNonPnfs = (uint)Nfs41Constants.EXCHGID4_FLAG_USE_NON_PNFS;
        private const uint PnfsMask = (uint)Nfs41Constants.EXCHGID4_FLAG_MASK_PNFS;
        private const uint ConfirmedR = (uint)Nfs41Constants.EXCHGID4_FLAG_CONFIRMED_R;
        private const uint UpdateConfirmed = (uint)Nfs41Constants.EXCHGID4_FLAG_UPD_CONFIRMED_REC_A;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Case("Proc.NullReturnsVoid", "RFC 8881 16.1: NFSPROC4_NULL is accepted with an empty result; arguments on NULL are GARBAGE_ARGS (RFC 5531 9)", new[] { "NULL" }, null, NullAsync),
                Case("Proc.CompoundRules", "RFC 8881 16.2.3: the tag is echoed, an empty COMPOUND is NFS4_OK, the first failure ends the COMPOUND with its status, an unsupported minor version is NFS4ERR_MINOR_VERS_MISMATCH with no results, and an undecodable header is GARBAGE_ARGS", new[] { "COMPOUND" }, new[] { "COMPOUND:NFS4ERR_MINOR_VERS_MISMATCH", "COMPOUND:NFS4ERR_OP_NOT_IN_SESSION", "COMPOUND:NFS4ERR_NOT_ONLY_OP", "COMPOUND:NFS4ERR_BADXDR", "COMPOUND:NFS4ERR_OP_ILLEGAL" }, CompoundRulesAsync),
                Case("Op.ILLEGAL", "RFC 8881 18.52, 15.2: an undefined operation number and OP_ILLEGAL itself get an OP_ILLEGAL result with NFS4ERR_OP_ILLEGAL that ends the COMPOUND", new[] { "ILLEGAL" }, new[] { "ILLEGAL:NFS4ERR_OP_ILLEGAL" }, IllegalAsync),
                Case("Op.EXCHANGE_ID.Success", "RFC 8881 18.35.3: EXCHANGE_ID returns a client ID, sequence ID, USE_NON_PNFS without other pNFS roles, SP4_NONE, server owner, scope and at most one implementation id; CONFIRMED_R once the client ID is confirmed; the same owner and verifier get the same client ID", new[] { "EXCHANGE_ID" }, null, ExchangeIdSuccessAsync),
                Case("Op.EXCHANGE_ID.Errors", "RFC 8881 18.35.3, 18.35.4: an undefined flag or SP4_MACH_CRED over AUTH_SYS is NFS4ERR_INVAL, an update of an unknown owner NFS4ERR_NOENT, an update with another verifier NFS4ERR_NOT_SAME, another principal for an owner with state NFS4ERR_CLID_INUSE, an extra operation without SEQUENCE NFS4ERR_NOT_ONLY_OP", new[] { "EXCHANGE_ID" }, new[] { "EXCHANGE_ID:NFS4ERR_INVAL", "EXCHANGE_ID:NFS4ERR_NOENT", "EXCHANGE_ID:NFS4ERR_NOT_SAME", "EXCHANGE_ID:NFS4ERR_CLID_INUSE", "EXCHANGE_ID:NFS4ERR_NOT_ONLY_OP" }, ExchangeIdErrorsAsync),
                Case("Op.CREATE_SESSION.Success", "RFC 8881 18.36.3: CREATE_SESSION returns a 16-byte session ID, csr_sequence equal to csa_sequence, no flags that were not asked for, and channel attributes no larger than requested with a header pad of 0 and no RDMA IRD", new[] { "CREATE_SESSION" }, null, CreateSessionSuccessAsync),
                Case("Op.CREATE_SESSION.Errors", "RFC 8881 18.36.3, 18.36.4: an unknown client ID is NFS4ERR_STALE_CLIENTID, a wrong csa_sequence NFS4ERR_SEQ_MISORDERED, back channel attributes too small NFS4ERR_TOOSMALL, an RPCSEC_GSS handle the server does not have NFS4ERR_NOENT, an extra operation NFS4ERR_NOT_ONLY_OP", new[] { "CREATE_SESSION" }, new[] { "CREATE_SESSION:NFS4ERR_STALE_CLIENTID", "CREATE_SESSION:NFS4ERR_SEQ_MISORDERED", "CREATE_SESSION:NFS4ERR_TOOSMALL", "CREATE_SESSION:NFS4ERR_NOENT", "CREATE_SESSION:NFS4ERR_NOT_ONLY_OP" }, CreateSessionErrorsAsync),
                Case("Op.SEQUENCE.Success", "RFC 8881 18.46.3: SEQUENCE echoes the session ID, sequence ID and slot ID, reports a highest and target highest slot within the table, and no status flags", new[] { "SEQUENCE" }, null, SequenceSuccessAsync),
                Case("Op.SEQUENCE.Errors", "RFC 8881 18.46.3, 2.10.6: unknown session NFS4ERR_BADSESSION, slot beyond the table NFS4ERR_BADSLOT, sequence ID two ahead NFS4ERR_SEQ_MISORDERED, SEQUENCE not first NFS4ERR_SEQUENCE_POS, more operations than ca_maxoperations NFS4ERR_TOO_MANY_OPS", new[] { "SEQUENCE" }, new[] { "SEQUENCE:NFS4ERR_BADSESSION", "SEQUENCE:NFS4ERR_BADSLOT", "SEQUENCE:NFS4ERR_SEQ_MISORDERED", "SEQUENCE:NFS4ERR_SEQUENCE_POS", "SEQUENCE:NFS4ERR_TOO_MANY_OPS" }, SequenceErrorsAsync),
                Case("Op.SEQUENCE.SizeLimits", "RFC 8881 2.10.6.4: a request over ca_maxrequestsize is NFS4ERR_REQ_TOO_BIG on SEQUENCE, a reply over ca_maxresponsesize NFS4ERR_REP_TOO_BIG and a cached reply over ca_maxresponsesize_cached NFS4ERR_REP_TOO_BIG_TO_CACHE on the operation", new[] { "SEQUENCE", "READ" }, new[] { "SEQUENCE:NFS4ERR_REQ_TOO_BIG", "READ:NFS4ERR_REP_TOO_BIG", "READ:NFS4ERR_REP_TOO_BIG_TO_CACHE" }, SequenceSizeLimitsAsync),
                Case("Op.DESTROY_SESSION", "RFC 8881 18.37.3: DESTROY_SESSION of another session succeeds and the session is NFS4ERR_BADSESSION afterwards; an unknown session is NFS4ERR_BADSESSION; with another operation and no SEQUENCE NFS4ERR_NOT_ONLY_OP", new[] { "DESTROY_SESSION" }, new[] { "DESTROY_SESSION:NFS4ERR_BADSESSION", "DESTROY_SESSION:NFS4ERR_NOT_ONLY_OP" }, DestroySessionAsync),
                Case("Op.DESTROY_CLIENTID", "RFC 8881 18.50.3: DESTROY_CLIENTID with sessions is NFS4ERR_CLIENTID_BUSY, then succeeds, then the client ID is NFS4ERR_STALE_CLIENTID; with another operation NFS4ERR_NOT_ONLY_OP", new[] { "DESTROY_CLIENTID" }, new[] { "DESTROY_CLIENTID:NFS4ERR_CLIENTID_BUSY", "DESTROY_CLIENTID:NFS4ERR_STALE_CLIENTID", "DESTROY_CLIENTID:NFS4ERR_NOT_ONLY_OP" }, DestroyClientIdAsync),
                Case("Op.BIND_CONN_TO_SESSION", "RFC 8881 18.34.3: BIND_CONN_TO_SESSION returns the session ID, a direction the client asked for and RDMA mode FALSE; an unknown session is NFS4ERR_BADSESSION; with another operation NFS4ERR_NOT_ONLY_OP", new[] { "BIND_CONN_TO_SESSION" }, new[] { "BIND_CONN_TO_SESSION:NFS4ERR_BADSESSION", "BIND_CONN_TO_SESSION:NFS4ERR_NOT_ONLY_OP" }, BindConnectionAsync),
                Case("Op.BACKCHANNEL_CTL", "RFC 8881 18.33.3: BACKCHANNEL_CTL with AUTH_SYS or AUTH_NONE succeeds; an RPCSEC_GSS handle the server does not have is NFS4ERR_NOENT", new[] { "BACKCHANNEL_CTL" }, new[] { "BACKCHANNEL_CTL:NFS4ERR_NOENT" }, BackchannelControlAsync),
                Case("Op.SET_SSV", "RFC 8881 18.47.3: SET_SSV on a client ID created with SP4_NONE is NFS4ERR_INVAL", new[] { "SET_SSV" }, new[] { "SET_SSV:NFS4ERR_INVAL" }, SetSsvAsync),
                Case("Op.RECLAIM_COMPLETE", "RFC 8881 18.51.3: RECLAIM_COMPLETE with rca_one_fs FALSE succeeds once and then is NFS4ERR_COMPLETE_ALREADY; with rca_one_fs TRUE it needs a current filehandle", new[] { "RECLAIM_COMPLETE" }, new[] { "RECLAIM_COMPLETE:NFS4ERR_COMPLETE_ALREADY" }, ReclaimCompleteAsync),
            };
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, string[] entries, string[]? errors, Func<CancellationToken, Task> body)
        {
            return ComplianceCases.Server(ComplianceProtocol.NfsV41, caseId, displayName, entries, body, errors);
        }

        private static async Task NullAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope reply = await connection.CallAsync(
                RpcMessageFactory.CreateCall(7, 100003U, 4U, 0U, RpcAuthenticationCodec.CreateNone(), RpcAuthenticationCodec.CreateNone()),
                cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(reply.Header.xid == 7U && reply.Header.body?.rbody?.areply?.reply_data?.stat == accept_stat.SUCCESS, "NULL must be accepted with SUCCESS.");
            Nfs41WireAssert.True(reply.ProcedurePayload.Length == 0, "NULL returns void.");
            RpcMessageEnvelope garbage = await connection.CallAsync(
                RpcMessageFactory.CreateCall(8, 100003U, 4U, 0U, RpcAuthenticationCodec.CreateNone(), RpcAuthenticationCodec.CreateNone(), new byte[] { 0, 0, 0, 1 }),
                cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(garbage.Header.body?.rbody?.areply?.reply_data?.stat == accept_stat.GARBAGE_ARGS, "NULL with arguments must be GARBAGE_ARGS.");
        }

        private static async Task CompoundRulesAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireTestClient client = harness.Client;

            COMPOUND4res empty = await client.SendAsync(Array.Empty<nfs_argop4>(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Compound(empty, nfsstat4.NFS4_OK, "empty COMPOUND");
            Nfs41WireAssert.ResultCount(empty, 0, "empty COMPOUND");
            Nfs41WireAssert.True(Encoding.UTF8.GetString(empty.tag!.Value!.Value!) == "wire", "The reply tag must echo the request tag.");

            COMPOUND4res mismatch = await client.SendAsync(new[] { Nfs41WireOps.PutRootFh() }, 3, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Compound(mismatch, nfsstat4.NFS4ERR_MINOR_VERS_MISMATCH, "minor version 3");
            Nfs41WireAssert.ResultCount(mismatch, 0, "minor version 3");
            Nfs41WireAssert.True(Encoding.UTF8.GetString(mismatch.tag!.Value!.Value!) == "wire", "NFS4ERR_MINOR_VERS_MISMATCH must echo the tag.");

            COMPOUND4res stop = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("absent"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Compound(stop, nfsstat4.NFS4ERR_NOENT, "first failure");
            Nfs41WireAssert.ResultCount(stop, 3, "results stop at the failing operation");

            COMPOUND4res outside = await client.SendAsync(new[] { Nfs41WireOps.PutRootFh() }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(outside, nfsstat4.NFS4ERR_OP_NOT_IN_SESSION, "PUTROOTFH without SEQUENCE");
            Nfs41WireAssert.ResultCount(outside, 1, "PUTROOTFH without SEQUENCE");

            COMPOUND4res notOnly = await client.SendAsync(new[] { Nfs41WireOps.ExchangeId(client.OwnerId, client.Verifier, 0), Nfs41WireOps.PutRootFh() }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(notOnly, nfsstat4.NFS4ERR_NOT_ONLY_OP, "EXCHANGE_ID with another operation");

            byte[] truncated = NfsV41ComplianceHarness.TruncatedCompound(client, Nfs41WireOps.Lookup("abcdefgh"));
            COMPOUND4res badXdr = Nfs41WireTestClient.Decode(await client.SendRawCompoundAsync(truncated, cancellationToken).ConfigureAwait(false));
            Nfs41WireAssert.Compound(badXdr, nfsstat4.NFS4ERR_BADXDR, "undecodable operation");
            Nfs41WireAssert.ResultCount(badXdr, 2, "undecodable operation");

            COMPOUND4res illegal = await harness.SendAsync(cancellationToken, Nfs41WireOps.Simple(nfs_opnum4.OP_ILLEGAL)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(illegal, nfsstat4.NFS4ERR_OP_ILLEGAL, "OP_ILLEGAL");

            RpcMessageEnvelope garbage = await client.SendRawAsync(new byte[] { 0, 0, 0x10, 0 }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(garbage.Header.body?.rbody?.areply?.reply_data?.stat == accept_stat.GARBAGE_ARGS, "A COMPOUND whose header cannot be decoded must be GARBAGE_ARGS.");
        }

        private static async Task IllegalAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res explicitIllegal = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_ILLEGAL), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(explicitIllegal, nfsstat4.NFS4ERR_OP_ILLEGAL, "OP_ILLEGAL");
            Nfs41WireAssert.ResultCount(explicitIllegal, 3, "OP_ILLEGAL ends the COMPOUND");
            Nfs41WireAssert.True(explicitIllegal.resarray![2].resop == nfs_opnum4.OP_ILLEGAL, "The result of OP_ILLEGAL is an OP_ILLEGAL result.");

            foreach (uint undefined in new uint[] { 0U, 1U, 2U, 59U, 9999U })
            {
                OpenNFS.Rpc.Xdr.XdrWriter writer = new OpenNFS.Rpc.Xdr.XdrWriter();
                writer.WriteVariableOpaque(Encoding.ASCII.GetBytes("illegal"));
                writer.WriteUInt32(1U);
                writer.WriteUInt32(2U);
                harness.Client.NextSequence(0, false).WriteTo(writer);
                writer.WriteUInt32(undefined);
                COMPOUND4res result = Nfs41WireTestClient.Decode(await harness.Client.SendRawCompoundAsync(writer.ToArray(), cancellationToken).ConfigureAwait(false));
                Nfs41WireAssert.Final(result, nfsstat4.NFS4ERR_OP_ILLEGAL, "operation number " + undefined);
                Nfs41WireAssert.True(result.resarray![1].resop == nfs_opnum4.OP_ILLEGAL, "An undefined operation number " + undefined + " must get an OP_ILLEGAL result.");
            }
        }

        private static async Task ExchangeIdSuccessAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            byte[] owner = Encoding.ASCII.GetBytes("exchange-success");
            byte[] verifier = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
            EXCHANGE_ID4resok first = await client.ExchangeIdAsync(owner, verifier, 0, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(first.eir_clientid is not null && first.eir_clientid.Value != 0UL, "eir_clientid must be set.");
            Nfs41WireAssert.True(first.eir_sequenceid is not null, "eir_sequenceid must be set.");
            Nfs41WireAssert.True((first.eir_flags & PnfsMask) == UseNonPnfs, "eir_flags must carry USE_NON_PNFS and no pNFS server role (18.35.3, 13.1).");
            Nfs41WireAssert.True((first.eir_flags & ConfirmedR) == 0U, "CONFIRMED_R must be clear for a new client ID.");
            Nfs41WireAssert.True((first.eir_flags & UpdateConfirmed) == 0U, "UPD_CONFIRMED_REC_A is a request flag and must not be returned.");
            Nfs41WireAssert.True(first.eir_state_protect?.spr_how == state_protect_how4.SP4_NONE, "SP4_NONE was asked for and must be granted.");
            Nfs41WireAssert.True(first.eir_server_owner?.so_major_id is { Length: > 0 and <= 1024 }, "so_major_id must be 1 to NFS4_OPAQUE_LIMIT bytes.");
            Nfs41WireAssert.True(first.eir_server_scope is { Length: > 0 and <= 1024 }, "eir_server_scope must be 1 to NFS4_OPAQUE_LIMIT bytes.");
            Nfs41WireAssert.True(first.eir_server_impl_id is not null && first.eir_server_impl_id.Length <= 1, "eir_server_impl_id holds at most one entry.");
            if (first.eir_server_impl_id!.Length == 1)
            {
                nfs_impl_id4 implementation = first.eir_server_impl_id[0];
                Nfs41WireAssert.True(implementation.nii_domain?.Value?.Value is { Length: > 0 } && implementation.nii_name?.Value?.Value is { Length: > 0 } && implementation.nii_date is not null, "nii_domain, nii_name and nii_date must be set.");
            }

            EXCHANGE_ID4resok again = await client.ExchangeIdAsync(owner, verifier, 0, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(again.eir_clientid!.Value != first.eir_clientid!.Value, "18.35.4 case 4: EXCHANGE_ID again on an unconfirmed record deletes it and returns a new client ID.");
            Nfs41WireAssert.True((again.eir_flags & ConfirmedR) == 0U, "The replacing record is unconfirmed.");
            first = again;

            await client.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
            EXCHANGE_ID4resok confirmed = await client.ExchangeIdAsync(owner, verifier, 0, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True((confirmed.eir_flags & ConfirmedR) != 0U, "CONFIRMED_R must be set once CREATE_SESSION confirmed the client ID.");
            Nfs41WireAssert.True(confirmed.eir_clientid!.Value == first.eir_clientid.Value, "A confirmed client ID is returned again for the same owner and verifier.");

            EXCHANGE_ID4resok update = await client.ExchangeIdAsync(owner, verifier, UpdateConfirmed, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(update.eir_clientid!.Value == first.eir_clientid.Value && (update.eir_flags & ConfirmedR) != 0U, "UPD_CONFIRMED_REC_A of the confirmed record returns it with CONFIRMED_R (18.35.4 case 7).");
        }

        private static async Task ExchangeIdErrorsAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            byte[] verifier = new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 };

            COMPOUND4res undefinedFlag = await client.SendAsync(new[] { Nfs41WireOps.ExchangeId(Encoding.ASCII.GetBytes("flags"), verifier, 0x00000800U) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(undefinedFlag, nfsstat4.NFS4ERR_INVAL, "undefined eia_flags bit");

            nfs_argop4 machCred = Nfs41WireOps.ExchangeId(Encoding.ASCII.GetBytes("machcred"), verifier, 0);
            machCred.opexchange_id!.eia_state_protect = new state_protect4_a
            {
                spa_how = state_protect_how4.SP4_MACH_CRED,
                spa_mach_ops = new state_protect_ops4 { spo_must_enforce = new bitmap4 { Value = Array.Empty<uint>() }, spo_must_allow = new bitmap4 { Value = Array.Empty<uint>() } },
            };
            Nfs41WireAssert.Final(await client.SendAsync(new[] { machCred }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "SP4_MACH_CRED over AUTH_SYS (18.35.3: requires RPCSEC_GSS)");

            Nfs41WireAssert.Final(
                await client.SendAsync(new[] { Nfs41WireOps.ExchangeId(Encoding.ASCII.GetBytes("unknown-owner"), verifier, UpdateConfirmed) }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_NOENT,
                "UPD_CONFIRMED_REC_A for an unknown owner (18.35.4 case 7)");

            byte[] owner = Encoding.ASCII.GetBytes("exchange-errors");
            await client.ExchangeIdAsync(owner, verifier, 0, cancellationToken).ConfigureAwait(false);
            await client.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(
                await client.SendAsync(new[] { Nfs41WireOps.ExchangeId(owner, new byte[] { 1, 1, 1, 1, 1, 1, 1, 1 }, UpdateConfirmed) }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_NOT_SAME,
                "UPD_CONFIRMED_REC_A with a different verifier (18.35.4 case 8)");

            // Give the confirmed client state, then present the same owner under another principal (18.35.4 case 3).
            COMPOUND4res reclaim = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(reclaim, nfsstat4.NFS4_OK, "RECLAIM_COMPLETE");
            File(server, "held.txt");
            COMPOUND4res open = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open("held.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, Encoding.ASCII.GetBytes("o"), false, createmode4.UNCHECKED4, null)).ConfigureAwait(false);
            Nfs41WireAssert.Compound(open, nfsstat4.NFS4_OK, "OPEN gives the client state");
            await using Nfs41WireTestClient intruder = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            intruder.Uid = 4242;
            Nfs41WireAssert.Final(
                await intruder.SendAsync(new[] { Nfs41WireOps.ExchangeId(owner, verifier, 0) }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_CLID_INUSE,
                "the same owner from another principal while the client ID has state");

            Nfs41WireAssert.Final(
                await client.SendAsync(new[] { Nfs41WireOps.ExchangeId(owner, verifier, 0), Nfs41WireOps.PutRootFh() }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_NOT_ONLY_OP,
                "EXCHANGE_ID followed by another operation without SEQUENCE");
        }

        private static void File(Nfs41WireTestServer server, string name)
        {
            System.IO.File.WriteAllText(server.ExportPath(name), "content");
        }

        private static async Task CreateSessionSuccessAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.ExchangeIdAsync(Encoding.ASCII.GetBytes("create-session"), new byte[8], 0, cancellationToken).ConfigureAwait(false);
            uint sequence = client.CreateSessionSequence;
            COMPOUND4res result = await client.SendAsync(new[] { Nfs41WireOps.CreateSession(client.ClientId, sequence, 0, 4, 65536) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "CREATE_SESSION");
            CREATE_SESSION4resok resok = result.resarray![0].opcreate_session!.csr_resok4!;
            Nfs41WireAssert.True(resok.csr_sessionid?.Value is { Length: 16 }, "csr_sessionid is NFS4_SESSIONID_SIZE (16) bytes.");
            Nfs41WireAssert.True(resok.csr_sequence?.Value == sequence, "csr_sequence must equal csa_sequence.");
            Nfs41WireAssert.True((resok.csr_flags & (uint)Nfs41Constants.CREATE_SESSION4_FLAG_CONN_BACK_CHAN) == 0U && (resok.csr_flags & (uint)Nfs41Constants.CREATE_SESSION4_FLAG_CONN_RDMA) == 0U, "csr_flags must not report a backchannel or RDMA the client did not ask for.");
            CheckChannel(resok.csr_fore_chan_attrs, 4, 65536, "fore");
            CheckChannel(resok.csr_back_chan_attrs, 1, 4096, "back");
            Nfs41WireAssert.True(resok.csr_back_chan_attrs!.ca_maxoperations!.Value == 16U, "18.36.3: the server MUST NOT change the back channel ca_maxoperations the client offers.");

            COMPOUND4res replay = await client.SendAsync(new[] { Nfs41WireOps.CreateSession(client.ClientId, sequence, 0, 4, 65536) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(replay, nfsstat4.NFS4_OK, "CREATE_SESSION replay");
            Nfs41WireAssert.True(replay.resarray![0].opcreate_session!.csr_resok4!.csr_sessionid!.Value!.SequenceEqual(resok.csr_sessionid!.Value!), "18.36.4: a replay returns the cached session.");
        }

        private static void CheckChannel(channel_attrs4? attributes, uint requestedSlots, uint requestedSize, string channel)
        {
            Nfs41WireAssert.True(attributes is not null, channel + " channel attributes must be returned.");
            Nfs41WireAssert.True(attributes!.ca_headerpadsize?.Value == 0U, channel + " ca_headerpadsize must not exceed the requested 0.");
            Nfs41WireAssert.True(attributes.ca_maxrequestsize!.Value > 0U && attributes.ca_maxrequestsize.Value <= requestedSize, channel + " ca_maxrequestsize must not exceed the request.");
            Nfs41WireAssert.True(attributes.ca_maxresponsesize!.Value > 0U && attributes.ca_maxresponsesize.Value <= requestedSize, channel + " ca_maxresponsesize must not exceed the request.");
            Nfs41WireAssert.True(attributes.ca_maxresponsesize_cached!.Value <= 8192U, channel + " ca_maxresponsesize_cached must not exceed the request.");
            Nfs41WireAssert.True(attributes.ca_maxoperations!.Value > 0U && attributes.ca_maxoperations.Value <= 16U, channel + " ca_maxoperations must not exceed the request.");
            Nfs41WireAssert.True(attributes.ca_maxrequests!.Value >= 1U && attributes.ca_maxrequests.Value <= requestedSlots, channel + " ca_maxrequests must be 1 to the requested slots.");
            Nfs41WireAssert.True(attributes.ca_rdma_ird is not null && attributes.ca_rdma_ird.Length == 0, channel + " ca_rdma_ird must be empty without RDMA.");
        }

        private static async Task CreateSessionErrorsAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(
                await client.SendAsync(new[] { Nfs41WireOps.CreateSession(0x1234567890UL, 1, 0) }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_STALE_CLIENTID,
                "unknown client ID");

            await client.ExchangeIdAsync(Encoding.ASCII.GetBytes("create-session-errors"), new byte[8], 0, cancellationToken).ConfigureAwait(false);
            uint sequence = client.CreateSessionSequence;
            Nfs41WireAssert.Final(
                await client.SendAsync(new[] { Nfs41WireOps.CreateSession(client.ClientId, sequence + 5U, 0) }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_SEQ_MISORDERED,
                "csa_sequence neither the next nor the last");

            nfs_argop4 tooSmall = Nfs41WireOps.CreateSession(client.ClientId, sequence, 0);
            tooSmall.opcreate_session!.csa_back_chan_attrs = Nfs41WireOps.ChannelAttributes(1, 16);
            Nfs41WireAssert.Final(await client.SendAsync(new[] { tooSmall }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_TOOSMALL, "back channel ca_maxrequestsize 16");

            nfs_argop4 gss = Nfs41WireOps.CreateSession(client.ClientId, sequence + 1U, 0);
            gss.opcreate_session!.csa_sec_parms = new[] { GssParameters() };
            Nfs41WireAssert.Final(await client.SendAsync(new[] { gss }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "an RPCSEC_GSS callback handle the server does not have (18.36.3)");

            Nfs41WireAssert.Final(
                await client.SendAsync(new[] { Nfs41WireOps.CreateSession(client.ClientId, sequence + 2U, 0), Nfs41WireOps.PutRootFh() }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_NOT_ONLY_OP,
                "CREATE_SESSION followed by another operation without SEQUENCE");
        }

        private static callback_sec_parms4 GssParameters()
        {
            return new callback_sec_parms4
            {
                cb_secflavor = 6U,
                cbsp_gss_handles = new gss_cb_handles4
                {
                    gcbp_service = rpc_gss_svc_t.RPC_GSS_SVC_NONE,
                    gcbp_handle_from_server = new gsshandle4_t { Value = new byte[] { 1, 2, 3, 4 } },
                    gcbp_handle_from_client = new gsshandle4_t { Value = new byte[] { 5, 6, 7, 8 } },
                },
            };
        }

        private static async Task SequenceSuccessAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            nfs_argop4 sequence = harness.Client.NextSequence(2, false);
            COMPOUND4res result = await harness.Client.SendAsync(new[] { sequence }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "SEQUENCE on slot 2");
            SEQUENCE4resok resok = result.resarray![0].opsequence!.sr_resok4!;
            Nfs41WireAssert.True(resok.sr_sessionid!.Value!.SequenceEqual(harness.Client.SessionId), "sr_sessionid must echo sa_sessionid.");
            Nfs41WireAssert.True(resok.sr_sequenceid!.Value == sequence.opsequence!.sa_sequenceid!.Value, "sr_sequenceid must echo sa_sequenceid.");
            Nfs41WireAssert.True(resok.sr_slotid!.Value == 2U, "sr_slotid must echo sa_slotid.");
            Nfs41WireAssert.True(resok.sr_highest_slotid!.Value >= 2U && resok.sr_highest_slotid.Value < 4U, "sr_highest_slotid must cover the slot used and stay within the table of 4.");
            Nfs41WireAssert.True(resok.sr_target_highest_slotid!.Value < 4U, "sr_target_highest_slotid must be within the table.");
            Nfs41WireAssert.True(resok.sr_status_flags == 0U, "No SEQ4_STATUS flag applies to a fresh client without a backchannel request.");
        }

        private static async Task SequenceErrorsAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireTestClient client = harness.Client;
            Nfs41WireAssert.Final(
                await client.SendAsync(new[] { Nfs41WireOps.Sequence(new byte[16], 0, 1, false) }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_BADSESSION,
                "unknown session");
            Nfs41WireAssert.Final(
                await client.SendAsync(new[] { Nfs41WireOps.Sequence(client.SessionId, 64, 1, false) }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_BADSLOT,
                "slot beyond the table");
            Nfs41WireAssert.Final(
                await client.SendAsync(new[] { Nfs41WireOps.Sequence(client.SessionId, 1, 2, false) }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_SEQ_MISORDERED,
                "first SEQUENCE on a slot with sequence ID 2 (18.36.3: it must be 1)");
            COMPOUND4res position = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Sequence(client.SessionId, 1, 1, false)).ConfigureAwait(false);
            Nfs41WireAssert.Final(position, nfsstat4.NFS4ERR_SEQUENCE_POS, "SEQUENCE in position 2");
            nfs_argop4[] many = new nfs_argop4[20];
            for (int index = 0; index < many.Length; index++)
            {
                many[index] = Nfs41WireOps.PutRootFh();
            }

            COMPOUND4res tooMany = await harness.SendAsync(cancellationToken, many).ConfigureAwait(false);
            Nfs41WireAssert.Final(tooMany, nfsstat4.NFS4ERR_TOO_MANY_OPS, "21 operations against ca_maxoperations 16");
            Nfs41WireAssert.ResultCount(tooMany, 1, "TOO_MANY_OPS is reported by SEQUENCE alone");
        }

        private static async Task SequenceSizeLimitsAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.WriteHostFile("big.bin", new string('b', 20000));
            Nfs41WireTestClient client = harness.Client;
            byte[] handle = await harness.HandleOfAsync("big.bin", cancellationToken).ConfigureAwait(false);

            // A second session on the same client ID with 4 KiB request and response limits and a 2 KiB cache limit.
            nfs_argop4 limited = Nfs41WireOps.CreateSession(client.ClientId, client.CreateSessionSequence, 0, 2, 4096);
            limited.opcreate_session!.csa_fore_chan_attrs!.ca_maxresponsesize_cached = new count4 { Value = 2048U };
            COMPOUND4res created = await client.SendAsync(new[] { limited }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(created, nfsstat4.NFS4_OK, "CREATE_SESSION with 4096-byte limits");
            byte[] small = created.resarray![0].opcreate_session!.csr_resok4!.csr_sessionid!.Value!;
            uint maximumResponse = created.resarray[0].opcreate_session!.csr_resok4!.csr_fore_chan_attrs!.ca_maxresponsesize!.Value;
            uint maximumCached = created.resarray[0].opcreate_session!.csr_resok4!.csr_fore_chan_attrs!.ca_maxresponsesize_cached!.Value;
            uint sequenceId = 0;

            COMPOUND4res tooBig = await client.SendAsync(
                new[] { Nfs41WireOps.Sequence(small, 0, ++sequenceId, false), Nfs41WireOps.PutFh(handle), Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0, new byte[8192], stable_how4.UNSTABLE4) },
                cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(tooBig, nfsstat4.NFS4ERR_REQ_TOO_BIG, "an 8 KiB WRITE against ca_maxrequestsize 4096");
            Nfs41WireAssert.ResultCount(tooBig, 1, "REQ_TOO_BIG is reported by SEQUENCE");
            sequenceId--;

            COMPOUND4res replyTooBig = await client.SendAsync(
                new[] { Nfs41WireOps.Sequence(small, 0, ++sequenceId, false), Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0, maximumResponse), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0, maximumResponse) },
                cancellationToken).ConfigureAwait(false);

            // A single READ may legitimately be shortened to fit (18.22.3); the second READ cannot fit any data.
            Nfs41WireAssert.Final(replyTooBig, nfsstat4.NFS4ERR_REP_TOO_BIG, "a second READ after one that filled ca_maxresponsesize");
            Nfs41WireAssert.ResultCount(replyTooBig, 4, "REP_TOO_BIG is reported on the operation that does not fit");

            if (maximumCached < maximumResponse)
            {
                COMPOUND4res tooBigToCache = await client.SendAsync(
                    new[] { Nfs41WireOps.Sequence(small, 0, ++sequenceId, true), Nfs41WireOps.PutFh(handle), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0, maximumCached + 256U) },
                    cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(tooBigToCache, nfsstat4.NFS4ERR_REP_TOO_BIG_TO_CACHE, "a cached READ larger than ca_maxresponsesize_cached");
            }
            else
            {
                throw new InvalidOperationException("The test session must negotiate ca_maxresponsesize_cached (" + maximumCached + ") below ca_maxresponsesize (" + maximumResponse + ").");
            }
        }

        private static async Task DestroySessionAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireTestClient client = harness.Client;
            COMPOUND4res created = await client.SendAsync(new[] { Nfs41WireOps.CreateSession(client.ClientId, client.CreateSessionSequence, 0) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(created, nfsstat4.NFS4_OK, "second CREATE_SESSION");
            byte[] second = created.resarray![0].opcreate_session!.csr_resok4!.csr_sessionid!.Value!;

            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.DestroySession(second)).ConfigureAwait(false), nfsstat4.NFS4_OK, "DESTROY_SESSION of the second session");
            Nfs41WireAssert.Final(await client.SendAsync(new[] { Nfs41WireOps.Sequence(second, 0, 1, false) }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_BADSESSION, "SEQUENCE on the destroyed session");
            Nfs41WireAssert.Final(await client.SendAsync(new[] { Nfs41WireOps.DestroySession(second) }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_BADSESSION, "DESTROY_SESSION of a destroyed session");
            Nfs41WireAssert.Final(
                await client.SendAsync(new[] { Nfs41WireOps.DestroySession(client.SessionId), Nfs41WireOps.PutRootFh() }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_NOT_ONLY_OP,
                "DESTROY_SESSION with another operation and no SEQUENCE");
        }

        private static async Task DestroyClientIdAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireTestClient client = harness.Client;
            Nfs41WireAssert.Final(await client.SendAsync(new[] { Nfs41WireOps.DestroyClientId(client.ClientId) }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_CLIENTID_BUSY, "DESTROY_CLIENTID with a session");
            Nfs41WireAssert.Final(
                await client.SendAsync(new[] { Nfs41WireOps.DestroyClientId(client.ClientId), Nfs41WireOps.PutRootFh() }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_NOT_ONLY_OP,
                "DESTROY_CLIENTID with another operation");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.DestroySession(client.SessionId)).ConfigureAwait(false), nfsstat4.NFS4_OK, "DESTROY_SESSION");
            Nfs41WireAssert.Final(await client.SendAsync(new[] { Nfs41WireOps.DestroyClientId(client.ClientId) }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4_OK, "DESTROY_CLIENTID without sessions");
            Nfs41WireAssert.Final(await client.SendAsync(new[] { Nfs41WireOps.DestroyClientId(client.ClientId) }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_STALE_CLIENTID, "DESTROY_CLIENTID of a destroyed client ID");
            Nfs41WireAssert.Final(await client.SendAsync(new[] { Nfs41WireOps.CreateSession(client.ClientId, client.CreateSessionSequence, 0) }, cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_STALE_CLIENTID, "CREATE_SESSION for a destroyed client ID");
        }

        private static async Task BindConnectionAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireTestClient second = await harness.ConnectAsync(false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res fore = await second.SendAsync(new[] { Nfs41WireOps.BindConnection(harness.Client.SessionId, channel_dir_from_client4.CDFC4_FORE) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(fore, nfsstat4.NFS4_OK, "BIND_CONN_TO_SESSION CDFC4_FORE");
            BIND_CONN_TO_SESSION4resok resok = fore.resarray![0].opbind_conn_to_session!.bctsr_resok4!;
            Nfs41WireAssert.True(resok.bctsr_sessid!.Value!.SequenceEqual(harness.Client.SessionId), "bctsr_sessid must echo the session ID.");
            Nfs41WireAssert.True(resok.bctsr_dir == channel_dir_from_server4.CDFS4_FORE, "CDFC4_FORE binds the fore channel only.");
            Nfs41WireAssert.True(!resok.bctsr_use_conn_in_rdma_mode, "RDMA mode was not asked for.");

            Nfs41WireTestClient third = await harness.ConnectAsync(false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res either = await third.SendAsync(new[] { Nfs41WireOps.BindConnection(harness.Client.SessionId, channel_dir_from_client4.CDFC4_FORE_OR_BOTH) }, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(either, nfsstat4.NFS4_OK, "BIND_CONN_TO_SESSION CDFC4_FORE_OR_BOTH");
            channel_dir_from_server4? direction = either.resarray![0].opbind_conn_to_session!.bctsr_resok4!.bctsr_dir;
            Nfs41WireAssert.True(direction == channel_dir_from_server4.CDFS4_FORE || direction == channel_dir_from_server4.CDFS4_BOTH, "CDFC4_FORE_OR_BOTH binds the fore channel or both.");

            Nfs41WireAssert.Final(
                await second.SendAsync(new[] { Nfs41WireOps.BindConnection(new byte[16], channel_dir_from_client4.CDFC4_FORE) }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_BADSESSION,
                "BIND_CONN_TO_SESSION of an unknown session");
            Nfs41WireAssert.Final(
                await second.SendAsync(new[] { Nfs41WireOps.BindConnection(harness.Client.SessionId, channel_dir_from_client4.CDFC4_FORE), Nfs41WireOps.PutRootFh() }, cancellationToken).ConfigureAwait(false),
                nfsstat4.NFS4ERR_NOT_ONLY_OP,
                "BIND_CONN_TO_SESSION with another operation");
        }

        private static async Task BackchannelControlAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            nfs_argop4 control = new nfs_argop4
            {
                argop = nfs_opnum4.OP_BACKCHANNEL_CTL,
                opbackchannel_ctl = new BACKCHANNEL_CTL4args
                {
                    bca_cb_program = 0x40000001U,
                    bca_sec_parms = new[] { new callback_sec_parms4 { cb_secflavor = 0U } },
                },
            };
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, control).ConfigureAwait(false), nfsstat4.NFS4_OK, "BACKCHANNEL_CTL with AUTH_NONE");
            control.opbackchannel_ctl.bca_sec_parms = new[] { GssParameters() };
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, control).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "BACKCHANNEL_CTL with an RPCSEC_GSS handle the server does not have (18.33.3)");
        }

        private static async Task SetSsvAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            nfs_argop4 setSsv = new nfs_argop4 { argop = nfs_opnum4.OP_SET_SSV, opset_ssv = new SET_SSV4args { ssa_ssv = new byte[16], ssa_digest = new byte[16] } };
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, setSsv).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "SET_SSV on an SP4_NONE client ID");
        }

        private static async Task ReclaimCompleteAsync(CancellationToken cancellationToken)
        {
            await using Nfs41WireTestServer server = Nfs41WireTestServer.Start();
            await using Nfs41WireTestClient client = await Nfs41WireTestClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            await client.EstablishWithoutReclaimCompleteAsync("reclaim-complete", cancellationToken).ConfigureAwait(false);
            COMPOUND4res oneFs = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.ReclaimComplete(true)).ConfigureAwait(false);
            Nfs41WireAssert.Final(oneFs, nfsstat4.NFS4_OK, "RECLAIM_COMPLETE rca_one_fs TRUE for the root file system");
            COMPOUND4res global = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false);
            Nfs41WireAssert.Final(global, nfsstat4.NFS4_OK, "RECLAIM_COMPLETE rca_one_fs FALSE");
            Nfs41WireAssert.True(global.resarray![1].opreclaim_complete!.rcr_status == nfsstat4.NFS4_OK, "rcr_status must be NFS4_OK.");
            COMPOUND4res again = await client.SendInSessionAsync(cancellationToken, Nfs41WireOps.ReclaimComplete(false)).ConfigureAwait(false);
            Nfs41WireAssert.Final(again, nfsstat4.NFS4ERR_COMPLETE_ALREADY, "second global RECLAIM_COMPLETE");
        }
    }
}
