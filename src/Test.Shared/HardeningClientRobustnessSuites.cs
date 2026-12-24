namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Client.Raw;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.HardeningClientRobustnessSupport;

    /// <summary>
    /// The OpenNFS client against a misbehaving fake ONC RPC server (RFC 5531 Section 11 record marking): wrong xids, truncated
    /// and garbage records, huge fragment headers, fragment floods, stalls, and resets. Every case requires a specific exception
    /// type, the configured timeout or the caller's cancellation to be honoured, no unobserved task exceptions, every socket
    /// closed after dispose, and a fresh call on the same client to reconnect and succeed against a well-behaved reply.
    /// </summary>
    internal static class HardeningClientRobustnessSuites
    {
        internal const string SuiteId = "HardeningClientRobustnessSuites";

        internal static TestSuiteDescriptor Create()
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>
            {
                Case("WrongXidThenNothingTimesOut", "A reply with a wrong xid is discarded; the call times out (RFC 5531 Section 9) and a fresh call on the kept connection succeeds", ExecuteWrongXidThenNothingAsync),
                Case("WrongXidThenNothingHonoursCancellation", "A call waiting behind a wrong-xid reply returns OperationCanceledException soon after the caller cancels", ExecuteWrongXidCancellationAsync),
                Case("WrongXidThenRightReplySucceeds", "A wrong-xid reply followed by the right one completes the call with the right reply", ExecuteWrongXidThenRightAsync),
                Case("TruncatedReplyThenCloseFailsFast", "A fragment header promising more bytes than arrive before the server closes fails the call at once with OpenNfsClientIoException", ExecuteTruncatedThenCloseAsync),
                Case("TruncatedReplyStaysOpenTimesOut", "A truncated record on a connection that stays open times out and the client closes that connection", ExecuteTruncatedStaysOpenAsync),
                Case("TruncatedReplyStaysOpenHonoursCancellation", "A call stuck in a truncated record returns OperationCanceledException soon after the caller cancels", ExecuteTruncatedCancellationAsync),
                Case("RandomBytesFailCleanly", "Random bytes instead of a record-marked reply fail the call with OpenNfsClientIoException within the timeout", ExecuteRandomBytesAsync),
                Case("NonRpcRecordFailsFast", "A well-framed record that is not an RPC message fails the call at once and closes the connection", ExecuteNonRpcRecordAsync),
                Case("InvalidReplyStatFailsFast", "A REPLY with an undefined reply_stat discriminant fails the call at once with a client exception", ExecuteInvalidReplyStatAsync),
                Case("CallInsteadOfReplyTimesOut", "A CALL message carrying the request xid is not taken as the reply; the call times out", ExecuteCallInsteadOfReplyAsync),
                AllocationCase("HugeFragment7FFFFFFFFailsWithoutAllocating", "A last-fragment header of length 0x7FFFFFFF followed by nothing fails cleanly without allocating a buffer of that size", ExecuteHugeFragmentMaxAsync),
                AllocationCase("HugeFragment7FFFFF00FailsWithoutAllocating", "A last-fragment header of length 0x7FFFFF00 followed by nothing fails cleanly without allocating a buffer of that size", ExecuteHugeFragmentNearMaxAsync),
                AllocationCase("HugeFragmentUnderRaisedLimitGrowsOnlyAsDataArrives", "With the reply limit raised to int.MaxValue a 0x7FFFFF00 header followed by 1 MiB and a stall times out with a small allocation", ExecuteHugeFragmentRaisedLimitAsync),
                AllocationCase("FragmentFloodOverReplyLimitFailsFast", "One-byte non-last fragments past MaximumReplyRecordLength fail the call at once with OpenNfsClientIoException (RpcRecordLimitException)", ExecuteFragmentFloodOverLimitAsync),
                Case("MaximumReplyRecordLengthSettingIsValidated", "MaximumReplyRecordLength defaults to 16842752, accepts 4096 through int.MaxValue, and rejects smaller values", ExecuteReplyLimitSettingAsync),
                Case("ZeroLengthFragmentFloodTimesOut", "Many zero-length non-last fragments followed by nothing time out without unbounded memory", ExecuteZeroLengthFloodAsync),
                Case("StallAfterAcceptTimesOut", "A server that accepts and never replies times out and the client closes the black-holed connection", ExecuteStallAfterAcceptAsync),
                Case("StallAfterAcceptHonoursCancellation", "A call to a server that never replies returns OperationCanceledException soon after the caller cancels", ExecuteStallAfterAcceptCancellationAsync),
                Case("StallMidRecordTimesOut", "A server that sends a header and half a body then stalls times out and the client closes the connection", ExecuteStallMidRecordAsync),
                Case("StallMidRecordHonoursCancellation", "A call stuck mid-record returns OperationCanceledException soon after the caller cancels", ExecuteStallMidRecordCancellationAsync),
                Case("ResetBeforeReplyFailsFast", "A connection reset (RST) after the call arrives fails the call at once with OpenNfsClientIoException", ExecuteResetBeforeReplyAsync),
                Case("ResetDuringReplyFailsFast", "A connection reset in the middle of a reply fails the call at once with OpenNfsClientIoException", ExecuteResetDuringReplyAsync),
                Case("RetryPolicyRecoversFromReset", "With three attempts an idempotent call survives a reset by reconnecting on the next attempt", ExecuteRetryRecoversAsync),
                Case("CompletedCallsLeaveNoResponseTimersBehind", "300 successful calls with a 60 s response timeout leave no per-call timers queued (Timer.ActiveCount stays flat)", ExecuteNoTimerLeakAsync),
                Case("CancelDuringBlockedWriteClosesConnection", "Cancelling a call whose 32 MiB request is stuck in a write to a server that does not read returns OperationCanceledException and closes that connection at once", ExecuteCancelDuringBlockedWriteAsync),
                Case("V40CompoundWrongXidAndResetAndStall", "The NFSv4.0 COMPOUND path shares the pooled connection behavior: wrong xid, reset, and stall all fail cleanly and recover", ExecuteV40Async),
            };
            cases.AddRange(HardeningClientSessionCases.Create());

            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Hardening: client against a misbehaving RPC server",
                cases: cases);
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: cancellationToken => AllocationMeasurementGate.RunSharedAsync(execute, cancellationToken));
        }

        // A case that measures process-wide allocations runs with no other case of the suite in flight.
        private static TestCaseDescriptor AllocationCase(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: cancellationToken => AllocationMeasurementGate.RunExclusiveAsync(execute, cancellationToken));
        }

        private static Func<MisbehavingRpcServerConnection, CancellationToken, Task> FirstCallMisbehaves(Func<MisbehavingRpcServerConnection, RpcMessageEnvelope, CancellationToken, Task> misbehavior)
        {
            return async (connection, cancellationToken) =>
            {
                if (connection.Index == 0)
                {
                    RpcMessageEnvelope call = await connection.ReadRequiredCallAsync(cancellationToken).ConfigureAwait(false);
                    await misbehavior(connection, call, cancellationToken).ConfigureAwait(false);
                    if (connection.ServerClosed)
                    {
                        return;
                    }
                }

                await ServeWellAsync(connection, cancellationToken).ConfigureAwait(false);
            };
        }

        private static async Task RunAsync(
            string scenario,
            Func<MisbehavingRpcServerConnection, RpcMessageEnvelope, CancellationToken, Task> misbehavior,
            TimeSpan responseTimeout,
            int maximumAttempts,
            Func<OpenNfsClient, MisbehavingRpcServer, CancellationToken, Task> exercise,
            CancellationToken cancellationToken,
            Func<OpenNfsClientBuilder, OpenNfsClientBuilder>? configure = null)
        {
            await RunGuardedAsync(scenario, async () =>
            {
                await using MisbehavingRpcServer server = MisbehavingRpcServer.Start(FirstCallMisbehaves(misbehavior));
                OpenNfsClient client = await CreateClientAsync(server.Port, responseTimeout, maximumAttempts, cancellationToken, configure).ConfigureAwait(false);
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

        private static async Task ExpectFreshCallSucceedsAsync(string scenario, OpenNfsClient client, CancellationToken cancellationToken)
        {
            try
            {
                await NullV3Async(client, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(scenario + ": a fresh call after the failure did not succeed against a well-behaved reply: " + exception.Message, exception);
            }
        }

        private static async Task TimeoutThenRecoverAsync(string scenario, Func<MisbehavingRpcServerConnection, RpcMessageEnvelope, CancellationToken, Task> misbehavior, CancellationToken cancellationToken)
        {
            await RunAsync(scenario, misbehavior, ShortTimeout, 1, async (client, server, token) =>
            {
                await ExpectTimeoutAsync(scenario, () => NullV3Async(client, token), ShortTimeout).ConfigureAwait(false);
                await ExpectFreshCallSucceedsAsync(scenario, client, token).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task CancelThenRecoverAsync(string scenario, Func<MisbehavingRpcServerConnection, RpcMessageEnvelope, CancellationToken, Task> misbehavior, CancellationToken cancellationToken)
        {
            await RunAsync(scenario, misbehavior, LongTimeout, 1, async (client, server, token) =>
            {
                await ExpectCancellationAsync(scenario, cancelToken => NullV3Async(client, cancelToken)).ConfigureAwait(false);
                await ExpectFreshCallSucceedsAsync(scenario, client, token).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task FailFastThenRecoverAsync<TException>(string scenario, Func<MisbehavingRpcServerConnection, RpcMessageEnvelope, CancellationToken, Task> misbehavior, CancellationToken cancellationToken)
            where TException : Exception
        {
            await RunAsync(scenario, misbehavior, LongTimeout, 1, async (client, server, token) =>
            {
                await ExpectFailureAsync<TException>(scenario, () => NullV3Async(client, token), FailFast).ConfigureAwait(false);
                await ExpectFreshCallSucceedsAsync(scenario, client, token).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        private static Task WrongXidAsync(MisbehavingRpcServerConnection connection, RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            return connection.SendSuccessReplyAsync(unchecked(call.Header.xid + 7919U), Array.Empty<byte>(), cancellationToken);
        }

        private static Task StallAsync(MisbehavingRpcServerConnection connection, RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        private static async Task SendHalfReplyAsync(MisbehavingRpcServerConnection connection, RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            byte[] reply = RpcMessageCodec.Encode(MisbehavingRpcServerConnection.CreateSuccessReply(call.Header.xid, new byte[64]));
            await connection.SendFragmentHeaderAsync(0x80000000U | (uint)reply.Length, cancellationToken).ConfigureAwait(false);
            await connection.SendRawAsync(reply.AsMemory(0, reply.Length / 2), cancellationToken).ConfigureAwait(false);
        }

        private static Task ExecuteWrongXidThenNothingAsync(CancellationToken cancellationToken)
        {
            return TimeoutThenRecoverAsync("WrongXidThenNothing", WrongXidAsync, cancellationToken);
        }

        private static Task ExecuteWrongXidCancellationAsync(CancellationToken cancellationToken)
        {
            return CancelThenRecoverAsync("WrongXidThenNothingCancel", WrongXidAsync, cancellationToken);
        }

        private static Task ExecuteWrongXidThenRightAsync(CancellationToken cancellationToken)
        {
            return RunAsync(
                "WrongXidThenRight",
                async (connection, call, token) =>
                {
                    await WrongXidAsync(connection, call, token).ConfigureAwait(false);
                    await ReplyWellAsync(connection, call, token).ConfigureAwait(false);
                },
                LongTimeout,
                1,
                async (client, server, token) =>
                {
                    OpenNfsV3ProcedureReply reply = await NullV3Async(client, token).ConfigureAwait(false);
                    reply.EnsureAcceptedSuccessWithoutPayload();
                    if (server.AcceptedCount != 1)
                    {
                        throw new InvalidOperationException("WrongXidThenRight: expected one connection but the client opened " + server.AcceptedCount + ".");
                    }
                },
                cancellationToken);
        }

        private static Task ExecuteTruncatedThenCloseAsync(CancellationToken cancellationToken)
        {
            return FailFastThenRecoverAsync<OpenNfsClientIoException>(
                "TruncatedThenClose",
                async (connection, call, token) =>
                {
                    await connection.SendFragmentHeaderAsync(0x80000000U | 100U, token).ConfigureAwait(false);
                    await connection.SendRawAsync(new byte[20], token).ConfigureAwait(false);
                    connection.CloseGracefully();
                },
                cancellationToken);
        }

        private static Task ExecuteTruncatedStaysOpenAsync(CancellationToken cancellationToken)
        {
            return TimeoutThenRecoverAsync("TruncatedStaysOpen", SendHalfReplyAsync, cancellationToken);
        }

        private static Task ExecuteTruncatedCancellationAsync(CancellationToken cancellationToken)
        {
            return CancelThenRecoverAsync("TruncatedStaysOpenCancel", SendHalfReplyAsync, cancellationToken);
        }

        private static Task ExecuteRandomBytesAsync(CancellationToken cancellationToken)
        {
            return RunAsync(
                "RandomBytes",
                (connection, call, token) =>
                {
                    Random random = new Random(5531);
                    byte[] noise = new byte[256];
                    random.NextBytes(noise);
                    return connection.SendRawAsync(noise, token);
                },
                ShortTimeout,
                1,
                async (client, server, token) =>
                {
                    // Depending on the first four random bytes this is a short garbage record (fails at once) or a long
                    // fragment that never completes (times out); either way the failure is an OpenNfsClientIoException in time.
                    await ExpectFailureAsync<OpenNfsClientIoException>("RandomBytes", () => NullV3Async(client, token), ShortTimeout + Slack).ConfigureAwait(false);
                    await ExpectFreshCallSucceedsAsync("RandomBytes", client, token).ConfigureAwait(false);
                },
                cancellationToken);
        }

        private static Task ExecuteNonRpcRecordAsync(CancellationToken cancellationToken)
        {
            return FailFastThenRecoverAsync<OpenNfsClientException>(
                "NonRpcRecord",
                (connection, call, token) => connection.SendRecordAsync(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01 }, token),
                cancellationToken);
        }

        private static Task ExecuteInvalidReplyStatAsync(CancellationToken cancellationToken)
        {
            return FailFastThenRecoverAsync<OpenNfsClientException>(
                "InvalidReplyStat",
                (connection, call, token) =>
                {
                    XdrWriter writer = new XdrWriter();
                    writer.WriteUInt32(call.Header.xid);
                    writer.WriteUInt32(1U);
                    writer.WriteUInt32(9U);
                    writer.WriteUInt32(0U);
                    return connection.SendRecordAsync(writer.ToArray(), token);
                },
                cancellationToken);
        }

        private static Task ExecuteCallInsteadOfReplyAsync(CancellationToken cancellationToken)
        {
            return TimeoutThenRecoverAsync(
                "CallInsteadOfReply",
                (connection, call, token) => connection.SendMessageAsync(
                    RpcMessageFactory.CreateCall(
                        xid: call.Header.xid,
                        program: 100003,
                        version: 3,
                        procedure: 0,
                        credential: RpcAuthenticationCodec.CreateNone(),
                        verifier: RpcAuthenticationCodec.CreateNone(),
                        procedurePayload: Array.Empty<byte>()),
                    token),
                cancellationToken);
        }

        private static Task ExecuteHugeFragmentMaxAsync(CancellationToken cancellationToken)
        {
            return HugeFragmentAsync("HugeFragment7FFFFFFF", 0xFFFFFFFFU, cancellationToken);
        }

        private static Task ExecuteHugeFragmentNearMaxAsync(CancellationToken cancellationToken)
        {
            return HugeFragmentAsync("HugeFragment7FFFFF00", 0xFFFFFF00U, cancellationToken);
        }

        private static Task ExecuteHugeFragmentRaisedLimitAsync(CancellationToken cancellationToken)
        {
            return RunAsync(
                "HugeFragmentRaisedLimit",
                async (connection, call, token) =>
                {
                    await connection.SendFragmentHeaderAsync(0xFFFFFF00U, token).ConfigureAwait(false);
                    await connection.SendRawAsync(new byte[1024 * 1024], token).ConfigureAwait(false);
                },
                ShortTimeout,
                1,
                async (client, server, token) =>
                {
                    long allocated = await MeasureAllocatedBytesAsync(async () =>
                    {
                        await ExpectTimeoutAsync("HugeFragmentRaisedLimit", () => NullV3Async(client, token), ShortTimeout).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                    if (allocated > AllocationBudgetBytes)
                    {
                        throw new InvalidOperationException("HugeFragmentRaisedLimit: the client allocated " + allocated + " bytes for 1 MiB of a record declared as 0x7FFFFF00 bytes.");
                    }

                    await ExpectFreshCallSucceedsAsync("HugeFragmentRaisedLimit", client, token).ConfigureAwait(false);
                },
                cancellationToken,
                builder => builder.WithMaximumReplyRecordLength(int.MaxValue));
        }

        private static Task ExecuteFragmentFloodOverLimitAsync(CancellationToken cancellationToken)
        {
            return RunAsync(
                "FragmentFloodOverLimit",
                (connection, call, token) =>
                {
                    byte[] flood = new byte[5 * 70000];
                    for (int offset = 0; offset < flood.Length; offset += 5)
                    {
                        flood[offset + 3] = 1;
                    }

                    return connection.SendRawAsync(flood, token);
                },
                LongTimeout,
                1,
                async (client, server, token) =>
                {
                    OpenNfsClientIoException? failure = null;
                    long allocated = await MeasureAllocatedBytesAsync(async () =>
                    {
                        failure = await ExpectFailureAsync<OpenNfsClientIoException>("FragmentFloodOverLimit", () => NullV3Async(client, token), FailFast).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                    if (allocated > FragmentFloodBudgetBytes)
                    {
                        throw new InvalidOperationException("FragmentFloodOverLimit: the client allocated " + allocated + " bytes reassembling 65536 one-byte fragments; the budget is " + FragmentFloodBudgetBytes + ".");
                    }

                    if (failure is null || !HasInner<OpenNFS.Rpc.Transport.RpcRecordLimitException>(failure))
                    {
                        throw new InvalidOperationException("FragmentFloodOverLimit: expected an RpcRecordLimitException inside the failure: " + failure);
                    }

                    await ExpectFreshCallSucceedsAsync("FragmentFloodOverLimit", client, token).ConfigureAwait(false);
                },
                cancellationToken,
                builder => builder.WithMaximumReplyRecordLength(65536));
        }

        private static Task ExecuteReplyLimitSettingAsync(CancellationToken cancellationToken)
        {
            OpenNfsClientSettings defaults = new OpenNfsClientBuilder().BuildSettings();
            if (defaults.MaximumReplyRecordLength != 16842752 || OpenNfsClientSettings.DefaultMaximumReplyRecordLength != 16842752)
            {
                throw new InvalidOperationException("Expected the default maximum reply record length of 16842752 bytes, got " + defaults.MaximumReplyRecordLength + ".");
            }

            if (new OpenNfsClientBuilder().WithMaximumReplyRecordLength(4096).BuildSettings().MaximumReplyRecordLength != 4096
                || new OpenNfsClientBuilder().WithMaximumReplyRecordLength(int.MaxValue).BuildSettings().MaximumReplyRecordLength != int.MaxValue)
            {
                throw new InvalidOperationException("Expected MaximumReplyRecordLength to accept 4096 and int.MaxValue.");
            }

            try
            {
                new OpenNfsClientBuilder().WithMaximumReplyRecordLength(4095);
                throw new InvalidOperationException("Expected WithMaximumReplyRecordLength(4095) to be rejected.");
            }
            catch (ArgumentOutOfRangeException)
            {
            }

            return Task.CompletedTask;
        }

        internal static Task HugeFragmentAsync(string scenario, uint rawHeader, CancellationToken cancellationToken, Func<OpenNfsClientBuilder, OpenNfsClientBuilder>? configure = null)
        {
            return RunAsync(
                scenario,
                (connection, call, token) => connection.SendFragmentHeaderAsync(rawHeader, token),
                ShortTimeout,
                1,
                async (client, server, token) =>
                {
                    long allocated = await MeasureAllocatedBytesAsync(async () =>
                    {
                        await ExpectFailureAsync<OpenNfsClientIoException>(scenario, () => NullV3Async(client, token), ShortTimeout + Slack).ConfigureAwait(false);
                    }).ConfigureAwait(false);
                    if (allocated > AllocationBudgetBytes)
                    {
                        throw new InvalidOperationException(scenario + ": the client allocated " + allocated + " bytes facing a fragment header of 0x" + rawHeader.ToString("X8") + "; the budget is " + AllocationBudgetBytes + ".");
                    }

                    await ExpectFreshCallSucceedsAsync(scenario, client, token).ConfigureAwait(false);
                },
                cancellationToken,
                configure);
        }

        private static Task ExecuteZeroLengthFloodAsync(CancellationToken cancellationToken)
        {
            return TimeoutThenRecoverAsync(
                "ZeroLengthFlood",
                (connection, call, token) => connection.SendRawAsync(new byte[4 * 50000], token),
                cancellationToken);
        }

        private static Task ExecuteStallAfterAcceptAsync(CancellationToken cancellationToken)
        {
            return RunAsync("StallAfterAccept", StallAsync, ShortTimeout, 1, async (client, server, token) =>
            {
                await ExpectTimeoutAsync("StallAfterAccept", () => NullV3Async(client, token), ShortTimeout).ConfigureAwait(false);
                MisbehavingRpcServerConnection first = server.Connections[0];
                Task finished = await Task.WhenAny(first.Closed, Task.Delay(Slack, token)).ConfigureAwait(false);
                if (finished != first.Closed)
                {
                    throw new InvalidOperationException("StallAfterAccept: the client kept the black-holed connection open after the call timed out.");
                }

                await ExpectFreshCallSucceedsAsync("StallAfterAccept", client, token).ConfigureAwait(false);
            }, cancellationToken);
        }

        private static Task ExecuteStallAfterAcceptCancellationAsync(CancellationToken cancellationToken)
        {
            return CancelThenRecoverAsync("StallAfterAcceptCancel", StallAsync, cancellationToken);
        }

        private static Task ExecuteStallMidRecordAsync(CancellationToken cancellationToken)
        {
            return RunAsync("StallMidRecord", SendHalfReplyAsync, ShortTimeout, 1, async (client, server, token) =>
            {
                await ExpectTimeoutAsync("StallMidRecord", () => NullV3Async(client, token), ShortTimeout).ConfigureAwait(false);
                MisbehavingRpcServerConnection first = server.Connections[0];
                Task finished = await Task.WhenAny(first.Closed, Task.Delay(Slack, token)).ConfigureAwait(false);
                if (finished != first.Closed)
                {
                    throw new InvalidOperationException("StallMidRecord: the client kept the connection open after the call timed out mid-record.");
                }

                await ExpectFreshCallSucceedsAsync("StallMidRecord", client, token).ConfigureAwait(false);
            }, cancellationToken);
        }

        private static Task ExecuteStallMidRecordCancellationAsync(CancellationToken cancellationToken)
        {
            return CancelThenRecoverAsync("StallMidRecordCancel", SendHalfReplyAsync, cancellationToken);
        }

        private static Task ExecuteResetBeforeReplyAsync(CancellationToken cancellationToken)
        {
            return FailFastThenRecoverAsync<OpenNfsClientIoException>(
                "ResetBeforeReply",
                (connection, call, token) =>
                {
                    connection.Reset();
                    return Task.CompletedTask;
                },
                cancellationToken);
        }

        private static Task ExecuteResetDuringReplyAsync(CancellationToken cancellationToken)
        {
            return FailFastThenRecoverAsync<OpenNfsClientIoException>(
                "ResetDuringReply",
                async (connection, call, token) =>
                {
                    await SendHalfReplyAsync(connection, call, token).ConfigureAwait(false);
                    await Task.Delay(50, token).ConfigureAwait(false);
                    connection.Reset();
                },
                cancellationToken);
        }

        private static Task ExecuteRetryRecoversAsync(CancellationToken cancellationToken)
        {
            return RunAsync(
                "RetryRecoversFromReset",
                (connection, call, token) =>
                {
                    connection.Reset();
                    return Task.CompletedTask;
                },
                LongTimeout,
                3,
                async (client, server, token) =>
                {
                    await NullV3Async(client, token).ConfigureAwait(false);
                    if (server.AcceptedCount != 2)
                    {
                        throw new InvalidOperationException("RetryRecoversFromReset: expected the retry on a second connection but the server accepted " + server.AcceptedCount + ".");
                    }
                },
                cancellationToken);
        }

        private static Task ExecuteNoTimerLeakAsync(CancellationToken cancellationToken)
        {
            return RunAsync(
                "NoTimerLeak",
                (connection, call, token) => ReplyWellAsync(connection, call, token),
                TimeSpan.FromSeconds(60),
                1,
                async (client, server, token) =>
                {
                    await NullV3Async(client, token).ConfigureAwait(false);
                    long before = Timer.ActiveCount;
                    for (int index = 0; index < 300; index++)
                    {
                        await NullV3Async(client, token).ConfigureAwait(false);
                    }

                    long growth = Timer.ActiveCount - before;
                    if (growth > 50)
                    {
                        throw new InvalidOperationException("NoTimerLeak: 300 completed calls left " + growth + " more active timers; each call's response-timeout timer outlived the call.");
                    }
                },
                cancellationToken);
        }

        private static async Task ExecuteCancelDuringBlockedWriteAsync(CancellationToken cancellationToken)
        {
            const string scenario = "CancelDuringBlockedWrite";
            await RunGuardedAsync(scenario, async () =>
            {
                // Set once the caller has cancelled. Until then the first connection is not read, so the client's large write
                // fills the socket buffers and blocks; afterwards the server drains it and sees the client's close. A fixed
                // stall either ended before the cancel or outlasted the three seconds the server gets to see the close.
                TaskCompletionSource<bool> callCancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                await using MisbehavingRpcServer server = MisbehavingRpcServer.Start(async (connection, token) =>
                {
                    if (connection.Index == 0)
                    {
                        await callCancelled.Task.WaitAsync(token).ConfigureAwait(false);
                        return;
                    }

                    await ServeWellAsync(connection, token).ConfigureAwait(false);
                });
                OpenNfsClient client = await CreateClientAsync(server.Port, TimeSpan.FromSeconds(5), 1, cancellationToken).ConfigureAwait(false);
                try
                {
                    byte[] payload = new byte[32 * 1024 * 1024];
                    // Framing a 32 MiB record takes a while on a slow runner, so the cancel comes late enough that the
                    // write has started and blocked; a cancel before the write begins leaves a clean connection open.
                    await ExpectCancellationAsync(
                        scenario,
                        BlockedWriteCancelDelay,
                        token => client.ExecuteV3ProcedureAsync(
                            new OpenNfsV3ProcedureRequest(0, payload, OpenNfsRetryMode.UseClientPolicy),
                            OpenNfsOperationIdempotency.Idempotent,
                            token)).ConfigureAwait(false);
                    callCancelled.TrySetResult(true);

                    System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
                    while (OpenPooledConnections(client) != 0 && waited.Elapsed < TimeSpan.FromMilliseconds(800))
                    {
                        await Task.Delay(20, cancellationToken).ConfigureAwait(false);
                    }

                    if (OpenPooledConnections(client) != 0)
                    {
                        throw new InvalidOperationException(scenario + ": the connection with the half-written request was still open 800 ms after the caller cancelled.");
                    }

                    await ExpectFreshCallSucceedsAsync(scenario, client, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    callCancelled.TrySetResult(true);
                    await client.DisposeAsync().ConfigureAwait(false);
                    throw;
                }

                await DisposeAndExpectClosedAsync(scenario, client, server, cancellationToken).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }

        private static async Task ExecuteV40Async(CancellationToken cancellationToken)
        {
            Func<MisbehavingRpcServerConnection, RpcMessageEnvelope, CancellationToken, Task>[] misbehaviors = new Func<MisbehavingRpcServerConnection, RpcMessageEnvelope, CancellationToken, Task>[]
            {
                WrongXidAsync,
                (connection, call, token) =>
                {
                    connection.Reset();
                    return Task.CompletedTask;
                },
                StallAsync,
            };
            string[] names = new string[] { "V40WrongXid", "V40Reset", "V40Stall" };

            for (int index = 0; index < misbehaviors.Length; index++)
            {
                string scenario = names[index];
                await RunAsync(scenario, misbehaviors[index], ShortTimeout, 1, async (client, server, token) =>
                {
                    await ExpectFailureAsync<OpenNfsClientIoException>(scenario, () => CompoundV40Async(client, token), ShortTimeout + Slack).ConfigureAwait(false);
                    await CompoundV40Async(client, token).ConfigureAwait(false);
                }, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
