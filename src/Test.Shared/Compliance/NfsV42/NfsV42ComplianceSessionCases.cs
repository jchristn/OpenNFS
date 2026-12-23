namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V42.Generated;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.2 server cases for the session operations (RFC 8881 18.33 to 18.50 as used by RFC 7862): EXCHANGE_ID,
    /// CREATE_SESSION, SEQUENCE, DESTROY_SESSION, DESTROY_CLIENTID, BIND_CONN_TO_SESSION, and NFS4ERR_OP_NOT_IN_SESSION.
    /// </summary>
    internal static class NfsV42ComplianceSessionCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV42;
        private const uint ConfirmedResult = 0x80000000U;
        private const uint PersistFlag = 0x00000001U;
        private const uint BackChannelFlag = 0x00000002U;
        private const uint RdmaFlag = 0x00000004U;

        /// <summary>Adds the cases.</summary>
        /// <param name="cases">Destination.</param>
        internal static void AddTo(List<TestCaseDescriptor> cases)
        {
            cases.Add(ComplianceCases.Server(Protocol, "Server.EXCHANGE_ID.Fields", "EXCHANGE_ID returns a client ID, exactly one pNFS role (USE_NON_PNFS), no undefined flags, SP4_NONE, a server owner and scope; a repeat on the unconfirmed record gets a new client ID (RFC 8881 18.35.3, 18.35.4 case 4, 13.1)", new[] { "EXCHANGE_ID" }, ExchangeIdFieldsAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.EXCHANGE_ID.UndefinedFlag", "EXCHANGE_ID with an undefined eia_flags bit gets NFS4ERR_INVAL (RFC 8881 18.35.3)", new[] { "EXCHANGE_ID" }, ExchangeIdUndefinedFlagAsync, new[] { "EXCHANGE_ID:NFS4ERR_INVAL" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.EXCHANGE_ID.ConfirmedFlag", "EXCHANGE_ID for a client whose record is confirmed by CREATE_SESSION returns the same client ID and sets EXCHGID4_FLAG_CONFIRMED_R (RFC 8881 18.35.3, 18.35.4 case 2)", new[] { "EXCHANGE_ID" }, ExchangeIdConfirmedFlagAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.SessionOps.NotOnlyOp", "EXCHANGE_ID, CREATE_SESSION, DESTROY_SESSION, DESTROY_CLIENTID and BIND_CONN_TO_SESSION without SEQUENCE must be the only operation: NFS4ERR_NOT_ONLY_OP (RFC 8881 18.34.3, 18.35.3, 18.36.3, 18.37.3, 18.50.3)", new[] { "EXCHANGE_ID", "CREATE_SESSION", "DESTROY_SESSION", "DESTROY_CLIENTID", "BIND_CONN_TO_SESSION" }, NotOnlyOpAsync, new[] { "EXCHANGE_ID:NFS4ERR_NOT_ONLY_OP", "CREATE_SESSION:NFS4ERR_NOT_ONLY_OP", "DESTROY_SESSION:NFS4ERR_NOT_ONLY_OP", "DESTROY_CLIENTID:NFS4ERR_NOT_ONLY_OP", "BIND_CONN_TO_SESSION:NFS4ERR_NOT_ONLY_OP" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.CREATE_SESSION.Fields", "CREATE_SESSION returns a 16-byte session ID, csr_sequence equal to csa_sequence, no flag the client did not ask for, and channel attributes no larger than requested (RFC 8881 18.36.3)", new[] { "CREATE_SESSION" }, CreateSessionFieldsAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.CREATE_SESSION.StaleClientId", "CREATE_SESSION for an unknown client ID gets NFS4ERR_STALE_CLIENTID (RFC 8881 18.36.3)", new[] { "CREATE_SESSION" }, CreateSessionStaleClientIdAsync, new[] { "CREATE_SESSION:NFS4ERR_STALE_CLIENTID" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.CREATE_SESSION.SequenceMisordered", "CREATE_SESSION with a csa_sequence that is neither the expected one nor a retry gets NFS4ERR_SEQ_MISORDERED (RFC 8881 18.36.4)", new[] { "CREATE_SESSION" }, CreateSessionMisorderedAsync, new[] { "CREATE_SESSION:NFS4ERR_SEQ_MISORDERED" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.SEQUENCE.Fields", "SEQUENCE echoes session ID, sequence ID and slot ID, and reports slot limits inside the negotiated table (RFC 8881 18.46.3)", new[] { "SEQUENCE" }, SequenceFieldsAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.SEQUENCE.Errors", "SEQUENCE gets NFS4ERR_BADSESSION for an unknown session, NFS4ERR_BADSLOT for a slot outside the table and NFS4ERR_SEQ_MISORDERED for a skipped sequence ID (RFC 8881 2.10.6.1, 18.46.3)", new[] { "SEQUENCE" }, SequenceErrorsAsync, new[] { "SEQUENCE:NFS4ERR_BADSESSION", "SEQUENCE:NFS4ERR_BADSLOT", "SEQUENCE:NFS4ERR_SEQ_MISORDERED" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.SEQUENCE.Position", "A SEQUENCE that is not the first operation gets NFS4ERR_SEQUENCE_POS (RFC 8881 18.46.3)", new[] { "SEQUENCE" }, SequencePositionAsync, new[] { "SEQUENCE:NFS4ERR_SEQUENCE_POS" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.SEQUENCE.CachedReplay", "A retried request with sa_cachethis gets the cached reply and is not executed again (RFC 8881 2.10.6.1.3, 2.10.6.2)", new[] { "SEQUENCE" }, SequenceCachedReplayAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.SEQUENCE.UncachedRetry", "A retried request without sa_cachethis gets SEQUENCE NFS4_OK and NFS4ERR_RETRY_UNCACHED_REP in the next operation; SEQUENCE itself never carries that error as the first operation (RFC 8881 2.10.6.1.3)", new[] { "SEQUENCE", "PUTROOTFH" }, SequenceUncachedRetryAsync, new[] { "PUTROOTFH:NFS4ERR_RETRY_UNCACHED_REP" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.OP_NOT_IN_SESSION", "PUTROOTFH, PUTFH, SAVEFH, LOOKUP and the RFC 7862 operations without a leading SEQUENCE get NFS4ERR_OP_NOT_IN_SESSION in their own arm (RFC 8881 2.10.6, 15.2)", NotInSessionEntries(), NotInSessionAsync, NotInSessionErrors()));
            cases.Add(ComplianceCases.Server(Protocol, "Server.DESTROY_SESSION.Lifecycle", "DESTROY_SESSION ends the session (later SEQUENCE gets NFS4ERR_BADSESSION) and a second DESTROY_SESSION gets NFS4ERR_BADSESSION (RFC 8881 18.37.3)", new[] { "DESTROY_SESSION", "SEQUENCE" }, DestroySessionAsync, new[] { "DESTROY_SESSION:NFS4ERR_BADSESSION", "SEQUENCE:NFS4ERR_BADSESSION" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.DESTROY_CLIENTID.Lifecycle", "DESTROY_CLIENTID succeeds once the client has no session, and an unknown client ID gets NFS4ERR_STALE_CLIENTID (RFC 8881 18.50.3)", new[] { "DESTROY_CLIENTID" }, DestroyClientIdAsync, new[] { "DESTROY_CLIENTID:NFS4ERR_STALE_CLIENTID" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.DESTROY_CLIENTID.Busy", "DESTROY_CLIENTID for a client ID that still has a session gets NFS4ERR_CLIENTID_BUSY (RFC 8881 18.50.3)", new[] { "DESTROY_CLIENTID" }, DestroyClientIdBusyAsync, new[] { "DESTROY_CLIENTID:NFS4ERR_CLIENTID_BUSY" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.BIND_CONN_TO_SESSION.Bind", "BIND_CONN_TO_SESSION on a new connection echoes the session, reports CDFS4_FORE for CDFC4_FORE and makes SEQUENCE usable there; an unknown session gets NFS4ERR_BADSESSION (RFC 8881 18.34.3)", new[] { "BIND_CONN_TO_SESSION" }, BindConnectionAsync, new[] { "BIND_CONN_TO_SESSION:NFS4ERR_BADSESSION" }));
        }

        private static readonly string[] NotInSessionNames = new[] { "PUTROOTFH", "PUTFH", "SAVEFH", "LOOKUP", "ALLOCATE", "DEALLOCATE", "SEEK", "READ_PLUS", "COPY", "CLONE", "IO_ADVISE" };

        private static IReadOnlyList<string> NotInSessionEntries()
        {
            return NotInSessionNames;
        }

        private static IReadOnlyList<string> NotInSessionErrors()
        {
            List<string> errors = new List<string>();
            for (int index = 0; index < NotInSessionNames.Length; index++)
            {
                errors.Add(NotInSessionNames[index] + ":NFS4ERR_OP_NOT_IN_SESSION");
            }

            return errors;
        }

        private static Task ExchangeIdFieldsAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                await using Nfs42ComplianceWireClient client = await fixture.ConnectAsync(token).ConfigureAwait(false);
                COMPOUND4res result = await client.ExchangeIdAsync("onfs-comp-v42-fields", token).ConfigureAwait(false);
                nfs_resop4[] results = Nfs42ComplianceAssert.AllOk(result, 1, "EXCHANGE_ID");
                Nfs42ComplianceAssert.Equal(nfs_opnum4.OP_EXCHANGE_ID, results[0].resop ?? nfs_opnum4.OP_ILLEGAL, "EXCHANGE_ID arm.");
                EXCHANGE_ID4resok resok = results[0].opexchange_id!.eir_resok4!;
                Nfs42ComplianceAssert.True(resok.eir_clientid is not null, "eir_clientid is present (RFC 8881 18.35.3).");
                uint flags = resok.eir_flags;
                Nfs42ComplianceAssert.Equal(Nfs42ComplianceOps.UseNonPnfs, flags & Nfs42ComplianceOps.PnfsRoleMask, "The server sets exactly the pNFS roles it has; OpenNFS is a non-pNFS server (RFC 8881 13.1, 18.35.3).");
                const uint DefinedResultFlags = 0x00000001U | 0x00000002U | 0x00000004U | 0x00000100U | 0x00070000U | ConfirmedResult;
                Nfs42ComplianceAssert.Equal(0U, flags & ~DefinedResultFlags, "eir_flags carries no undefined bit (RFC 8881 18.35.1, RFC 7862 14.1).");
                Nfs42ComplianceAssert.Equal(0U, flags & ConfirmedResult, "A new client record is unconfirmed: EXCHGID4_FLAG_CONFIRMED_R is clear (RFC 8881 18.35.3, case 1).");
                Nfs42ComplianceAssert.Equal(state_protect_how4.SP4_NONE, resok.eir_state_protect?.spr_how ?? state_protect_how4.SP4_SSV, "SP4_NONE requested, SP4_NONE returned (RFC 8881 18.35.3).");
                Nfs42ComplianceAssert.True(resok.eir_server_owner?.so_major_id is { Length: > 0 and <= 1024 }, "so_major_id is a non-empty opaque of at most NFS4_OPAQUE_LIMIT bytes (RFC 8881 2.5, 18.35.3).");
                Nfs42ComplianceAssert.True(resok.eir_server_scope is { Length: > 0 and <= 1024 }, "eir_server_scope is a non-empty opaque of at most NFS4_OPAQUE_LIMIT bytes (RFC 8881 2.10.4).");
                Nfs42ComplianceAssert.True((resok.eir_server_impl_id?.Length ?? 0) <= 1, "eir_server_impl_id has at most one element (RFC 8881 18.35.1).");

                COMPOUND4res again = await client.ExchangeIdAsync("onfs-comp-v42-fields", token).ConfigureAwait(false);
                nfs_resop4[] againResults = Nfs42ComplianceAssert.AllOk(again, 1, "EXCHANGE_ID retry");
                EXCHANGE_ID4resok againResok = againResults[0].opexchange_id!.eir_resok4!;
                Nfs42ComplianceAssert.True(againResok.eir_clientid!.Value != resok.eir_clientid!.Value, "EXCHANGE_ID again on an unconfirmed record deletes it and returns a new client ID (RFC 8881 18.35.4, case 4).");
                Nfs42ComplianceAssert.Equal(0U, againResok.eir_flags & ConfirmedResult, "The replacement record is unconfirmed: EXCHGID4_FLAG_CONFIRMED_R is clear (RFC 8881 18.35.4, case 4).");
            }, cancellationToken);
        }

        private static Task ExchangeIdUndefinedFlagAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                await using Nfs42ComplianceWireClient client = await fixture.ConnectAsync(token).ConfigureAwait(false);
                uint[] undefinedBits = new uint[] { 0x00000008U, 0x00000800U, 0x00080000U, 0x20000000U };
                for (int index = 0; index < undefinedBits.Length; index++)
                {
                    COMPOUND4res result = await client.SendAsync(token, Nfs42ComplianceOps.ExchangeId(Encoding.UTF8.GetBytes("onfs-comp-v42-flags"), new byte[8], Nfs42ComplianceOps.UseNonPnfs | undefinedBits[index])).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 1, nfs_opnum4.OP_EXCHANGE_ID, nfsstat4.NFS4ERR_INVAL, "RFC 8881 18.35.3, eia_flags bit 0x" + undefinedBits[index].ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
                }
            }, cancellationToken);
        }

        private static Task ExchangeIdConfirmedFlagAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                await using Nfs42ComplianceWireClient client = await fixture.ConnectAsync(token).ConfigureAwait(false);
                await client.EstablishAsync("onfs-comp-v42-confirmed", token).ConfigureAwait(false);
                ulong confirmedClientId = client.ClientId;
                COMPOUND4res again = await client.ExchangeIdAsync("onfs-comp-v42-confirmed", token).ConfigureAwait(false);
                nfs_resop4[] results = Nfs42ComplianceAssert.AllOk(again, 1, "EXCHANGE_ID after CREATE_SESSION");
                Nfs42ComplianceAssert.Equal(confirmedClientId, results[0].opexchange_id!.eir_resok4!.eir_clientid!.Value, "The same owner and verifier on a confirmed record get the same client ID (RFC 8881 18.35.4, case 2).");
                Nfs42ComplianceAssert.Equal(ConfirmedResult, results[0].opexchange_id!.eir_resok4!.eir_flags & ConfirmedResult, "A confirmed client record sets EXCHGID4_FLAG_CONFIRMED_R (RFC 8881 18.35.3).");
            }, cancellationToken);
        }

        private static Task NotOnlyOpAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                byte[] sessionId = fixture.Client.SessionId;
                nfs_argop4[] operations = new nfs_argop4[]
                {
                    Nfs42ComplianceOps.ExchangeId(Encoding.UTF8.GetBytes("onfs-comp-v42-notonly"), new byte[8], Nfs42ComplianceOps.UseNonPnfs),
                    Nfs42ComplianceOps.CreateSession(fixture.Client.ClientId, fixture.Client.ExchangeSequence + 1U),
                    Nfs42ComplianceOps.DestroySession(sessionId),
                    Nfs42ComplianceOps.DestroyClientId(fixture.Client.ClientId),
                    Nfs42ComplianceOps.BindConnection(sessionId, channel_dir_from_client4.CDFC4_FORE),
                };
                for (int index = 0; index < operations.Length; index++)
                {
                    COMPOUND4res result = await fixture.Client.SendAsync(token, operations[index], Nfs42ComplianceOps.PutRootFh()).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 1, operations[index].argop!.Value, nfsstat4.NFS4ERR_NOT_ONLY_OP, "RFC 8881 18.34.3 to 18.50.3, " + operations[index].argop + " followed by PUTROOTFH");
                }

                // Nothing above ran: the session still works.
                Nfs42ComplianceAssert.AllOk(await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutRootFh()).ConfigureAwait(false), 2, "SEQUENCE, PUTROOTFH after the rejected requests");
            }, cancellationToken);
        }

        private static Task CreateSessionFieldsAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                await using Nfs42ComplianceWireClient client = await fixture.ConnectAsync(token).ConfigureAwait(false);
                await client.ExchangeIdAsync("onfs-comp-v42-session", token).ConfigureAwait(false);
                uint sequence = client.ExchangeSequence;
                COMPOUND4res result = await client.CreateSessionAsync(token).ConfigureAwait(false);
                nfs_resop4[] results = Nfs42ComplianceAssert.AllOk(result, 1, "CREATE_SESSION");
                CREATE_SESSION4resok resok = results[0].opcreate_session!.csr_resok4!;
                Nfs42ComplianceAssert.Equal(16, resok.csr_sessionid?.Value?.Length ?? 0, "sessionid4 is NFS4_SESSIONID_SIZE (16) bytes (RFC 8881 18.36.1).");
                Nfs42ComplianceAssert.Equal(sequence, resok.csr_sequence?.Value ?? uint.MaxValue, "csr_sequence equals csa_sequence (RFC 8881 18.36.3).");
                Nfs42ComplianceAssert.Equal(0U, resok.csr_flags & ~(PersistFlag | BackChannelFlag | RdmaFlag), "csr_flags carries no undefined bit (RFC 8881 18.36.3).");
                Nfs42ComplianceAssert.Equal(0U, resok.csr_flags & (BackChannelFlag | RdmaFlag), "CONN_BACK_CHAN and CONN_RDMA were not requested and are not set (RFC 8881 18.36.3).");
                channel_attrs4 requested = Nfs42ComplianceOps.Channel(8U);
                channel_attrs4 fore = resok.csr_fore_chan_attrs!;
                Nfs42ComplianceAssert.True(fore.ca_headerpadsize!.Value <= requested.ca_headerpadsize!.Value, "ca_headerpadsize is no larger than requested (RFC 8881 18.36.3).");
                Nfs42ComplianceAssert.True(fore.ca_maxrequestsize!.Value <= requested.ca_maxrequestsize!.Value && fore.ca_maxrequestsize.Value > 0U, "ca_maxrequestsize is positive and no larger than requested (RFC 8881 18.36.3).");
                Nfs42ComplianceAssert.True(fore.ca_maxresponsesize!.Value <= requested.ca_maxresponsesize!.Value && fore.ca_maxresponsesize.Value > 0U, "ca_maxresponsesize is positive and no larger than requested (RFC 8881 18.36.3).");
                Nfs42ComplianceAssert.True(fore.ca_maxresponsesize_cached!.Value <= requested.ca_maxresponsesize_cached!.Value, "ca_maxresponsesize_cached is no larger than requested (RFC 8881 18.36.3).");
                Nfs42ComplianceAssert.True(fore.ca_maxoperations!.Value <= requested.ca_maxoperations!.Value && fore.ca_maxoperations.Value > 0U, "ca_maxoperations is positive and no larger than requested (RFC 8881 18.36.3).");
                Nfs42ComplianceAssert.True(fore.ca_maxrequests!.Value <= requested.ca_maxrequests!.Value && fore.ca_maxrequests.Value > 0U, "ca_maxrequests is positive and no larger than requested (RFC 8881 18.36.3).");
                Nfs42ComplianceAssert.True((fore.ca_rdma_ird?.Length ?? 0) <= 1, "ca_rdma_ird has at most one element (RFC 8881 18.36.1).");
                Nfs42ComplianceAssert.True(resok.csr_back_chan_attrs is not null, "csr_back_chan_attrs is present (RFC 8881 18.36.2).");
                Nfs42ComplianceAssert.AllOk(await client.SendInSessionAsync(token, Nfs42ComplianceOps.PutRootFh()).ConfigureAwait(false), 2, "SEQUENCE on the new session");
            }, cancellationToken);
        }

        private static Task CreateSessionStaleClientIdAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                COMPOUND4res result = await fixture.Client.SendAsync(token, Nfs42ComplianceOps.CreateSession(0x0123456789ABCDEFUL, 1U)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(result, 1, nfs_opnum4.OP_CREATE_SESSION, nfsstat4.NFS4ERR_STALE_CLIENTID, "RFC 8881 18.36.3");
            }, cancellationToken);
        }

        private static Task CreateSessionMisorderedAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                await using Nfs42ComplianceWireClient client = await fixture.ConnectAsync(token).ConfigureAwait(false);
                await client.ExchangeIdAsync("onfs-comp-v42-misordered", token).ConfigureAwait(false);
                COMPOUND4res result = await client.SendAsync(token, Nfs42ComplianceOps.CreateSession(client.ClientId, client.ExchangeSequence + 5U)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(result, 1, nfs_opnum4.OP_CREATE_SESSION, nfsstat4.NFS4ERR_SEQ_MISORDERED, "RFC 8881 18.36.4");
            }, cancellationToken);
        }

        private static Task SequenceFieldsAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                uint maxRequests = fixture.Client.SessionResult!.csr_fore_chan_attrs!.ca_maxrequests!.Value;
                COMPOUND4res result = await fixture.Client.SendAsync(token, fixture.Client.NextSequence(0U, false)).ConfigureAwait(false);
                nfs_resop4[] results = Nfs42ComplianceAssert.AllOk(result, 1, "SEQUENCE");
                SEQUENCE4resok resok = results[0].opsequence!.sr_resok4!;
                Nfs42ComplianceAssert.Bytes(fixture.Client.SessionId, resok.sr_sessionid?.Value ?? Array.Empty<byte>(), "sr_sessionid echoes sa_sessionid (RFC 8881 18.46.3).");
                Nfs42ComplianceAssert.Equal(fixture.Client.CurrentSlotSequence(0U), resok.sr_sequenceid?.Value ?? 0U, "sr_sequenceid echoes sa_sequenceid (RFC 8881 18.46.3).");
                Nfs42ComplianceAssert.Equal(0U, resok.sr_slotid?.Value ?? uint.MaxValue, "sr_slotid echoes sa_slotid (RFC 8881 18.46.3).");
                Nfs42ComplianceAssert.True(resok.sr_highest_slotid!.Value < maxRequests, "sr_highest_slotid is inside the negotiated slot table (RFC 8881 18.46.3).");
                Nfs42ComplianceAssert.True(resok.sr_target_highest_slotid!.Value < maxRequests, "sr_target_highest_slotid is inside the negotiated slot table (RFC 8881 18.46.3).");
                Nfs42ComplianceAssert.Equal(0U, resok.sr_status_flags & ~0x3FFFU, "sr_status_flags carries no undefined bit (RFC 8881 18.46.3).");

                // The slot sequence advances by one per request (RFC 8881 2.10.6.1).
                Nfs42ComplianceAssert.AllOk(await fixture.Client.SendAsync(token, fixture.Client.NextSequence(0U, false)).ConfigureAwait(false), 1, "second SEQUENCE");
                if (maxRequests > 1U)
                {
                    Nfs42ComplianceAssert.AllOk(await fixture.Client.SendAsync(token, fixture.Client.NextSequence(maxRequests - 1U, false)).ConfigureAwait(false), 1, "SEQUENCE on the highest slot");
                }
            }, cancellationToken);
        }

        private static Task SequenceErrorsAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                byte[] unknown = new byte[16];
                unknown[0] = 0xEE;
                COMPOUND4res badSession = await fixture.Client.SendAsync(token, Nfs42ComplianceOps.Sequence(unknown, 0U, 1U, 0U, false), Nfs42ComplianceOps.PutRootFh()).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(badSession, 1, nfs_opnum4.OP_SEQUENCE, nfsstat4.NFS4ERR_BADSESSION, "RFC 8881 18.46.3, unknown session");

                uint maxRequests = fixture.Client.SessionResult!.csr_fore_chan_attrs!.ca_maxrequests!.Value;
                COMPOUND4res badSlot = await fixture.Client.SendAsync(token, Nfs42ComplianceOps.Sequence(fixture.Client.SessionId, maxRequests + 10U, 1U, maxRequests + 10U, false)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(badSlot, 1, nfs_opnum4.OP_SEQUENCE, nfsstat4.NFS4ERR_BADSLOT, "RFC 8881 2.10.6.1, slot outside the table");

                COMPOUND4res misordered = await fixture.Client.SendAsync(token, Nfs42ComplianceOps.Sequence(fixture.Client.SessionId, 0U, fixture.Client.CurrentSlotSequence(0U) + 2U, 0U, false)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(misordered, 1, nfs_opnum4.OP_SEQUENCE, nfsstat4.NFS4ERR_SEQ_MISORDERED, "RFC 8881 2.10.6.1, sequence ID skipped");
            }, cancellationToken);
        }

        private static Task SequencePositionAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                nfs_argop4 first = fixture.Client.NextSequence(0U, false);
                nfs_argop4 second = Nfs42ComplianceOps.Sequence(fixture.Client.SessionId, 1U, 1U, 1U, false);
                COMPOUND4res result = await fixture.Client.SendAsync(token, first, Nfs42ComplianceOps.PutRootFh(), second).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(result, 3, nfs_opnum4.OP_SEQUENCE, nfsstat4.NFS4ERR_SEQUENCE_POS, "RFC 8881 18.46.3, SEQUENCE as the third operation");
            }, cancellationToken);
        }

        private static Task SequenceCachedReplayAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                // ALLOCATE extends the file; executing the retry again would be observable through the host's call log.
                nfs_argop4 sequence = fixture.Client.NextSequence(0U, true);
                nfs_argop4 putFh = Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle);
                nfs_argop4 allocate = Nfs42ComplianceOps.Allocate(0UL, 64UL);
                COMPOUND4res original = await fixture.Client.SendAsync(token, sequence, putFh, allocate).ConfigureAwait(false);
                Nfs42ComplianceAssert.AllOk(original, 3, "SEQUENCE(cachethis), PUTFH, ALLOCATE");
                int callsAfterOriginal = fixture.Server.Host!.Calls.Count;

                COMPOUND4res retry = await fixture.Client.SendAsync(token, sequence, putFh, allocate).ConfigureAwait(false);
                Nfs42ComplianceAssert.Bytes(Nfs42ComplianceCodec.Encode(original), Nfs42ComplianceCodec.Encode(retry), "The retry gets the cached reply (RFC 8881 2.10.6.1.3).");
                Nfs42ComplianceAssert.Equal(callsAfterOriginal, fixture.Server.Host!.Calls.Count, "The retry is not executed again (RFC 8881 2.10.6.2).");
            }, cancellationToken);
        }

        private static Task SequenceUncachedRetryAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                nfs_argop4 sequence = fixture.Client.NextSequence(0U, false);
                Nfs42ComplianceAssert.AllOk(await fixture.Client.SendAsync(token, sequence, Nfs42ComplianceOps.PutRootFh()).ConfigureAwait(false), 2, "SEQUENCE, PUTROOTFH");
                COMPOUND4res retry = await fixture.Client.SendAsync(token, sequence, Nfs42ComplianceOps.PutRootFh()).ConfigureAwait(false);
                Nfs42ComplianceAssert.Equal(nfsstat4.NFS4_OK, Nfs42ComplianceStatus.Of(retry.resarray![0]), "SEQUENCE as the first operation MUST NOT return NFS4ERR_RETRY_UNCACHED_REP (RFC 8881 2.10.6.1.3).");
                Nfs42ComplianceAssert.Last(retry, 2, nfs_opnum4.OP_PUTROOTFH, nfsstat4.NFS4ERR_RETRY_UNCACHED_REP, "RFC 8881 2.10.6.1.3, uncached retry");
            }, cancellationToken);
        }

        private static Task NotInSessionAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                nfs_argop4[] operations = new nfs_argop4[]
                {
                    Nfs42ComplianceOps.PutRootFh(),
                    Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle),
                    Nfs42ComplianceOps.SaveFh(),
                    Nfs42ComplianceOps.Lookup("file"),
                    Nfs42ComplianceOps.Allocate(0UL, 1UL),
                    Nfs42ComplianceOps.Deallocate(0UL, 1UL),
                    Nfs42ComplianceOps.Seek(0UL, data_content4.NFS4_CONTENT_DATA),
                    Nfs42ComplianceOps.ReadPlus(0UL, 4U),
                    Nfs42ComplianceOps.Copy(0UL, 0UL, 1UL, false, true, Array.Empty<netloc4>()),
                    Nfs42ComplianceOps.Clone(0UL, 0UL, 1UL),
                    Nfs42ComplianceOps.IoAdvise(0UL, 1UL, 1U),
                };
                for (int index = 0; index < operations.Length; index++)
                {
                    COMPOUND4res result = await fixture.Client.SendAsync(token, operations[index]).ConfigureAwait(false);
                    Nfs42ComplianceAssert.Last(result, 1, operations[index].argop!.Value, nfsstat4.NFS4ERR_OP_NOT_IN_SESSION, "RFC 8881 2.10.6, " + operations[index].argop + " first");
                }
            }, cancellationToken);
        }

        private static Task DestroySessionAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                byte[] sessionId = fixture.Client.SessionId;
                Nfs42ComplianceAssert.AllOk(await fixture.Client.SendAsync(token, Nfs42ComplianceOps.DestroySession(sessionId)).ConfigureAwait(false), 1, "DESTROY_SESSION");
                COMPOUND4res sequence = await fixture.Client.SendAsync(token, fixture.Client.NextSequence(0U, false)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(sequence, 1, nfs_opnum4.OP_SEQUENCE, nfsstat4.NFS4ERR_BADSESSION, "RFC 8881 18.37.3, SEQUENCE on a destroyed session");
                COMPOUND4res again = await fixture.Client.SendAsync(token, Nfs42ComplianceOps.DestroySession(sessionId)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(again, 1, nfs_opnum4.OP_DESTROY_SESSION, nfsstat4.NFS4ERR_BADSESSION, "RFC 8881 18.37.3, second DESTROY_SESSION");
            }, cancellationToken);
        }

        private static Task DestroyClientIdAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                await using Nfs42ComplianceWireClient client = await fixture.ConnectAsync(token).ConfigureAwait(false);
                await client.ExchangeIdAsync("onfs-comp-v42-destroy", token).ConfigureAwait(false);
                ulong clientId = client.ClientId;
                Nfs42ComplianceAssert.AllOk(await client.SendAsync(token, Nfs42ComplianceOps.DestroyClientId(clientId)).ConfigureAwait(false), 1, "DESTROY_CLIENTID of a client without sessions");
                COMPOUND4res again = await client.SendAsync(token, Nfs42ComplianceOps.DestroyClientId(clientId)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(again, 1, nfs_opnum4.OP_DESTROY_CLIENTID, nfsstat4.NFS4ERR_STALE_CLIENTID, "RFC 8881 18.50.3, destroyed client ID");
                COMPOUND4res session = await client.SendAsync(token, Nfs42ComplianceOps.CreateSession(clientId, client.ExchangeSequence)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(session, 1, nfs_opnum4.OP_CREATE_SESSION, nfsstat4.NFS4ERR_STALE_CLIENTID, "RFC 8881 18.36.3, CREATE_SESSION for a destroyed client ID");
            }, cancellationToken);
        }

        private static Task DestroyClientIdBusyAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                COMPOUND4res busy = await fixture.Client.SendAsync(token, Nfs42ComplianceOps.DestroyClientId(fixture.Client.ClientId)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(busy, 1, nfs_opnum4.OP_DESTROY_CLIENTID, nfsstat4.NFS4ERR_CLIENTID_BUSY, "RFC 8881 18.50.3, client ID with a session");
                Nfs42ComplianceAssert.AllOk(await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutRootFh()).ConfigureAwait(false), 2, "the session survives the refused DESTROY_CLIENTID");
            }, cancellationToken);
        }

        private static Task BindConnectionAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                await using Nfs42ComplianceWireClient second = await fixture.ConnectAsync(token).ConfigureAwait(false);
                COMPOUND4res bound = await second.SendAsync(token, Nfs42ComplianceOps.BindConnection(fixture.Client.SessionId, channel_dir_from_client4.CDFC4_FORE)).ConfigureAwait(false);
                nfs_resop4[] results = Nfs42ComplianceAssert.AllOk(bound, 1, "BIND_CONN_TO_SESSION");
                BIND_CONN_TO_SESSION4resok resok = results[0].opbind_conn_to_session!.bctsr_resok4!;
                Nfs42ComplianceAssert.Bytes(fixture.Client.SessionId, resok.bctsr_sessid?.Value ?? Array.Empty<byte>(), "bctsr_sessid echoes bctsa_sessid (RFC 8881 18.34.3).");
                Nfs42ComplianceAssert.Equal(channel_dir_from_server4.CDFS4_FORE, resok.bctsr_dir ?? channel_dir_from_server4.CDFS4_BOTH, "CDFC4_FORE binds the fore channel only (RFC 8881 18.34.3).");
                Nfs42ComplianceAssert.True(!resok.bctsr_use_conn_in_rdma_mode, "RDMA mode was not requested (RFC 8881 18.34.3).");

                COMPOUND4res sequence = await second.SendAsync(token, fixture.Client.NextSequence(0U, false), Nfs42ComplianceOps.PutRootFh()).ConfigureAwait(false);
                Nfs42ComplianceAssert.AllOk(sequence, 2, "SEQUENCE on the bound connection");

                byte[] unknown = new byte[16];
                unknown[15] = 0x5A;
                COMPOUND4res badSession = await second.SendAsync(token, Nfs42ComplianceOps.BindConnection(unknown, channel_dir_from_client4.CDFC4_FORE)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(badSession, 1, nfs_opnum4.OP_BIND_CONN_TO_SESSION, nfsstat4.NFS4ERR_BADSESSION, "RFC 8881 18.34.3, unknown session");
            }, cancellationToken);
        }
    }
}
