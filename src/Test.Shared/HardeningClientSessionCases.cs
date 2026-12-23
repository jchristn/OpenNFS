namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Client.Sessions;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.HardeningClientRobustnessSupport;

    /// <summary>
    /// The NFSv4.1 session client (<see cref="OpenNfsV41ClientSession"/>) and the grouped NFSv4.2 session path of
    /// <see cref="OpenNfsClient"/> against a misbehaving fake server. Both run one call at a time on a dedicated connection, so
    /// they must match replies by xid (RFC 5531 Section 9), bound what a fragment header can make them allocate, apply their
    /// call timeout to the whole exchange, and stop using a connection whose record stream is no longer in sync.
    /// </summary>
    internal static class HardeningClientSessionCases
    {
        internal static IEnumerable<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Case("V41WrongXidThenRightEstablishes", "NFSv4.1 EXCHANGE_ID: a wrong-xid reply is discarded and the session is established from the right reply", ExecuteV41WrongXidThenRightAsync),
                Case("V41WrongXidThenNothingTimesOut", "NFSv4.1 EXCHANGE_ID: a wrong-xid reply is not taken as the answer; establishment times out after one call", ExecuteV41WrongXidThenNothingAsync),
                AllocationCase("V41HugeFragmentFailsWithoutAllocating", "NFSv4.1 EXCHANGE_ID: a 0x7FFFFF00 last-fragment header followed by nothing fails within the call timeout without a large allocation", ExecuteV41HugeFragmentAsync),
                Case("V41MaximumReplyRecordLengthIsEnforced", "NFSv4.1 EXCHANGE_ID answered by a record one byte over the session's MaximumReplyRecordLength fails at once with RpcRecordLimitException", ExecuteV41ReplyLimitAsync),
                AllocationCase("V41FragmentFloodOverReplyLimitFailsFast", "NFSv4.1 EXCHANGE_ID answered by one-byte non-last fragments past MaximumReplyRecordLength fails at once with RpcRecordLimitException and a small allocation", ExecuteV41FragmentFloodAsync),
                Case("V41StallTimesOut", "NFSv4.1 EXCHANGE_ID to a server that never replies fails with TimeoutException within the call timeout", ExecuteV41StallAsync),
                Case("V41StallHonoursCancellation", "NFSv4.1 EXCHANGE_ID to a server that never replies returns OperationCanceledException soon after the caller cancels", ExecuteV41StallCancellationAsync),
                Case("V41ResetFailsFast", "NFSv4.1 EXCHANGE_ID answered by a connection reset fails at once with an IOException", ExecuteV41ResetAsync),
                Case("V41GarbageRecordFailsFast", "NFSv4.1 EXCHANGE_ID answered by a record that is not an RPC message fails at once with an IOException", ExecuteV41GarbageAsync),
                Case("V41CallTimeoutClosesConnectionAndReconnects", "An NFSv4.1 COMPOUND stalled mid-record fails with TimeoutException, the connection is closed, and the next call reconnects", ExecuteV41CallTimeoutAsync),
                Case("V42ResetDuringSessionSetupIsClientIoException", "The grouped NFSv4.2 path reports a reset during EXCHANGE_ID as OpenNfsClientIoException", ExecuteV42ResetAsync),
                AllocationCase("V42HugeFragmentFailsWithoutAllocating", "The grouped NFSv4.2 path facing a 0x7FFFFF00 fragment header fails with OpenNfsClientIoException without a large allocation", ExecuteV42HugeFragmentAsync),
                Case("V42StallHonoursCancellation", "The grouped NFSv4.2 path returns OperationCanceledException soon after the caller cancels a stalled EXCHANGE_ID", ExecuteV42StallCancellationAsync),
                Case("V42WrongXidDuringSessionSetupIsDiscarded", "The grouped NFSv4.2 path discards a wrong-xid EXCHANGE_ID reply and completes session setup from the right one", ExecuteV42WrongXidAsync),
            };
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: HardeningClientRobustnessSuites.SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: cancellationToken => AllocationMeasurementGate.RunSharedAsync(execute, cancellationToken));
        }

        // A case that measures process-wide allocations runs with no other case of the suite in flight.
        private static TestCaseDescriptor AllocationCase(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: HardeningClientRobustnessSuites.SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: cancellationToken => AllocationMeasurementGate.RunExclusiveAsync(execute, cancellationToken));
        }

        private static OpenNfsV41ClientSessionOptions CreateOptions(int port, TimeSpan callTimeout)
        {
            return new OpenNfsV41ClientSessionOptions(
                new IPEndPoint(IPAddress.Loopback, port),
                new OpenNfsV41ClientOwner(new byte[8], new byte[] { 0x68, 0x61, 0x72, 0x64 }))
            {
                ConnectTimeout = TimeSpan.FromSeconds(2),
                CallTimeout = callTimeout,
            };
        }

        /// <summary>
        /// A script that misbehaves on the first EXCHANGE_ID of connection 0 and serves every other call well.
        /// </summary>
        private static Func<MisbehavingRpcServerConnection, CancellationToken, Task> OnFirstExchangeId(
            Func<MisbehavingRpcServerConnection, RpcMessageEnvelope, CancellationToken, Task<bool>> misbehavior)
        {
            return async (connection, cancellationToken) =>
            {
                bool misbehaved = connection.Index != 0;
                while (true)
                {
                    RpcMessageEnvelope? call = await connection.ReadCallAsync(cancellationToken).ConfigureAwait(false);
                    if (call is null)
                    {
                        return;
                    }

                    if (!misbehaved && MisbehavingNfsV41Replies.ReadFirstOperation(call) == nfs_opnum4.OP_EXCHANGE_ID)
                    {
                        misbehaved = true;
                        bool keepServing = await misbehavior(connection, call, cancellationToken).ConfigureAwait(false);
                        if (!keepServing || connection.ServerClosed)
                        {
                            return;
                        }

                        continue;
                    }

                    await MisbehavingNfsV41Replies.ReplyWellAsync(connection, call, cancellationToken).ConfigureAwait(false);
                }
            };
        }

        /// <summary>
        /// A script for connection 0 that reads calls forever without answering them after the misbehavior (counting them).
        /// </summary>
        private static async Task<bool> SilenceAfterAsync(MisbehavingRpcServerConnection connection, CancellationToken cancellationToken)
        {
            while (await connection.ReadCallAsync(cancellationToken).ConfigureAwait(false) is not null)
            {
            }

            return false;
        }

        private static async Task RunV41Async(
            string scenario,
            Func<MisbehavingRpcServerConnection, RpcMessageEnvelope, CancellationToken, Task<bool>> misbehavior,
            Func<MisbehavingRpcServer, CancellationToken, Task> exercise,
            CancellationToken cancellationToken)
        {
            await RunGuardedAsync(scenario, async () =>
            {
                await using MisbehavingRpcServer server = MisbehavingRpcServer.Start(OnFirstExchangeId(misbehavior));
                await exercise(server, cancellationToken).ConfigureAwait(false);
                if (!await server.WaitForAllClosedAsync(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false))
                {
                    throw new InvalidOperationException(scenario + ": the fake server still had an open connection three seconds after the client gave up.");
                }

                ExpectNoScriptFailures(scenario, server);
            }).ConfigureAwait(false);
        }

        private static async Task ExecuteV41WrongXidThenRightAsync(CancellationToken cancellationToken)
        {
            await RunV41Async(
                "V41WrongXidThenRight",
                async (connection, call, token) =>
                {
                    await connection.SendSuccessReplyAsync(unchecked(call.Header.xid + 7919U), MisbehavingNfsV41Replies.BuildReplyPayload(call), token).ConfigureAwait(false);
                    await MisbehavingNfsV41Replies.ReplyWellAsync(connection, call, token).ConfigureAwait(false);
                    return true;
                },
                async (server, token) =>
                {
                    OpenNfsV41ClientSession session = await OpenNfsV41ClientSession.EstablishAsync(CreateOptions(server.Port, LongTimeout), token).ConfigureAwait(false);
                    await session.DisposeAsync().ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV41WrongXidThenNothingAsync(CancellationToken cancellationToken)
        {
            await RunV41Async(
                "V41WrongXidThenNothing",
                async (connection, call, token) =>
                {
                    await connection.SendSuccessReplyAsync(unchecked(call.Header.xid + 7919U), MisbehavingNfsV41Replies.BuildReplyPayload(call), token).ConfigureAwait(false);
                    return await SilenceAfterAsync(connection, token).ConfigureAwait(false);
                },
                async (server, token) =>
                {
                    await ExpectFailureAsync<TimeoutException>(
                        "V41WrongXidThenNothing",
                        () => OpenNfsV41ClientSession.EstablishAsync(CreateOptions(server.Port, ShortTimeout), token),
                        ShortTimeout + Slack).ConfigureAwait(false);
                    await server.WaitForAllClosedAsync(TimeSpan.FromSeconds(3), token).ConfigureAwait(false);
                    int calls = server.Connections[0].CallsRead;
                    if (calls != 1)
                    {
                        throw new InvalidOperationException("V41WrongXidThenNothing: the client sent " + calls + " calls; it took the wrong-xid reply as the EXCHANGE_ID answer.");
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV41HugeFragmentAsync(CancellationToken cancellationToken)
        {
            await RunV41Async(
                "V41HugeFragment",
                async (connection, call, token) =>
                {
                    await connection.SendFragmentHeaderAsync(0xFFFFFF00U, token).ConfigureAwait(false);
                    return await SilenceAfterAsync(connection, token).ConfigureAwait(false);
                },
                async (server, token) =>
                {
                    long allocated = await MeasureAllocatedBytesAsync(async () =>
                    {
                        await ExpectFailureAsync<Exception>(
                            "V41HugeFragment",
                            () => OpenNfsV41ClientSession.EstablishAsync(CreateOptions(server.Port, ShortTimeout), token),
                            ShortTimeout + Slack).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                    if (allocated > AllocationBudgetBytes)
                    {
                        throw new InvalidOperationException("V41HugeFragment: the client allocated " + allocated + " bytes facing a 0x7FFFFF00 fragment header.");
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV41ReplyLimitAsync(CancellationToken cancellationToken)
        {
            await RunV41Async(
                "V41ReplyLimit",
                async (connection, call, token) =>
                {
                    await connection.SendFragmentHeaderAsync(0x80000000U | 65537U, token).ConfigureAwait(false);
                    return await SilenceAfterAsync(connection, token).ConfigureAwait(false);
                },
                async (server, token) =>
                {
                    OpenNfsV41ClientSessionOptions options = CreateOptions(server.Port, LongTimeout);
                    options.MaximumReplyRecordLength = 65536;
                    await ExpectFailureAsync<OpenNFS.Rpc.Transport.RpcRecordLimitException>(
                        "V41ReplyLimit",
                        () => OpenNfsV41ClientSession.EstablishAsync(options, token),
                        FailFast).ConfigureAwait(false);
                    try
                    {
                        options.MaximumReplyRecordLength = 4095;
                        throw new InvalidOperationException("V41ReplyLimit: expected MaximumReplyRecordLength = 4095 to be rejected.");
                    }
                    catch (ArgumentOutOfRangeException)
                    {
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV41FragmentFloodAsync(CancellationToken cancellationToken)
        {
            await RunV41Async(
                "V41FragmentFlood",
                async (connection, call, token) =>
                {
                    byte[] flood = new byte[5 * 70000];
                    for (int offset = 0; offset < flood.Length; offset += 5)
                    {
                        flood[offset + 3] = 1;
                    }

                    await connection.SendRawAsync(flood, token).ConfigureAwait(false);
                    return await SilenceAfterAsync(connection, token).ConfigureAwait(false);
                },
                async (server, token) =>
                {
                    OpenNfsV41ClientSessionOptions options = CreateOptions(server.Port, LongTimeout);
                    options.MaximumReplyRecordLength = 65536;
                    long allocated = await MeasureAllocatedBytesAsync(async () =>
                    {
                        await ExpectFailureAsync<OpenNFS.Rpc.Transport.RpcRecordLimitException>(
                            "V41FragmentFlood",
                            () => OpenNfsV41ClientSession.EstablishAsync(options, token),
                            FailFast).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                    if (allocated > FragmentFloodBudgetBytes)
                    {
                        throw new InvalidOperationException("V41FragmentFlood: the client allocated " + allocated + " bytes reassembling 65536 one-byte fragments; the budget is " + FragmentFloodBudgetBytes + ".");
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV41StallAsync(CancellationToken cancellationToken)
        {
            await RunV41Async(
                "V41Stall",
                (connection, call, token) => SilenceAfterAsync(connection, token),
                async (server, token) =>
                {
                    await ExpectFailureAsync<TimeoutException>(
                        "V41Stall",
                        () => OpenNfsV41ClientSession.EstablishAsync(CreateOptions(server.Port, ShortTimeout), token),
                        ShortTimeout + Slack).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV41StallCancellationAsync(CancellationToken cancellationToken)
        {
            await RunV41Async(
                "V41StallCancel",
                (connection, call, token) => SilenceAfterAsync(connection, token),
                async (server, token) =>
                {
                    await ExpectCancellationAsync(
                        "V41StallCancel",
                        cancelToken => OpenNfsV41ClientSession.EstablishAsync(CreateOptions(server.Port, LongTimeout), cancelToken)).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV41ResetAsync(CancellationToken cancellationToken)
        {
            await RunV41Async(
                "V41Reset",
                (connection, call, token) =>
                {
                    connection.Reset();
                    return Task.FromResult(false);
                },
                async (server, token) =>
                {
                    await ExpectFailureAsync<IOException>(
                        "V41Reset",
                        () => OpenNfsV41ClientSession.EstablishAsync(CreateOptions(server.Port, LongTimeout), token),
                        FailFast).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV41GarbageAsync(CancellationToken cancellationToken)
        {
            await RunV41Async(
                "V41Garbage",
                async (connection, call, token) =>
                {
                    await connection.SendRecordAsync(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01 }, token).ConfigureAwait(false);
                    return await SilenceAfterAsync(connection, token).ConfigureAwait(false);
                },
                async (server, token) =>
                {
                    await ExpectFailureAsync<IOException>(
                        "V41Garbage",
                        () => OpenNfsV41ClientSession.EstablishAsync(CreateOptions(server.Port, LongTimeout), token),
                        FailFast).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV41CallTimeoutAsync(CancellationToken cancellationToken)
        {
            const string scenario = "V41CallTimeout";
            await RunGuardedAsync(scenario, async () =>
            {
                int sequenceCalls = 0;
                await using MisbehavingRpcServer server = MisbehavingRpcServer.Start(async (connection, token) =>
                {
                    while (true)
                    {
                        RpcMessageEnvelope? call = await connection.ReadCallAsync(token).ConfigureAwait(false);
                        if (call is null)
                        {
                            return;
                        }

                        if (connection.Index == 0
                            && MisbehavingNfsV41Replies.ReadFirstOperation(call) == nfs_opnum4.OP_SEQUENCE
                            && Interlocked.Increment(ref sequenceCalls) == 1)
                        {
                            byte[] reply = RpcMessageCodec.Encode(MisbehavingRpcServerConnection.CreateSuccessReply(call.Header.xid, MisbehavingNfsV41Replies.BuildReplyPayload(call)));
                            await connection.SendFragmentHeaderAsync(0x80000000U | (uint)reply.Length, token).ConfigureAwait(false);
                            await connection.SendRawAsync(reply.AsMemory(0, reply.Length / 2), token).ConfigureAwait(false);
                            continue;
                        }

                        await MisbehavingNfsV41Replies.ReplyWellAsync(connection, call, token).ConfigureAwait(false);
                    }
                });

                OpenNfsV41ClientSessionOptions options = CreateOptions(server.Port, ShortTimeout);
                options.AutoReconnect = true;
                OpenNfsV41ClientSession session = await OpenNfsV41ClientSession.EstablishAsync(options, cancellationToken).ConfigureAwait(false);
                try
                {
                    await ExpectFailureAsync<TimeoutException>(
                        scenario,
                        () => session.SendCompoundAsync(Array.Empty<nfs_argop4>(), false, "stall", cancellationToken),
                        ShortTimeout + Slack).ConfigureAwait(false);

                    MisbehavingRpcServerConnection first = server.Connections[0];
                    Task finished = await Task.WhenAny(first.Closed, Task.Delay(Slack, cancellationToken)).ConfigureAwait(false);
                    if (finished != first.Closed)
                    {
                        throw new InvalidOperationException(scenario + ": the client kept the connection open after the COMPOUND timed out mid-record.");
                    }

                    OpenNfsV41CompoundOutcome outcome = await session.SendCompoundAsync(Array.Empty<nfs_argop4>(), false, "after", cancellationToken).ConfigureAwait(false);
                    if (outcome.Response.status != nfsstat4.NFS4_OK || server.AcceptedCount != 2)
                    {
                        throw new InvalidOperationException(scenario + ": expected the next COMPOUND to succeed on a second connection; status " + outcome.Response.status + ", connections " + server.AcceptedCount + ".");
                    }
                }
                finally
                {
                    await session.DisposeAsync().ConfigureAwait(false);
                }

                if (!await server.WaitForAllClosedAsync(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false))
                {
                    throw new InvalidOperationException(scenario + ": a connection stayed open after the session was disposed.");
                }

                ExpectNoScriptFailures(scenario, server);
            }).ConfigureAwait(false);
        }

        private static async Task RunV42Async(
            string scenario,
            Func<MisbehavingRpcServerConnection, RpcMessageEnvelope, CancellationToken, Task<bool>> misbehavior,
            TimeSpan responseTimeout,
            Func<OpenNfsClient, MisbehavingRpcServer, CancellationToken, Task> exercise,
            CancellationToken cancellationToken)
        {
            await RunGuardedAsync(scenario, async () =>
            {
                await using MisbehavingRpcServer server = MisbehavingRpcServer.Start(OnFirstExchangeId(misbehavior));
                OpenNfsClient client = await CreateClientAsync(server.Port, responseTimeout, 1, cancellationToken).ConfigureAwait(false);
                try
                {
                    await exercise(client, server, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    await client.DisposeAsync().ConfigureAwait(false);
                    throw;
                }

                await DisposeAndExpectClosedAsync(scenario, client, server, cancellationToken).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }

        private static Task IoAdviseAsync(OpenNfsClient client, CancellationToken cancellationToken)
        {
            return client.Files.IoAdviseV42Async(new byte[] { 1, 2, 3, 4 }, 0, 4096, null, cancellationToken);
        }

        private static async Task ExecuteV42ResetAsync(CancellationToken cancellationToken)
        {
            await RunV42Async(
                "V42Reset",
                (connection, call, token) =>
                {
                    connection.Reset();
                    return Task.FromResult(false);
                },
                LongTimeout,
                async (client, server, token) =>
                {
                    await ExpectFailureAsync<OpenNfsClientIoException>("V42Reset", () => IoAdviseAsync(client, token), FailFast).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV42HugeFragmentAsync(CancellationToken cancellationToken)
        {
            await RunV42Async(
                "V42HugeFragment",
                async (connection, call, token) =>
                {
                    await connection.SendFragmentHeaderAsync(0xFFFFFF00U, token).ConfigureAwait(false);
                    return await SilenceAfterAsync(connection, token).ConfigureAwait(false);
                },
                ShortTimeout,
                async (client, server, token) =>
                {
                    long allocated = await MeasureAllocatedBytesAsync(async () =>
                    {
                        await ExpectFailureAsync<OpenNfsClientIoException>("V42HugeFragment", () => IoAdviseAsync(client, token), ShortTimeout + Slack).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                    if (allocated > AllocationBudgetBytes)
                    {
                        throw new InvalidOperationException("V42HugeFragment: the client allocated " + allocated + " bytes facing a 0x7FFFFF00 fragment header.");
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV42StallCancellationAsync(CancellationToken cancellationToken)
        {
            await RunV42Async(
                "V42StallCancel",
                (connection, call, token) => SilenceAfterAsync(connection, token),
                LongTimeout,
                async (client, server, token) =>
                {
                    await ExpectCancellationAsync("V42StallCancel", cancelToken => IoAdviseAsync(client, cancelToken)).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteV42WrongXidAsync(CancellationToken cancellationToken)
        {
            await RunV42Async(
                "V42WrongXid",
                async (connection, call, token) =>
                {
                    await connection.SendSuccessReplyAsync(unchecked(call.Header.xid + 7919U), MisbehavingNfsV41Replies.BuildReplyPayload(call), token).ConfigureAwait(false);
                    await MisbehavingNfsV41Replies.ReplyWellAsync(connection, call, token).ConfigureAwait(false);
                    return true;
                },
                LongTimeout,
                async (client, server, token) =>
                {
                    // The fake server answers the IO_ADVISE COMPOUND with SEQUENCE only, so the typed decode fails; what matters is
                    // that the session was set up past the wrong-xid reply (EXCHANGE_ID, CREATE_SESSION, then the sequenced call).
                    await ExpectFailureAsync<OpenNfsClientException>("V42WrongXid", () => IoAdviseAsync(client, token), FailFast).ConfigureAwait(false);
                    int calls = server.Connections[0].CallsRead;
                    if (calls != 3)
                    {
                        throw new InvalidOperationException("V42WrongXid: expected EXCHANGE_ID, CREATE_SESSION, and the sequenced call on one connection; the server read " + calls + " calls on " + server.AcceptedCount + " connections.");
                    }
                },
                cancellationToken).ConfigureAwait(false);
        }
    }
}
