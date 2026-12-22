namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Client.Compound;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.2 client cases: OpenNFS.Client against the in-process server, with a recording proxy in between so each
    /// case checks both the result the client surfaces and the requests it put on the wire (RFC 7862, RFC 8881 2.10).
    /// </summary>
    internal static class NfsV42ComplianceClientCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV42;

        /// <summary>Adds the cases.</summary>
        /// <param name="cases">Destination.</param>
        internal static void AddTo(List<TestCaseDescriptor> cases)
        {
            cases.Add(ComplianceCases.Client(Protocol, "Client.COMPOUND.Raw", "The raw COMPOUND surface sends program 100003 version 4 procedure 1 with minorversion 2 and the caller's tag and operations (RFC 7862 16, RFC 8881 16.2)", new[] { "COMPOUND" }, RawCompoundAsync));
            cases.Add(ComplianceCases.Client(Protocol, "Client.Session.Establish", "The grouped client sends EXCHANGE_ID alone, then CREATE_SESSION alone with the returned client ID and sequence ID, then SEQUENCE first in every request, advancing the slot sequence ID by one (RFC 8881 18.35, 18.36, 2.10.6.1)", new[] { "EXCHANGE_ID", "CREATE_SESSION", "SEQUENCE", "PUTFH" }, SessionEstablishAsync));
            cases.Add(ComplianceCases.Client(Protocol, "Client.DataOps.Results", "ALLOCATE, DEALLOCATE, SEEK, READ_PLUS, COPY, CLONE and IO_ADVISE return the server's results, and COPY and CLONE send SAVEFH of the source before PUTFH of the destination (RFC 7862 15)", new[] { "ALLOCATE", "DEALLOCATE", "SEEK", "READ_PLUS", "COPY", "CLONE", "IO_ADVISE", "SAVEFH", "PUTFH" }, DataOpsResultsAsync));
            cases.Add(ComplianceCases.Client(Protocol, "Client.DataOps.NotSupported", "Against a host without sparse-file or copy support the client surfaces NFS4ERR_NOTSUPP as a status, not an exception (RFC 7862 13)", new[] { "ALLOCATE", "DEALLOCATE", "SEEK", "READ_PLUS", "COPY", "CLONE" }, DataOpsNotSupportedAsync, new[] { "ALLOCATE:NFS4ERR_NOTSUPP", "DEALLOCATE:NFS4ERR_NOTSUPP", "SEEK:NFS4ERR_NOTSUPP", "READ_PLUS:NFS4ERR_NOTSUPP", "CLONE:NFS4ERR_NOTSUPP" }));
            cases.Add(ComplianceCases.Client(Protocol, "Client.Dispose.DestroysState", "Disposing the client sends DESTROY_SESSION and then DESTROY_CLIENTID, each alone in its COMPOUND, and the server no longer knows the session (RFC 8881 18.37.3, 18.50.3)", new[] { "DESTROY_SESSION", "DESTROY_CLIENTID" }, DisposeDestroysStateAsync));
            cases.Add(ComplianceCases.Client(Protocol, "Client.Reconnect.BindsConnection", "After the connection breaks the client binds the new connection to its session with BIND_CONN_TO_SESSION before using it, and keeps the session (RFC 8881 18.34.3, 2.10.3.1)", new[] { "BIND_CONN_TO_SESSION" }, ReconnectBindsConnectionAsync));
        }

        private static async Task<OpenNfsClient> ConnectClientAsync(int port, CancellationToken cancellationToken)
        {
            OpenNfsClient client = new OpenNfsClientBuilder().WithServer("127.0.0.1", port).Build();
            try
            {
                await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await client.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            return client;
        }

        private static async Task RawCompoundAsync(CancellationToken cancellationToken)
        {
            await using Nfs42ComplianceServer server = await Nfs42ComplianceServer.StartAsync(false, cancellationToken).ConfigureAwait(false);
            await using FaultInjectingRpcProxy proxy = FaultInjectingRpcProxy.Start("127.0.0.1", server.Nfs42Port, FaultInjectingRpcProxyMode.Transparent);
            await using OpenNfsClient client = await ConnectClientAsync(proxy.LocalPort, cancellationToken).ConfigureAwait(false);
            nfs_argop4 exchange = Nfs42ComplianceOps.ExchangeId(Encoding.UTF8.GetBytes("onfs-comp-v42-raw"), new byte[8], Nfs42ComplianceOps.UseNonPnfs);
            XdrWriter writer = new XdrWriter();
            exchange.opexchange_id!.WriteTo(writer);
            OpenNfsCompoundReply reply = await client.ExecuteCompoundAsync(
                new OpenNfsCompoundRequest(OpenNfsProtocolVersion.Nfs42, "raw-tag", new[] { new OpenNfsCompoundOperation((uint)nfs_opnum4.OP_EXCHANGE_ID, writer.ToArray()) }),
                OpenNfsOperationIdempotency.NonIdempotent,
                cancellationToken).ConfigureAwait(false);
            XdrReader reader = new XdrReader(reply.ReadAcceptedSuccessProcedurePayload());
            COMPOUND4res result = COMPOUND4res.ReadFrom(reader);
            Nfs42ComplianceAssert.AllOk(result, 1, "raw EXCHANGE_ID");

            IReadOnlyList<CapturedRpcEnvelope> captured = proxy.CapturedClientRequests;
            CapturedRpcEnvelope call = captured[captured.Count - 1];
            Nfs42ComplianceAssert.Equal(Nfs42ComplianceWireClient.NfsProgram, call.CallBody!.prog, "NFS program number (RFC 7530 16.1).");
            Nfs42ComplianceAssert.Equal(Nfs42ComplianceWireClient.NfsVersion, call.CallBody.vers, "NFSv4 program version (RFC 8881 16).");
            Nfs42ComplianceAssert.Equal(1U, call.CallBody.proc, "COMPOUND is procedure 1 (RFC 8881 16.2).");
            COMPOUND4args sent = COMPOUND4args.ReadFrom(new XdrReader(call.Envelope.ProcedurePayload));
            Nfs42ComplianceAssert.Equal(2U, sent.minorversion, "minorversion 2 (RFC 7862 1).");
            Nfs42ComplianceAssert.Bytes(Encoding.UTF8.GetBytes("raw-tag"), sent.tag?.Value?.Value ?? Array.Empty<byte>(), "The caller's tag is sent.");
            Nfs42ComplianceAssert.Equal("EXCHANGE_ID", Nfs42ComplianceCapture.Shape(sent), "The caller's operations are sent.");
        }

        private static async Task SessionEstablishAsync(CancellationToken cancellationToken)
        {
            await using Nfs42ComplianceServer server = await Nfs42ComplianceServer.StartAsync(true, cancellationToken).ConfigureAwait(false);
            server.WriteFile("file", Nfs42ComplianceFixture.FileContent);
            byte[] handle = await server.GetHandleAsync("file", cancellationToken).ConfigureAwait(false);
            await using FaultInjectingRpcProxy proxy = FaultInjectingRpcProxy.Start("127.0.0.1", server.Nfs42Port, FaultInjectingRpcProxyMode.Transparent);
            await using (OpenNfsClient client = await ConnectClientAsync(proxy.LocalPort, cancellationToken).ConfigureAwait(false))
            {
                OpenNfsV42SeekResult first = await client.Files.SeekV42Async(handle, 0UL, OpenNfsV42SeekTarget.Data, cancellationToken).ConfigureAwait(false);
                Nfs42ComplianceAssert.True(first.IsSuccess, "SEEK through the grouped session succeeds.");
                OpenNfsV42SeekResult second = await client.Files.SeekV42Async(handle, 0UL, OpenNfsV42SeekTarget.Hole, cancellationToken).ConfigureAwait(false);
                Nfs42ComplianceAssert.Equal((ulong)Nfs42ComplianceFixture.FileContent.Length, second.Offset, "SEEK hole result.");
            }

            List<COMPOUND4args> calls = Nfs42ComplianceCapture.Calls(proxy);
            List<COMPOUND4res> replies = Nfs42ComplianceCapture.Replies(proxy);
            int exchangeIndex = calls.FindIndex(call => Nfs42ComplianceCapture.Shape(call) == "EXCHANGE_ID");
            Nfs42ComplianceAssert.True(exchangeIndex >= 0, "EXCHANGE_ID is sent alone (RFC 8881 18.35.3); calls: " + Nfs42ComplianceCapture.Describe(calls));
            Nfs42ComplianceAssert.Equal("CREATE_SESSION", Nfs42ComplianceCapture.Shape(calls[exchangeIndex + 1]), "CREATE_SESSION follows EXCHANGE_ID, alone (RFC 8881 18.36.3).");
            EXCHANGE_ID4resok exchange = replies[exchangeIndex].resarray![0].opexchange_id!.eir_resok4!;
            CREATE_SESSION4args create = calls[exchangeIndex + 1].argarray![0].opcreate_session!;
            Nfs42ComplianceAssert.Equal(exchange.eir_clientid!.Value, create.csa_clientid!.Value, "csa_clientid is the eir_clientid (RFC 8881 18.36.3).");
            Nfs42ComplianceAssert.Equal(exchange.eir_sequenceid!.Value, create.csa_sequence!.Value, "csa_sequence is the eir_sequenceid (RFC 8881 18.35.3, 18.36.3).");
            Nfs42ComplianceAssert.Equal(Nfs42ComplianceOps.UseNonPnfs & 0U, calls[exchangeIndex].argarray![0].opexchange_id!.eia_flags & 0x80000000U, "The client never sets EXCHGID4_FLAG_CONFIRMED_R (RFC 8881 18.35.1).");
            byte[] sessionId = replies[exchangeIndex + 1].resarray![0].opcreate_session!.csr_resok4!.csr_sessionid!.Value!;

            List<SEQUENCE4args> sequences = new List<SEQUENCE4args>();
            for (int index = exchangeIndex + 2; index < calls.Count; index++)
            {
                string shape = Nfs42ComplianceCapture.Shape(calls[index]);
                if (shape.StartsWith("DESTROY_", StringComparison.Ordinal))
                {
                    continue;
                }

                Nfs42ComplianceAssert.Equal("SEQUENCE,PUTFH,SEEK", shape, "Each file request is SEQUENCE, PUTFH, SEEK (RFC 8881 2.10.6, RFC 7862 15.11).");
                SEQUENCE4args sequence = calls[index].argarray![0].opsequence!;
                Nfs42ComplianceAssert.Bytes(sessionId, sequence.sa_sessionid?.Value ?? Array.Empty<byte>(), "SEQUENCE names the created session.");
                Nfs42ComplianceAssert.Bytes(handle, calls[index].argarray![1].opputfh!.@object!.Value ?? Array.Empty<byte>(), "PUTFH sends the caller's handle.");
                sequences.Add(sequence);
            }

            Nfs42ComplianceAssert.Equal(2, sequences.Count, "Two sequenced requests.");
            if (sequences[0].sa_slotid!.Value == sequences[1].sa_slotid!.Value)
            {
                Nfs42ComplianceAssert.Equal(sequences[0].sa_sequenceid!.Value + 1U, sequences[1].sa_sequenceid!.Value, "The slot sequence ID advances by one per request (RFC 8881 2.10.6.1).");
            }
            else
            {
                Nfs42ComplianceAssert.Equal(1U, sequences[1].sa_sequenceid!.Value, "A new slot starts at sequence ID 1 (RFC 8881 2.10.6.1).");
            }
        }

        private static async Task DataOpsResultsAsync(CancellationToken cancellationToken)
        {
            await using Nfs42ComplianceServer server = await Nfs42ComplianceServer.StartAsync(true, cancellationToken).ConfigureAwait(false);
            string filePath = server.WriteFile("file", Nfs42ComplianceFixture.FileContent);
            string targetPath = server.WriteFile("target", Nfs42ComplianceFixture.TargetContent);
            byte[] file = await server.GetHandleAsync("file", cancellationToken).ConfigureAwait(false);
            byte[] target = await server.GetHandleAsync("target", cancellationToken).ConfigureAwait(false);
            await using FaultInjectingRpcProxy proxy = FaultInjectingRpcProxy.Start("127.0.0.1", server.Nfs42Port, FaultInjectingRpcProxyMode.Transparent);
            await using OpenNfsClient client = await ConnectClientAsync(proxy.LocalPort, cancellationToken).ConfigureAwait(false);

            OpenNfsV42ReadPlusResult readPlus = await client.Files.ReadPlusV42Async(file, 2UL, 3U, cancellationToken).ConfigureAwait(false);
            Nfs42ComplianceAssert.True(readPlus.IsSuccess && !readPlus.EndOfFile, "READ_PLUS 2..5 succeeds before EOF.");
            Nfs42ComplianceAssert.Equal(1, readPlus.Segments.Count, "READ_PLUS segment count.");
            Nfs42ComplianceAssert.Equal(OpenNfsV42ReadPlusSegmentKind.Data, readPlus.Segments[0].Kind, "READ_PLUS segment kind.");
            Nfs42ComplianceAssert.Equal(2UL, readPlus.Segments[0].Offset, "READ_PLUS segment offset.");
            Nfs42ComplianceAssert.Bytes(Encoding.UTF8.GetBytes("mpl"), readPlus.Segments[0].Data.Span, "READ_PLUS data.");

            OpenNfsV42SeekResult seek = await client.Files.SeekV42Async(file, 0UL, OpenNfsV42SeekTarget.Hole, cancellationToken).ConfigureAwait(false);
            Nfs42ComplianceAssert.True(seek.IsSuccess, "SEEK succeeds.");
            Nfs42ComplianceAssert.Equal((ulong)Nfs42ComplianceFixture.FileContent.Length, seek.Offset, "SEEK finds the virtual hole at EOF.");

            OpenNfsV42IoAdviseResult advise = await client.Files.IoAdviseV42Async(file, 0UL, 4096UL, new[] { OpenNfsV42IoAdviceHint.Sequential }, cancellationToken).ConfigureAwait(false);
            Nfs42ComplianceAssert.True(advise.IsSuccess, "IO_ADVISE succeeds.");
            for (int index = 0; index < advise.AcknowledgedHints.Count; index++)
            {
                Nfs42ComplianceAssert.Equal(OpenNfsV42IoAdviceHint.Sequential, advise.AcknowledgedHints[index], "IO_ADVISE acknowledges only hints that were sent (RFC 7862 15.5.3).");
            }

            OpenNfsV42CopyResult copy = await client.Files.CopyV42Async(file, target, 2UL, 1UL, 5UL, consecutive: true, synchronous: true, cancellationToken).ConfigureAwait(false);
            Nfs42ComplianceAssert.True(copy.IsSuccess, "COPY succeeds.");
            Nfs42ComplianceAssert.Equal(5UL, copy.BytesCopied, "COPY wr_count.");
            Nfs42ComplianceAssert.Equal(OpenNfsWriteStability.FileSync, copy.CommittedStability, "COPY wr_committed.");
            Nfs42ComplianceAssert.Equal(8, copy.Verifier.Length, "COPY wr_writeverf.");
            Nfs42ComplianceAssert.True(copy.RequiresConsecutive && copy.RequiresSynchronous, "COPY cr_requirements (RFC 7862 15.2.3).");
            Nfs42ComplianceAssert.Equal("0mplia6789", File.ReadAllText(targetPath), "COPY wrote the destination.");

            OpenNfsV42CloneResult clone = await client.Files.CloneV42Async(file, target, 0UL, 0UL, 1UL, cancellationToken).ConfigureAwait(false);
            Nfs42ComplianceAssert.True(clone.IsSuccess, "CLONE succeeds.");
            Nfs42ComplianceAssert.Equal("cmplia6789", File.ReadAllText(targetPath), "CLONE wrote the destination.");

            OpenNfsV42AllocateResult allocate = await client.Files.AllocateV42Async(file, 0UL, 32UL, cancellationToken).ConfigureAwait(false);
            Nfs42ComplianceAssert.True(allocate.IsSuccess, "ALLOCATE succeeds.");
            Nfs42ComplianceAssert.Equal(32L, new FileInfo(filePath).Length, "ALLOCATE extended the file.");

            OpenNfsV42DeallocateResult deallocate = await client.Files.DeallocateV42Async(file, 0UL, 2UL, cancellationToken).ConfigureAwait(false);
            Nfs42ComplianceAssert.True(deallocate.IsSuccess, "DEALLOCATE succeeds.");
            Nfs42ComplianceAssert.Equal(0, File.ReadAllBytes(filePath)[1], "DEALLOCATE zeroed the range.");

            List<COMPOUND4args> calls = Nfs42ComplianceCapture.Calls(proxy);
            COMPOUND4args copyCall = Nfs42ComplianceCapture.Last(calls, "SEQUENCE,PUTFH,SAVEFH,PUTFH,COPY");
            Nfs42ComplianceAssert.Bytes(file, copyCall.argarray![1].opputfh!.@object!.Value ?? Array.Empty<byte>(), "COPY: the saved filehandle is the source (RFC 7862 15.2.3).");
            Nfs42ComplianceAssert.Bytes(target, copyCall.argarray[3].opputfh!.@object!.Value ?? Array.Empty<byte>(), "COPY: the current filehandle is the destination (RFC 7862 15.2.3).");
            COPY4args copyArguments = copyCall.argarray[4].opcopy!;
            Nfs42ComplianceAssert.Equal(0, copyArguments.ca_source_server?.Length ?? -1, "An intra-server COPY sends an empty ca_source_server (RFC 7862 15.2.3).");
            Nfs42ComplianceAssert.True(copyArguments.ca_consecutive && copyArguments.ca_synchronous, "COPY sends the requested ca_consecutive and ca_synchronous.");
            Nfs42ComplianceCapture.Last(calls, "SEQUENCE,PUTFH,SAVEFH,PUTFH,CLONE");
            string[] singles = new[] { "READ_PLUS", "SEEK", "IO_ADVISE", "ALLOCATE", "DEALLOCATE" };
            for (int index = 0; index < singles.Length; index++)
            {
                Nfs42ComplianceCapture.Last(calls, "SEQUENCE,PUTFH," + singles[index]);
            }
        }

        private static async Task DataOpsNotSupportedAsync(CancellationToken cancellationToken)
        {
            await using Nfs42ComplianceServer server = await Nfs42ComplianceServer.StartAsync(false, cancellationToken).ConfigureAwait(false);
            server.WriteFile("file", Nfs42ComplianceFixture.FileContent);
            byte[] file = await server.GetHandleAsync("file", cancellationToken).ConfigureAwait(false);
            await using OpenNfsClient client = await ConnectClientAsync(server.Nfs42Port, cancellationToken).ConfigureAwait(false);
            Nfs42ComplianceAssert.Equal(OpenNfsV40Status.NotSupported, (await client.Files.AllocateV42Async(file, 0UL, 1UL, cancellationToken).ConfigureAwait(false)).Status, "ALLOCATE status.");
            Nfs42ComplianceAssert.Equal(OpenNfsV40Status.NotSupported, (await client.Files.DeallocateV42Async(file, 0UL, 1UL, cancellationToken).ConfigureAwait(false)).Status, "DEALLOCATE status.");
            Nfs42ComplianceAssert.Equal(OpenNfsV40Status.NotSupported, (await client.Files.SeekV42Async(file, 0UL, OpenNfsV42SeekTarget.Data, cancellationToken).ConfigureAwait(false)).Status, "SEEK status.");
            Nfs42ComplianceAssert.Equal(OpenNfsV40Status.NotSupported, (await client.Files.ReadPlusV42Async(file, 0UL, 4U, cancellationToken).ConfigureAwait(false)).Status, "READ_PLUS status.");
            Nfs42ComplianceAssert.Equal(OpenNfsV40Status.NotSupported, (await client.Files.CopyV42Async(file, file, 0UL, 4UL, 2UL, false, true, cancellationToken).ConfigureAwait(false)).Status, "COPY status.");
            Nfs42ComplianceAssert.Equal(OpenNfsV40Status.NotSupported, (await client.Files.CloneV42Async(file, file, 0UL, 4UL, 2UL, cancellationToken).ConfigureAwait(false)).Status, "CLONE status.");
        }

        private static async Task DisposeDestroysStateAsync(CancellationToken cancellationToken)
        {
            await using Nfs42ComplianceServer server = await Nfs42ComplianceServer.StartAsync(false, cancellationToken).ConfigureAwait(false);
            server.WriteFile("file", Nfs42ComplianceFixture.FileContent);
            byte[] file = await server.GetHandleAsync("file", cancellationToken).ConfigureAwait(false);
            await using FaultInjectingRpcProxy proxy = FaultInjectingRpcProxy.Start("127.0.0.1", server.Nfs42Port, FaultInjectingRpcProxyMode.Transparent);
            OpenNfsClient client = await ConnectClientAsync(proxy.LocalPort, cancellationToken).ConfigureAwait(false);
            await client.Files.IoAdviseV42Async(file, 0UL, 1UL, null, cancellationToken).ConfigureAwait(false);
            await client.DisposeAsync().ConfigureAwait(false);

            List<COMPOUND4args> calls = Nfs42ComplianceCapture.Calls(proxy);
            List<COMPOUND4res> replies = Nfs42ComplianceCapture.Replies(proxy);
            int destroySession = calls.FindIndex(call => Nfs42ComplianceCapture.Shape(call) == "DESTROY_SESSION");
            int destroyClient = calls.FindIndex(call => Nfs42ComplianceCapture.Shape(call) == "DESTROY_CLIENTID");
            Nfs42ComplianceAssert.True(destroySession >= 0, "DESTROY_SESSION is sent alone on dispose (RFC 8881 18.37.3); calls: " + Nfs42ComplianceCapture.Describe(calls));
            Nfs42ComplianceAssert.True(destroyClient > destroySession, "DESTROY_CLIENTID is sent alone after DESTROY_SESSION (RFC 8881 18.50.3); calls: " + Nfs42ComplianceCapture.Describe(calls));
            Nfs42ComplianceAssert.AllOk(replies[destroySession], 1, "DESTROY_SESSION reply");
            Nfs42ComplianceAssert.AllOk(replies[destroyClient], 1, "DESTROY_CLIENTID reply");

            byte[] sessionId = calls[destroySession].argarray![0].opdestroy_session!.dsa_sessionid!.Value!;
            await using Nfs42ComplianceWireClient probe = await Nfs42ComplianceWireClient.ConnectAsync(server.Nfs42Port, cancellationToken).ConfigureAwait(false);
            COMPOUND4res sequence = await probe.SendAsync(cancellationToken, Nfs42ComplianceOps.Sequence(sessionId, 0U, 100U, 0U, false)).ConfigureAwait(false);
            Nfs42ComplianceAssert.Last(sequence, 1, nfs_opnum4.OP_SEQUENCE, nfsstat4.NFS4ERR_BADSESSION, "RFC 8881 18.37.3, the destroyed session");
        }

        private static async Task ReconnectBindsConnectionAsync(CancellationToken cancellationToken)
        {
            await using Nfs42ComplianceServer server = await Nfs42ComplianceServer.StartAsync(false, cancellationToken).ConfigureAwait(false);
            server.WriteFile("file", Nfs42ComplianceFixture.FileContent);
            byte[] file = await server.GetHandleAsync("file", cancellationToken).ConfigureAwait(false);
            await using FaultInjectingRpcProxy recorder = FaultInjectingRpcProxy.Start("127.0.0.1", server.Nfs42Port, FaultInjectingRpcProxyMode.Transparent);
            await using ConnectionCountingTcpProxy breaker = ConnectionCountingTcpProxy.Start("127.0.0.1", recorder.LocalPort);
            await using OpenNfsClient client = await ConnectClientAsync(breaker.Port, cancellationToken).ConfigureAwait(false);
            Nfs42ComplianceAssert.True((await client.Files.IoAdviseV42Async(file, 0UL, 1UL, null, cancellationToken).ConfigureAwait(false)).IsSuccess, "IO_ADVISE before the break.");
            breaker.KillAllConnections();

            OpenNfsV42IoAdviseResult after = await RetryAsync(() => client.Files.IoAdviseV42Async(file, 0UL, 1UL, null, cancellationToken), cancellationToken).ConfigureAwait(false);
            Nfs42ComplianceAssert.True(after.IsSuccess, "IO_ADVISE after the break.");

            List<COMPOUND4args> calls = Nfs42ComplianceCapture.Calls(recorder);
            COMPOUND4args create = Nfs42ComplianceCapture.Last(calls, "CREATE_SESSION");
            int bindIndex = calls.FindIndex(call => Nfs42ComplianceCapture.Shape(call) == "BIND_CONN_TO_SESSION");
            Nfs42ComplianceAssert.True(bindIndex >= 0, "The client sends BIND_CONN_TO_SESSION alone on the new connection (RFC 8881 18.34.3); calls: " + Nfs42ComplianceCapture.Describe(calls));
            Nfs42ComplianceAssert.Equal(1, calls.FindAll(call => Nfs42ComplianceCapture.Shape(call) == "CREATE_SESSION").Count, "The client keeps its session across the break (RFC 8881 2.10.3.1).");
            BIND_CONN_TO_SESSION4args bind = calls[bindIndex].argarray![0].opbind_conn_to_session!;
            List<COMPOUND4res> replies = Nfs42ComplianceCapture.Replies(recorder);
            int createIndex = calls.IndexOf(create);
            byte[] sessionId = replies[createIndex].resarray![0].opcreate_session!.csr_resok4!.csr_sessionid!.Value!;
            Nfs42ComplianceAssert.Bytes(sessionId, bind.bctsa_sessid?.Value ?? Array.Empty<byte>(), "BIND_CONN_TO_SESSION names the existing session.");
            Nfs42ComplianceAssert.True(bind.bctsa_dir == channel_dir_from_client4.CDFC4_FORE || bind.bctsa_dir == channel_dir_from_client4.CDFC4_FORE_OR_BOTH, "The client binds the fore channel (RFC 8881 18.34.3).");
            Nfs42ComplianceAssert.Equal("SEQUENCE,PUTFH,IO_ADVISE", Nfs42ComplianceCapture.Shape(calls[bindIndex + 1]), "The sequenced request follows the bind.");
        }

        private static async Task<OpenNfsV42IoAdviseResult> RetryAsync(Func<Task<OpenNfsV42IoAdviseResult>> action, CancellationToken cancellationToken)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    return await action().ConfigureAwait(false);
                }
                catch (Exception exception) when (attempt < 3 && (exception is IOException || exception is OpenNfsClientException))
                {
                    await Task.Delay(100, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }
}
