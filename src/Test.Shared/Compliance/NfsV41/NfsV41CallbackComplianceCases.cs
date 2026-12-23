namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client.Sessions;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 client callback compliance cases: a server-side peer sends CB_NULL and CB_COMPOUND requests over TCP to
    /// the client's <see cref="Nfs41CallbackChannelHost"/> and <see cref="OpenNfsV41CallbackDispatcher"/> (RFC 8881
    /// Sections 16 and 20): procedure rules, CB_SEQUENCE slot rules, the implemented callbacks and NFS4ERR_NOTSUPP for
    /// every callback the client declines.
    /// </summary>
    internal static class NfsV41CallbackComplianceCases
    {
        private const uint CallbackProgram = 0x40000123U;

        private static readonly string[] _Declined = new[]
        {
            "CB_LAYOUTRECALL", "CB_NOTIFY", "CB_PUSH_DELEG", "CB_RECALLABLE_OBJ_AVAIL", "CB_RECALL_SLOT", "CB_WANTS_CANCELLED", "CB_NOTIFY_LOCK", "CB_NOTIFY_DEVICEID",
        };

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            List<string> declinedErrors = _Declined.Select(name => name + ":NFS4ERR_NOTSUPP").ToList();
            return new List<TestCaseDescriptor>
            {
                Case("Callback.CB_NULL", "RFC 8881 16.1 (callback program), RFC 5531 9: CB_NULL is accepted with a void result; with arguments it is GARBAGE_ARGS; another program is PROG_UNAVAIL, another version PROG_MISMATCH, an undefined procedure PROC_UNAVAIL", new[] { "CB_NULL" }, null, CallbackNullAsync),
                Case("Callback.CB_COMPOUND", "RFC 8881 20.2 (CB_COMPOUND): the tag is echoed, minor version 2 is NFS4ERR_MINOR_VERS_MISMATCH with no results, a first operation other than CB_SEQUENCE NFS4ERR_OP_NOT_IN_SESSION, and the first failure ends the COMPOUND", new[] { "CB_COMPOUND" }, new[] { "CB_COMPOUND:NFS4ERR_MINOR_VERS_MISMATCH", "CB_COMPOUND:NFS4ERR_OP_NOT_IN_SESSION" }, CallbackCompoundAsync),
                Case("Callback.CB_SEQUENCE", "RFC 8881 20.9.3, 2.10.6.1: CB_SEQUENCE echoes session, sequence and slot and reports the client's slot table; another session is NFS4ERR_BADSESSION, a slot beyond the table NFS4ERR_BADSLOT, a sequence ID neither next nor last NFS4ERR_SEQ_MISORDERED, an uncached retry NFS4ERR_RETRY_UNCACHED_REP, a cached retry the same reply without running the callback again, CB_SEQUENCE not first NFS4ERR_SEQUENCE_POS", new[] { "CB_SEQUENCE" }, new[] { "CB_SEQUENCE:NFS4ERR_BADSESSION", "CB_SEQUENCE:NFS4ERR_BADSLOT", "CB_SEQUENCE:NFS4ERR_SEQ_MISORDERED", "CB_SEQUENCE:NFS4ERR_RETRY_UNCACHED_REP", "CB_SEQUENCE:NFS4ERR_SEQUENCE_POS" }, CallbackSequenceAsync),
                Case("Callback.Implemented", "RFC 8881 20.1, 20.2, 20.6: CB_GETATTR, CB_RECALL and CB_RECALL_ANY reach the handler with their arguments and return its result; without a handler override they are NFS4ERR_NOTSUPP in their own result", new[] { "CB_GETATTR", "CB_RECALL", "CB_RECALL_ANY" }, null, CallbackImplementedAsync),
                Case("Callback.CB_ILLEGAL", "RFC 8881 20.13, 15.2: an undefined callback operation number and CB_ILLEGAL itself get a CB_ILLEGAL result with NFS4ERR_OP_ILLEGAL", new[] { "CB_ILLEGAL" }, new[] { "CB_ILLEGAL:NFS4ERR_OP_ILLEGAL" }, CallbackIllegalAsync),
                Case("Callback.DeclinedNotSupp", "RFC 8881 Section 17: every callback operation the client does not implement is NFS4ERR_NOTSUPP in its own result type", _Declined, declinedErrors.ToArray(), CallbackDeclinedAsync),
            };
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, string[] entries, string[]? errors, Func<CancellationToken, Task> body)
        {
            return ComplianceCases.Client(ComplianceProtocol.NfsV41, caseId, displayName, entries, body, errors);
        }

        private static byte[] SessionId()
        {
            return Enumerable.Range(1, 16).Select(value => (byte)value).ToArray();
        }

        private static nfs_cb_argop4 Sequence(byte[] sessionId, uint slot, uint sequence, bool cacheThis)
        {
            return new nfs_cb_argop4
            {
                argop = (uint)nfs_cb_opnum4.OP_CB_SEQUENCE,
                opcbsequence = new CB_SEQUENCE4args
                {
                    csa_sessionid = new sessionid4 { Value = sessionId },
                    csa_sequenceid = new sequenceid4 { Value = sequence },
                    csa_slotid = new slotid4 { Value = slot },
                    csa_highest_slotid = new slotid4 { Value = slot },
                    csa_cachethis = cacheThis,
                    csa_referring_call_lists = Array.Empty<referring_call_list4>(),
                },
            };
        }

        private static byte[] Compound(string tag, uint minorVersion, params nfs_cb_argop4[] operations)
        {
            CB_COMPOUND4args arguments = new CB_COMPOUND4args
            {
                tag = new utf8str_cs { Value = new utf8string { Value = Encoding.UTF8.GetBytes(tag) } },
                minorversion = minorVersion,
                callback_ident = 0U,
                argarray = operations,
            };
            XdrWriter writer = new XdrWriter();
            arguments.WriteTo(writer);
            return writer.ToArray();
        }

        private static async Task<RpcMessageEnvelope> CallAsync(RawRpcTestConnection connection, uint program, uint version, uint procedure, byte[] payload, CancellationToken cancellationToken)
        {
            uint xid = (uint)Random.Shared.Next(1, int.MaxValue);
            RpcMessageEnvelope reply = await connection.CallAsync(
                RpcMessageFactory.CreateCall(xid, program, version, procedure, RpcAuthenticationCodec.CreateNone(), RpcAuthenticationCodec.CreateNone(), payload),
                cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(reply.Header.xid == xid, "The reply carries the call's xid.");
            return reply;
        }

        private static accept_stat? Accept(RpcMessageEnvelope reply)
        {
            return reply.Header.body?.rbody?.areply?.reply_data?.stat;
        }

        private static async Task<CB_COMPOUND4res> CompoundAsync(RawRpcTestConnection connection, byte[] payload, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await CallAsync(connection, CallbackProgram, 1U, 1U, payload, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(Accept(reply) == accept_stat.SUCCESS, "CB_COMPOUND is accepted, got " + Accept(reply) + ".");
            XdrReader reader = new XdrReader(reply.ProcedurePayload);
            CB_COMPOUND4res result = CB_COMPOUND4res.ReadFrom(reader);
            reader.EnsureFullyConsumed();
            return result;
        }

        private static async Task CallbackNullAsync(CancellationToken cancellationToken)
        {
            OpenNfsV41CallbackDispatcher dispatcher = new OpenNfsV41CallbackDispatcher(SessionId(), 2, new NfsV41RecordingCallbackHandler());
            await using Nfs41CallbackChannelHost host = Nfs41CallbackChannelHost.Start(dispatcher, CallbackProgram);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(host.CallbackPort, cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope ok = await CallAsync(connection, CallbackProgram, 1U, 0U, Array.Empty<byte>(), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(Accept(ok) == accept_stat.SUCCESS && ok.ProcedurePayload.Length == 0, "CB_NULL is SUCCESS with a void result.");
            Nfs41WireAssert.True(Accept(await CallAsync(connection, CallbackProgram, 1U, 0U, new byte[] { 0, 0, 0, 1 }, cancellationToken).ConfigureAwait(false)) == accept_stat.GARBAGE_ARGS, "CB_NULL with arguments is GARBAGE_ARGS.");
            Nfs41WireAssert.True(Accept(await CallAsync(connection, CallbackProgram + 1U, 1U, 0U, Array.Empty<byte>(), cancellationToken).ConfigureAwait(false)) == accept_stat.PROG_UNAVAIL, "Another program is PROG_UNAVAIL.");
            Nfs41WireAssert.True(Accept(await CallAsync(connection, CallbackProgram, 4U, 0U, Array.Empty<byte>(), cancellationToken).ConfigureAwait(false)) == accept_stat.PROG_MISMATCH, "Another version is PROG_MISMATCH.");
            Nfs41WireAssert.True(Accept(await CallAsync(connection, CallbackProgram, 1U, 7U, Array.Empty<byte>(), cancellationToken).ConfigureAwait(false)) == accept_stat.PROC_UNAVAIL, "An undefined procedure is PROC_UNAVAIL.");
        }

        private static async Task CallbackCompoundAsync(CancellationToken cancellationToken)
        {
            byte[] session = SessionId();
            OpenNfsV41CallbackDispatcher dispatcher = new OpenNfsV41CallbackDispatcher(session, 2, new NfsV41RecordingCallbackHandler { RecallStatus = nfsstat4.NFS4ERR_BADHANDLE });
            await using Nfs41CallbackChannelHost host = Nfs41CallbackChannelHost.Start(dispatcher, CallbackProgram);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(host.CallbackPort, cancellationToken).ConfigureAwait(false);

            CB_COMPOUND4res mismatch = await CompoundAsync(connection, Compound("vers", 2U, Sequence(session, 0, 1, false)), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(mismatch.status == nfsstat4.NFS4ERR_MINOR_VERS_MISMATCH && (mismatch.resarray?.Length ?? 0) == 0, "Minor version 2 is NFS4ERR_MINOR_VERS_MISMATCH with no results.");
            Nfs41WireAssert.True(Encoding.UTF8.GetString(mismatch.tag!.Value!.Value!) == "vers", "The tag is echoed.");

            CB_COMPOUND4res outside = await CompoundAsync(connection, Compound("outside", 1U, NfsV41ComplianceSamples.CallbackArguments("CB_RECALL_ANY")), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(outside.status == nfsstat4.NFS4ERR_OP_NOT_IN_SESSION, "A CB_COMPOUND that does not start with CB_SEQUENCE is NFS4ERR_OP_NOT_IN_SESSION, got " + outside.status + ".");

            CB_COMPOUND4res empty = await CompoundAsync(connection, Compound("empty", 1U), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(empty.status == nfsstat4.NFS4ERR_OP_NOT_IN_SESSION, "An empty CB_COMPOUND has no CB_SEQUENCE: NFS4ERR_OP_NOT_IN_SESSION, got " + empty.status + ".");

            CB_COMPOUND4res stop = await CompoundAsync(connection, Compound("stop", 1U, Sequence(session, 0, 1, false), Recall(), Recall()), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(stop.status == nfsstat4.NFS4ERR_BADHANDLE && stop.resarray!.Length == 2, "The first failing callback ends the CB_COMPOUND with its status.");
            Nfs41WireAssert.True(Encoding.UTF8.GetString(stop.tag!.Value!.Value!) == "stop", "The tag is echoed.");
        }

        private static nfs_cb_argop4 Recall()
        {
            return new nfs_cb_argop4
            {
                argop = (uint)nfs_cb_opnum4.OP_CB_RECALL,
                opcbrecall = new CB_RECALL4args { stateid = Nfs41WireOps.StateId(1U, new byte[12]), truncate = true, fh = new nfs_fh4 { Value = new byte[] { 9, 9, 9, 9 } } },
            };
        }

        private static async Task CallbackSequenceAsync(CancellationToken cancellationToken)
        {
            byte[] session = SessionId();
            NfsV41RecordingCallbackHandler handler = new NfsV41RecordingCallbackHandler();
            OpenNfsV41CallbackDispatcher dispatcher = new OpenNfsV41CallbackDispatcher(session, 2, handler);
            await using Nfs41CallbackChannelHost host = Nfs41CallbackChannelHost.Start(dispatcher, CallbackProgram);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(host.CallbackPort, cancellationToken).ConfigureAwait(false);

            CB_COMPOUND4res first = await CompoundAsync(connection, Compound("seq", 1U, Sequence(session, 1, 1, true), Recall()), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(first.status == nfsstat4.NFS4_OK, "CB_SEQUENCE, CB_RECALL succeeds, got " + first.status + ".");
            CB_SEQUENCE4resok resok = first.resarray![0].opcbsequence!.csr_resok4!;
            Nfs41WireAssert.True(resok.csr_sessionid!.Value!.SequenceEqual(session) && resok.csr_sequenceid!.Value == 1U && resok.csr_slotid!.Value == 1U, "CB_SEQUENCE echoes session, sequence ID and slot.");
            Nfs41WireAssert.True(resok.csr_highest_slotid!.Value == 1U && resok.csr_target_highest_slotid!.Value <= 1U, "csr_highest_slotid is the client's highest slot (table of 2).");
            Nfs41WireAssert.True(handler.Recalls == 1, "The recall ran once.");

            CB_COMPOUND4res replay = await CompoundAsync(connection, Compound("seq", 1U, Sequence(session, 1, 1, true), Recall()), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(replay.status == nfsstat4.NFS4_OK && replay.resarray!.Length == 2, "A retry of a cached CB_COMPOUND returns the cached reply.");
            Nfs41WireAssert.True(handler.Recalls == 1, "2.10.6.1.3: the retry must not run the recall again, it ran " + handler.Recalls + " times.");

            CB_COMPOUND4res uncachedFirst = await CompoundAsync(connection, Compound("unc", 1U, Sequence(session, 0, 1, false), Recall()), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(uncachedFirst.status == nfsstat4.NFS4_OK, "CB_COMPOUND on slot 0 succeeds.");
            CB_COMPOUND4res uncached = await CompoundAsync(connection, Compound("unc", 1U, Sequence(session, 0, 1, false), Recall()), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(uncached.status == nfsstat4.NFS4ERR_RETRY_UNCACHED_REP, "A retry of an uncached request is NFS4ERR_RETRY_UNCACHED_REP, got " + uncached.status + ".");

            CB_COMPOUND4res misordered = await CompoundAsync(connection, Compound("mis", 1U, Sequence(session, 0, 5, false)), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(misordered.status == nfsstat4.NFS4ERR_SEQ_MISORDERED && misordered.resarray![0].opcbsequence!.csr_status == nfsstat4.NFS4ERR_SEQ_MISORDERED, "A sequence ID neither next nor last is NFS4ERR_SEQ_MISORDERED, got " + misordered.status + ".");
            CB_COMPOUND4res badSlot = await CompoundAsync(connection, Compound("slot", 1U, Sequence(session, 9, 1, false)), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(badSlot.status == nfsstat4.NFS4ERR_BADSLOT, "A slot beyond the table is NFS4ERR_BADSLOT, got " + badSlot.status + ".");
            CB_COMPOUND4res badSession = await CompoundAsync(connection, Compound("sess", 1U, Sequence(new byte[16], 0, 2, false)), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(badSession.status == nfsstat4.NFS4ERR_BADSESSION, "Another session is NFS4ERR_BADSESSION, got " + badSession.status + ".");
            CB_COMPOUND4res position = await CompoundAsync(connection, Compound("pos", 1U, Sequence(session, 0, 2, false), Sequence(session, 1, 2, false)), cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(position.status == nfsstat4.NFS4ERR_SEQUENCE_POS && position.resarray!.Length == 2 && position.resarray[1].resop == (uint)nfs_cb_opnum4.OP_CB_SEQUENCE, "A second CB_SEQUENCE is NFS4ERR_SEQUENCE_POS in its own result, got " + position.status + ".");
        }

        private static async Task CallbackImplementedAsync(CancellationToken cancellationToken)
        {
            byte[] session = SessionId();
            NfsV41RecordingCallbackHandler handler = new NfsV41RecordingCallbackHandler();
            OpenNfsV41CallbackDispatcher dispatcher = new OpenNfsV41CallbackDispatcher(session, 1, handler);
            await using (Nfs41CallbackChannelHost host = Nfs41CallbackChannelHost.Start(dispatcher, CallbackProgram))
            {
                await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(host.CallbackPort, cancellationToken).ConfigureAwait(false);
                nfs_cb_argop4 getattr = new nfs_cb_argop4
                {
                    argop = (uint)nfs_cb_opnum4.OP_CB_GETATTR,
                    opcbgetattr = new CB_GETATTR4args { fh = new nfs_fh4 { Value = new byte[] { 1, 2, 3 } }, attr_request = new bitmap4 { Value = new uint[] { 1U << 4 } } },
                };
                nfs_cb_argop4 recallAny = new nfs_cb_argop4
                {
                    argop = (uint)nfs_cb_opnum4.OP_CB_RECALL_ANY,
                    opcbrecall_any = new CB_RECALL_ANY4args { craa_objects_to_keep = 3U, craa_type_mask = new bitmap4 { Value = new uint[] { 1U } } },
                };
                CB_COMPOUND4res result = await CompoundAsync(connection, Compound("impl", 1U, Sequence(session, 0, 1, false), getattr, Recall(), recallAny), cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(result.status == nfsstat4.NFS4_OK && result.resarray!.Length == 4, "CB_GETATTR, CB_RECALL and CB_RECALL_ANY succeed, got " + result.status + ".");
                Nfs41WireAssert.True(result.resarray![1].resop == (uint)nfs_cb_opnum4.OP_CB_GETATTR && result.resarray[1].opcbgetattr!.resok4!.obj_attributes!.attrmask!.Value!.SequenceEqual(new uint[] { 1U << 4 }), "CB_GETATTR returns the handler's attributes.");
                Nfs41WireAssert.True(result.resarray[2].resop == (uint)nfs_cb_opnum4.OP_CB_RECALL && result.resarray[3].resop == (uint)nfs_cb_opnum4.OP_CB_RECALL_ANY, "Each result has the operation's own type.");
                Nfs41WireAssert.True(handler.LastGetAttrHandle!.SequenceEqual(new byte[] { 1, 2, 3 }) && handler.LastRecallTruncate && handler.LastObjectsToKeep == 3U, "The handler receives the decoded arguments.");
            }

            OpenNfsV41CallbackDispatcher defaults = new OpenNfsV41CallbackDispatcher(session, 1, new NfsV41DefaultCallbackHandler());
            await using (Nfs41CallbackChannelHost host = Nfs41CallbackChannelHost.Start(defaults, CallbackProgram))
            {
                await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(host.CallbackPort, cancellationToken).ConfigureAwait(false);
                uint sequence = 0U;
                foreach (string name in new[] { "CB_GETATTR", "CB_RECALL", "CB_RECALL_ANY" })
                {
                    CB_COMPOUND4res result = await CompoundAsync(connection, Compound("default", 1U, Sequence(session, 0, ++sequence, false), NfsV41ComplianceSamples.CallbackArguments(name)), cancellationToken).ConfigureAwait(false);
                    Nfs41WireAssert.True(result.status == nfsstat4.NFS4ERR_NOTSUPP && result.resarray![1].resop == (uint)Enum.Parse<nfs_cb_opnum4>("OP_" + name), name + " without a handler override is NFS4ERR_NOTSUPP in its own result, got " + result.status + ".");
                }
            }
        }

        private static async Task CallbackIllegalAsync(CancellationToken cancellationToken)
        {
            byte[] session = SessionId();
            OpenNfsV41CallbackDispatcher dispatcher = new OpenNfsV41CallbackDispatcher(session, 1, new NfsV41RecordingCallbackHandler());
            await using Nfs41CallbackChannelHost host = Nfs41CallbackChannelHost.Start(dispatcher, CallbackProgram);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(host.CallbackPort, cancellationToken).ConfigureAwait(false);
            uint sequence = 0U;
            foreach (uint number in new uint[] { 0U, 1U, 2U, 15U, 999U, 10044U })
            {
                XdrWriter writer = new XdrWriter();
                writer.WriteVariableOpaque(Encoding.ASCII.GetBytes("illegal"));
                writer.WriteUInt32(1U);
                writer.WriteUInt32(0U);
                writer.WriteUInt32(2U);
                Sequence(session, 0, ++sequence, false).WriteTo(writer);
                writer.WriteUInt32(number);
                CB_COMPOUND4res result = await CompoundAsync(connection, writer.ToArray(), cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.True(result.status == nfsstat4.NFS4ERR_OP_ILLEGAL, "Callback operation " + number + " is NFS4ERR_OP_ILLEGAL, got " + result.status + ".");
                Nfs41WireAssert.True(result.resarray!.Length == 2 && result.resarray[1].resop == (uint)nfs_cb_opnum4.OP_CB_ILLEGAL && result.resarray[1].opcbillegal!.status == nfsstat4.NFS4ERR_OP_ILLEGAL, "Callback operation " + number + " gets a CB_ILLEGAL result.");
            }
        }

        private static async Task CallbackDeclinedAsync(CancellationToken cancellationToken)
        {
            byte[] session = SessionId();
            OpenNfsV41CallbackDispatcher dispatcher = new OpenNfsV41CallbackDispatcher(session, 1, new NfsV41RecordingCallbackHandler());
            await using Nfs41CallbackChannelHost host = Nfs41CallbackChannelHost.Start(dispatcher, CallbackProgram);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(host.CallbackPort, cancellationToken).ConfigureAwait(false);
            List<string> failures = new List<string>();
            uint sequence = 0U;
            foreach (string name in _Declined)
            {
                CB_COMPOUND4res result = await CompoundAsync(connection, Compound("declined", 1U, Sequence(session, 0, ++sequence, false), NfsV41ComplianceSamples.CallbackArguments(name)), cancellationToken).ConfigureAwait(false);
                uint expected = (uint)Enum.Parse<nfs_cb_opnum4>("OP_" + name);
                if (result.status != nfsstat4.NFS4ERR_NOTSUPP || result.resarray is not { Length: 2 } || result.resarray[1].resop != expected)
                {
                    failures.Add(name + ": expected its own result with NFS4ERR_NOTSUPP, got " + result.status + " in a result of type " + (result.resarray is { Length: 2 } ? result.resarray[1].resop.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none") + ".");
                }
            }

            if (failures.Count > 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            }
        }
    }
}
