namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Client.Compound;
    using OpenNFS.Client.Internal;
    using OpenNFS.Client.Raw;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Shared helpers for the client robustness cases: client construction with short timeouts, the probe calls, timing and
    /// exception-type assertions, the unobserved-task-exception guard, and the closed-connection check after dispose.
    /// </summary>
    internal static class HardeningClientRobustnessSupport
    {
        /// <summary>
        /// Short per-call response timeout used by the timeout cases.
        /// </summary>
        internal static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(300);

        /// <summary>
        /// Long per-call response timeout used by the fail-fast and cancellation cases (they must finish well before it).
        /// </summary>
        internal static readonly TimeSpan LongTimeout = TimeSpan.FromSeconds(8);

        /// <summary>
        /// Allowed slack over a configured timeout.
        /// </summary>
        internal static readonly TimeSpan Slack = TimeSpan.FromSeconds(2);

        /// <summary>
        /// Delay before the caller's token is cancelled in the cancellation cases.
        /// </summary>
        internal static readonly TimeSpan CancelDelay = TimeSpan.FromMilliseconds(200);

        /// <summary>
        /// Delay before cancelling a call whose large request must already be blocked in its write.
        /// </summary>
        internal static readonly TimeSpan BlockedWriteCancelDelay = TimeSpan.FromMilliseconds(1500);

        /// <summary>
        /// Bound for a failure that must not wait for a timeout.
        /// </summary>
        internal static readonly TimeSpan FailFast = TimeSpan.FromSeconds(2);

        /// <summary>
        /// Largest managed allocation tolerated while the client faces a huge fragment header.
        /// </summary>
        internal const long AllocationBudgetBytes = 64L * 1024L * 1024L;

        /// <summary>
        /// Largest managed allocation tolerated while the client reassembles a 64 KiB record sent as one-byte fragments. A
        /// buffer that grows by one fragment at a time copies the record once per fragment (about 2 GiB here); amortized
        /// doubling stays far below this.
        /// </summary>
        internal const long FragmentFloodBudgetBytes = 256L * 1024L * 1024L;

        internal static async Task<OpenNfsClient> CreateClientAsync(
            int port,
            TimeSpan responseTimeout,
            int maximumAttempts,
            CancellationToken cancellationToken,
            Func<OpenNfsClientBuilder, OpenNfsClientBuilder>? configure = null)
        {
            OpenNfsClientBuilder builder = new OpenNfsClientBuilder()
                .WithPrimaryEndpoint("127.0.0.1", port)
                .WithConnectionTimeout(TimeSpan.FromSeconds(2))
                .WithResponseTimeout(responseTimeout)
                .WithRetryPolicy(maximumAttempts, TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50), useExponentialBackoff: false);
            if (configure is not null)
            {
                builder = configure(builder);
            }

            OpenNfsClient client = builder.Build();
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return client;
        }

        /// <summary>
        /// Sends NFSv3 NULL (procedure 0) through the pooled TCP path.
        /// </summary>
        internal static Task<OpenNfsV3ProcedureReply> NullV3Async(OpenNfsClient client, CancellationToken cancellationToken)
        {
            return client.ExecuteV3ProcedureAsync(
                new OpenNfsV3ProcedureRequest(0, Array.Empty<byte>(), OpenNfsRetryMode.UseClientPolicy),
                OpenNfsOperationIdempotency.Idempotent,
                cancellationToken);
        }

        /// <summary>
        /// Sends an NFSv4.0 COMPOUND (PUTROOTFH) through the pooled TCP path.
        /// </summary>
        internal static Task<OpenNfsCompoundReply> CompoundV40Async(OpenNfsClient client, CancellationToken cancellationToken)
        {
            return client.ExecuteCompoundAsync(
                new OpenNfsCompoundRequest(
                    OpenNfsProtocolVersion.Nfs40,
                    "hardening",
                    new OpenNfsCompoundOperation[] { new OpenNfsCompoundOperation((uint)nfs_opnum4.OP_PUTROOTFH, Array.Empty<byte>()) }),
                OpenNfsOperationIdempotency.Idempotent,
                cancellationToken);
        }

        /// <summary>
        /// Gets the pooled TCP connection count of a client built by <see cref="CreateClientAsync"/>.
        /// </summary>
        internal static int OpenPooledConnections(OpenNfsClient client)
        {
            return ((OpenNfsNetworkRpcExecutor)client.RpcExecutor).TcpPool.OpenConnectionCount;
        }

        /// <summary>
        /// Answers a v3 or v4.0 call the way a well-behaved server would (empty NULL result, or an empty successful COMPOUND).
        /// </summary>
        internal static Task ReplyWellAsync(MisbehavingRpcServerConnection connection, RpcMessageEnvelope call, CancellationToken cancellationToken)
        {
            uint version = call.Header.body?.cbody?.vers ?? 0;
            byte[] payload = version == 4 ? BuildEmptyCompoundPayload() : Array.Empty<byte>();
            return connection.SendSuccessReplyAsync(call.Header.xid, payload, cancellationToken);
        }

        /// <summary>
        /// Answers every call well until the client closes the connection.
        /// </summary>
        internal static async Task ServeWellAsync(MisbehavingRpcServerConnection connection, CancellationToken cancellationToken)
        {
            while (true)
            {
                RpcMessageEnvelope? call = await connection.ReadCallAsync(cancellationToken).ConfigureAwait(false);
                if (call is null)
                {
                    return;
                }

                await ReplyWellAsync(connection, call, cancellationToken).ConfigureAwait(false);
            }
        }

        internal static byte[] BuildEmptyCompoundPayload()
        {
            COMPOUND4res compound = new COMPOUND4res
            {
                status = nfsstat4.NFS4_OK,
                tag = new utf8str_cs { Value = new utf8string { Value = Array.Empty<byte>() } },
                resarray = Array.Empty<nfs_resop4>(),
            };
            XdrWriter writer = new XdrWriter();
            compound.WriteTo(writer);
            return writer.ToArray();
        }

        /// <summary>
        /// Runs <paramref name="action"/>, requires it to throw <typeparamref name="TException"/> (or a subtype) within
        /// <paramref name="maximumElapsed"/>, and returns the exception. A hang is reported instead of waited out.
        /// </summary>
        internal static async Task<TException> ExpectFailureAsync<TException>(string scenario, Func<Task> action, TimeSpan maximumElapsed)
            where TException : Exception
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            Task task = action();
            Task finished = await Task.WhenAny(task, Task.Delay(maximumElapsed + TimeSpan.FromSeconds(10))).ConfigureAwait(false);
            if (finished != task)
            {
                _ = task.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default);
                throw new InvalidOperationException(scenario + ": the client call hung for more than " + (maximumElapsed + TimeSpan.FromSeconds(10)) + ".");
            }

            stopwatch.Stop();
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                if (exception is not TException typed)
                {
                    throw new InvalidOperationException(
                        scenario + ": expected " + typeof(TException).Name + " but the client threw " + exception.GetType().FullName + ": " + exception.Message,
                        exception);
                }

                if (stopwatch.Elapsed > maximumElapsed)
                {
                    throw new InvalidOperationException(
                        scenario + ": the client failed correctly with " + exception.GetType().Name + " but took " + stopwatch.Elapsed
                        + ", more than the bound of " + maximumElapsed + ".");
                }

                return typed;
            }

            throw new InvalidOperationException(scenario + ": expected " + typeof(TException).Name + " but the client call succeeded.");
        }

        /// <summary>
        /// Runs <paramref name="action"/> with a token cancelled after <see cref="CancelDelay"/> and requires an
        /// <see cref="OperationCanceledException"/> within two seconds of the cancellation.
        /// </summary>
        internal static Task ExpectCancellationAsync(string scenario, Func<CancellationToken, Task> action)
        {
            return ExpectCancellationAsync(scenario, CancelDelay, action);
        }

        /// <summary>
        /// Requires <see cref="OperationCanceledException"/> from an action whose token is cancelled after <paramref name="cancelDelay"/>.
        /// </summary>
        internal static async Task ExpectCancellationAsync(string scenario, TimeSpan cancelDelay, Func<CancellationToken, Task> action)
        {
            using CancellationTokenSource cancellation = new CancellationTokenSource(cancelDelay);
            await ExpectFailureAsync<OperationCanceledException>(scenario, () => action(cancellation.Token), cancelDelay + FailFast).ConfigureAwait(false);
        }

        /// <summary>
        /// Requires a timeout failure: the client surface reports it as <see cref="OpenNfsClientIoException"/> wrapping a
        /// <see cref="TimeoutException"/>, within the configured timeout plus <see cref="Slack"/>.
        /// </summary>
        internal static async Task ExpectTimeoutAsync(string scenario, Func<Task> action, TimeSpan configuredTimeout)
        {
            OpenNfsClientIoException failure = await ExpectFailureAsync<OpenNfsClientIoException>(scenario, action, configuredTimeout + Slack).ConfigureAwait(false);
            if (!HasInner<TimeoutException>(failure))
            {
                throw new InvalidOperationException(scenario + ": expected the I/O failure to wrap a TimeoutException: " + failure, failure);
            }
        }

        internal static bool HasInner<TInner>(Exception exception)
            where TInner : Exception
        {
            for (Exception? current = exception; current is not null; current = current.InnerException)
            {
                if (current is TInner)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Runs <paramref name="body"/> with a <see cref="TaskScheduler.UnobservedTaskException"/> hook, forces garbage collection
        /// afterwards, and fails when any task exception went unobserved.
        /// </summary>
        internal static async Task RunGuardedAsync(string scenario, Func<Task> body)
        {
            List<string> unobserved = new List<string>();
            EventHandler<UnobservedTaskExceptionEventArgs> handler = (sender, arguments) =>
            {
                lock (unobserved)
                {
                    unobserved.Add(arguments.Exception.ToString());
                }

                arguments.SetObserved();
            };

            TaskScheduler.UnobservedTaskException += handler;
            try
            {
                await body().ConfigureAwait(false);
                await Task.Delay(150).ConfigureAwait(false);
                for (int pass = 0; pass < 2; pass++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                GC.Collect();
            }
            finally
            {
                TaskScheduler.UnobservedTaskException -= handler;
            }

            lock (unobserved)
            {
                if (unobserved.Count > 0)
                {
                    throw new InvalidOperationException(scenario + ": " + unobserved.Count + " unobserved task exception(s): " + unobserved[0]);
                }
            }
        }

        /// <summary>
        /// Disposes the client and requires the fake server to see every connection closed within three seconds, and no script errors.
        /// </summary>
        internal static async Task DisposeAndExpectClosedAsync(string scenario, OpenNfsClient client, MisbehavingRpcServer server, CancellationToken cancellationToken)
        {
            await client.DisposeAsync().ConfigureAwait(false);
            if (!await server.WaitForAllClosedAsync(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException(scenario + ": the fake server still had an open connection three seconds after the client was disposed.");
            }

            ExpectNoScriptFailures(scenario, server);
        }

        internal static void ExpectNoScriptFailures(string scenario, MisbehavingRpcServer server)
        {
            IReadOnlyList<Exception> failures = server.ScriptFailures;
            if (failures.Count > 0)
            {
                throw new InvalidOperationException(scenario + ": the fake server script failed: " + failures[0], failures[0]);
            }
        }

        /// <summary>
        /// Measures the process-wide managed allocation while <paramref name="action"/> runs.
        /// </summary>
        internal static async Task<long> MeasureAllocatedBytesAsync(Func<Task> action)
        {
            long before = GC.GetTotalAllocatedBytes(precise: true);
            await action().ConfigureAwait(false);
            return GC.GetTotalAllocatedBytes(precise: true) - before;
        }
    }
}
