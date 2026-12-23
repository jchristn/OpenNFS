namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Record-marking (RFC 5531 Section 11) and per-connection limits enforced by every listener.
    /// </summary>
    internal static class HardeningRpcTransportCases
    {
        private const int SmallRecordLimit = 8192;

        internal static async Task HugeFragmentLengthClosesWithoutAllocatingAsync(CancellationToken cancellationToken)
        {
            await using HardeningRpcServer server = await StartSmallLimitServerAsync(cancellationToken).ConfigureAwait(false);
            uint[] declaredLengths = { 0x40000000, 0x7FFFFFFF };
            foreach (HardeningRpcTarget target in server.Targets)
            foreach (uint declared in declaredLengths)
            {
                await using HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(target.Port, cancellationToken).ConfigureAwait(false);
                long before = GC.GetTotalAllocatedBytes(precise: true);
                await socket.TryWriteAsync(HardeningRawSocket.FragmentHeader(true, declared), cancellationToken).ConfigureAwait(false);
                await socket.TryWriteAsync(new byte[1024], cancellationToken).ConfigureAwait(false);
                HardeningReadResult result = await socket.ReadReplyAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
                long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;
                if (result.Outcome != HardeningReadOutcome.Closed)
                {
                    throw new InvalidOperationException(target + ": a fragment header declaring " + declared + " bytes must close the connection, but it was " + result.Outcome + ".");
                }

                // The whole process allocates in this window (other listeners, the test itself); a buffer sized by the header
                // would be 2 GiB, and even one sized by the limit is far below this bound.
                if (allocated > 64L * 1024 * 1024)
                {
                    throw new InvalidOperationException(target + ": the process allocated " + allocated + " bytes after a fragment header declaring " + declared + " bytes.");
                }
            }

            await RequireAllTargetsServeAsync(server, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task FragmentsSummingPastLimitCloseAsync(CancellationToken cancellationToken)
        {
            await using HardeningRpcServer server = await StartSmallLimitServerAsync(cancellationToken).ConfigureAwait(false);
            foreach (HardeningRpcTarget target in server.Targets)
            {
                await using HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(target.Port, cancellationToken).ConfigureAwait(false);
                byte[] call = HardeningRpcWire.Call(1, target.Program, target.Version, 0);
                // Non-last fragments of 4000 bytes take the record past 8192 bytes (past 1 MiB + 64 KiB on the NFSv4.1 and
                // NFSv4.2 listeners, which fit their I/O size) before its last fragment.
                await socket.TryWriteAsync(HardeningRawSocket.FragmentHeader(false, (uint)call.Length), cancellationToken).ConfigureAwait(false);
                await socket.TryWriteAsync(call, cancellationToken).ConfigureAwait(false);
                for (int index = 0; index < 300; index++)
                {
                    if (!await socket.TryWriteAsync(HardeningRawSocket.FragmentHeader(false, 4000), cancellationToken).ConfigureAwait(false)
                        || !await socket.TryWriteAsync(new byte[4000], cancellationToken).ConfigureAwait(false))
                    {
                        break;
                    }
                }

                HardeningReadResult result = await socket.ReadReplyAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
                if (result.Outcome != HardeningReadOutcome.Closed)
                {
                    throw new InvalidOperationException(target + ": fragments summing past the record limit must close the connection, but it was " + result.Outcome + ".");
                }
            }

            await RequireAllTargetsServeAsync(server, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task ZeroLengthAndTinyFragmentsAreReassembledAsync(CancellationToken cancellationToken)
        {
            await using HardeningRpcServer server = await StartSmallLimitServerAsync(cancellationToken).ConfigureAwait(false);
            foreach (HardeningRpcTarget target in server.Targets)
            {
                await using HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(target.Port, cancellationToken).ConfigureAwait(false);
                byte[] call = HardeningRpcWire.Call(7, target.Program, target.Version, 0);
                using MemoryStream framed = new MemoryStream();
                // RFC 5531 Section 11: a record is one or more fragments; zero-length fragments carry no data but are legal.
                for (int index = 0; index < 50; index++)
                {
                    framed.Write(HardeningRawSocket.FragmentHeader(false, 0));
                }

                for (int index = 0; index < call.Length; index++)
                {
                    bool last = index == call.Length - 1;
                    framed.Write(HardeningRawSocket.FragmentHeader(last, 1));
                    framed.WriteByte(call[index]);
                }

                await socket.TryWriteAsync(framed.ToArray(), cancellationToken).ConfigureAwait(false);
                HardeningReadResult result = await socket.ReadReplyAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
                HardeningRpcWire.RequireAccepted(result.Reply, 7, accept_stat.SUCCESS, target + " NULL in one-byte fragments after zero-length fragments");
            }
        }

        internal static async Task RecordWithoutLastFragmentTimesOutAsync(CancellationToken cancellationToken)
        {
            RpcServerLimits limits = new RpcServerLimits
            {
                MaximumRecordLength = SmallRecordLimit,
                RecordTimeout = TimeSpan.FromSeconds(2),
                IdleTimeout = TimeSpan.FromSeconds(30),
            };
            await using HardeningRpcServer server = await HardeningRpcServer.StartAsync(cancellationToken, limits).ConfigureAwait(false);
            foreach (HardeningRpcTarget target in server.Targets)
            {
                await using HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(target.Port, cancellationToken).ConfigureAwait(false);
                byte[] call = HardeningRpcWire.Call(9, target.Program, target.Version, 0);
                await socket.TryWriteAsync(HardeningRawSocket.FragmentHeader(false, (uint)call.Length), cancellationToken).ConfigureAwait(false);
                await socket.TryWriteAsync(call, cancellationToken).ConfigureAwait(false);
                Stopwatch stopwatch = Stopwatch.StartNew();

                // Keep every read short of the idle timeout with zero-length fragments that never end the record.
                bool closed = false;
                while (stopwatch.Elapsed < TimeSpan.FromSeconds(15))
                {
                    if (!await socket.TryWriteAsync(HardeningRawSocket.FragmentHeader(false, 0), cancellationToken).ConfigureAwait(false))
                    {
                        closed = true;
                        break;
                    }

                    HardeningReadResult result = await socket.ReadReplyAsync(TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
                    if (result.Outcome == HardeningReadOutcome.Closed)
                    {
                        closed = true;
                        break;
                    }

                    if (result.Outcome == HardeningReadOutcome.Reply)
                    {
                        throw new InvalidOperationException(target + ": the server answered a record that never got its last fragment.");
                    }
                }

                TimeSpan elapsed = stopwatch.Elapsed;
                if (!closed || elapsed < TimeSpan.FromSeconds(1.5) || elapsed > TimeSpan.FromSeconds(8))
                {
                    throw new InvalidOperationException(target + ": a record trickled past the 2 s record timeout must close the connection near 2 s; closed " + closed + " after " + elapsed + ".");
                }
            }

            await RequireAllTargetsServeAsync(server, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task IdleConnectionIsClosedAsync(CancellationToken cancellationToken)
        {
            RpcServerLimits limits = new RpcServerLimits { IdleTimeout = TimeSpan.FromSeconds(2) };
            await using HardeningRpcServer server = await HardeningRpcServer.StartAsync(cancellationToken, limits).ConfigureAwait(false);
            List<Task<string?>> checks = new List<Task<string?>>();
            foreach (HardeningRpcTarget target in server.Targets)
            {
                // NFSv4.1 and NFSv4.2 keep connections for at least five minutes (four leases), so only the others drop
                // an idle connection after 2 s.
                bool sessionListener = target.Name == "nfs41" || target.Name == "nfs42";
                checks.Add(CheckIdleAsync(target, sessionListener, cancellationToken));
            }

            List<string> failures = new List<string>();
            foreach (Task<string?> check in checks)
            {
                string? failure = await check.ConfigureAwait(false);
                if (failure is not null)
                {
                    failures.Add(failure);
                }
            }

            if (failures.Count != 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            }
        }

        internal static async Task PipelinedCallsAreAnsweredInOrderAsync(CancellationToken cancellationToken)
        {
            await using HardeningRpcServer server = await HardeningRpcServer.StartAsync(cancellationToken).ConfigureAwait(false);
            foreach (HardeningRpcTarget target in server.Targets)
            {
                await using HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(target.Port, cancellationToken).ConfigureAwait(false);
                const int count = 500;
                using MemoryStream batch = new MemoryStream();
                for (uint xid = 1; xid <= count; xid++)
                {
                    batch.Write(HardeningRawSocket.Frame(HardeningRpcWire.Call(xid, target.Program, target.Version, 0)));
                }

                // The server reads one record, answers it, then reads the next, so a connection has at most one request in
                // progress and TCP flow control holds the rest: the backlog never becomes server memory.
                Task<bool> writer = socket.TryWriteAsync(batch.ToArray(), cancellationToken);
                for (uint xid = 1; xid <= count; xid++)
                {
                    HardeningReadResult result = await socket.ReadReplyAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
                    HardeningRpcWire.RequireAccepted(result.Reply, xid, accept_stat.SUCCESS, target + " pipelined NULL " + xid);
                }

                await writer.ConfigureAwait(false);
            }
        }

        internal static async Task ConnectionLimitIsEnforcedAcrossListenersAsync(CancellationToken cancellationToken)
        {
            await using HardeningRpcServer server = await HardeningRpcServer.StartAsync(cancellationToken, maximumConnections: 3).ConfigureAwait(false);
            IReadOnlyList<HardeningRpcTarget> targets = server.Targets;
            List<HardeningRawSocket> open = new List<HardeningRawSocket>();
            try
            {
                for (int index = 0; index < 3; index++)
                {
                    HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(targets[index].Port, cancellationToken).ConfigureAwait(false);
                    open.Add(socket);
                    await HardeningRpcHeaderCases.RequireNullSucceedsAsync(targets[index], socket, 1, cancellationToken).ConfigureAwait(false);
                }

                // The limit counts every listener of the server: a fourth connection to any listener is closed at once.
                for (int index = 3; index < targets.Count; index++)
                {
                    HardeningReadOutcome outcome;
                    try
                    {
                        await using HardeningRawSocket refused = await HardeningRawSocket.ConnectAsync(targets[index].Port, cancellationToken).ConfigureAwait(false);
                        await refused.TryWriteAsync(HardeningRawSocket.Frame(HardeningRpcWire.Call(2, targets[index].Program, targets[index].Version, 0)), cancellationToken).ConfigureAwait(false);
                        HardeningReadResult result = await refused.ReadReplyAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
                        outcome = result.Outcome;
                    }
                    catch (System.Net.Sockets.SocketException)
                    {
                        // The server's reset can reach the client while the connect itself is still completing.
                        outcome = HardeningReadOutcome.Closed;
                    }

                    if (outcome != HardeningReadOutcome.Closed)
                    {
                        throw new InvalidOperationException(targets[index] + ": a connection past MaximumConnections 3 must be closed, but it was " + outcome + ".");
                    }
                }

                // Closing one admitted connection frees its slot.
                await open[0].DisposeAsync().ConfigureAwait(false);
                open.RemoveAt(0);
                await WaitForOpenConnectionsAsync(server, 2, cancellationToken).ConfigureAwait(false);
                HardeningRpcTarget last = targets[targets.Count - 1];
                HardeningRawSocket admitted = await HardeningRawSocket.ConnectAsync(last.Port, cancellationToken).ConfigureAwait(false);
                open.Add(admitted);
                await HardeningRpcHeaderCases.RequireNullSucceedsAsync(last, admitted, 3, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                foreach (HardeningRawSocket socket in open)
                {
                    await socket.DisposeAsync().ConfigureAwait(false);
                }
            }

            await WaitForOpenConnectionsAsync(server, 0, cancellationToken).ConfigureAwait(false);
        }

        internal static Task LimitDefaultsAndRangesAsync(CancellationToken cancellationToken)
        {
            RpcServerLimits limits = new RpcServerLimits();
            if (limits.MaximumRecordLength != (1024 * 1024) + (64 * 1024) || limits.RecordTimeout != TimeSpan.FromMinutes(2)
                || limits.IdleTimeout != TimeSpan.FromMinutes(6) || limits.WriteTimeout != TimeSpan.FromMinutes(1))
            {
                throw new InvalidOperationException("RpcServerLimits defaults changed without the documentation.");
            }

            RequireOutOfRange(() => limits.MaximumRecordLength = 4095, "MaximumRecordLength 4095");
            RequireOutOfRange(() => limits.MaximumRecordLength = (256 * 1024 * 1024) + 1, "MaximumRecordLength 256 MiB + 1");
            RequireOutOfRange(() => limits.RecordTimeout = TimeSpan.FromMilliseconds(999), "RecordTimeout 999 ms");
            RequireOutOfRange(() => limits.IdleTimeout = TimeSpan.FromHours(25), "IdleTimeout 25 h");
            RequireOutOfRange(() => limits.WriteTimeout = TimeSpan.Zero, "WriteTimeout 0");
            RequireOutOfRange(() => new OpenNFS.Server.OpenNfsServerBuilder().WithMaximumConnections(0), "MaximumConnections 0");
            RequireOutOfRange(() => new RpcTransportOptions { MaximumRecordLength = 0 }, "RpcTransportOptions.MaximumRecordLength 0");
            RequireOutOfRange(() => new RpcTransportOptions { RecordTimeout = TimeSpan.Zero }, "RpcTransportOptions.RecordTimeout 0");
            if (new RpcTransportOptions().MaximumRecordLength != RpcTransportOptions.DefaultMaximumRecordLength || new RpcTransportOptions().RecordTimeout is not null)
            {
                throw new InvalidOperationException("RpcTransportOptions defaults changed without the documentation.");
            }

            return Task.CompletedTask;
        }

        internal static async Task SessionListenersFitTheirIoSizeAsync(CancellationToken cancellationToken)
        {
            // A small server-wide record limit must not break NFSv4.1 and NFSv4.2 READ and WRITE of their advertised size:
            // those listeners raise the limit to the I/O size plus 64 KiB.
            await using HardeningRpcServer server = await StartSmallLimitServerAsync(cancellationToken).ConfigureAwait(false);
            foreach (HardeningRpcTarget target in server.Targets)
            {
                if (target.Name != "nfs41" && target.Name != "nfs42")
                {
                    continue;
                }

                await using HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(target.Port, cancellationToken).ConfigureAwait(false);
                // A 1 MiB NULL argument is garbage to NULL but must be read whole: the reply proves the record was accepted.
                byte[] call = HardeningRpcWire.Call(11, target.Program, target.Version, 0, arguments: new byte[1024 * 1024]);
                await socket.TryWriteAsync(HardeningRawSocket.Frame(call), cancellationToken).ConfigureAwait(false);
                HardeningReadResult result = await socket.ReadReplyAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
                if (result.Outcome != HardeningReadOutcome.Reply || result.Reply!.Header.xid != 11)
                {
                    throw new InvalidOperationException(target + ": a 1 MiB record must be accepted by a session listener, but the connection was " + result.Outcome + ".");
                }
            }
        }

        internal static async Task RequireAllTargetsServeAsync(HardeningRpcServer server, CancellationToken cancellationToken)
        {
            foreach (HardeningRpcTarget target in server.Targets)
            {
                await using HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(target.Port, cancellationToken).ConfigureAwait(false);
                await HardeningRpcHeaderCases.RequireNullSucceedsAsync(target, socket, 0xABCD, cancellationToken).ConfigureAwait(false);
            }
        }

        internal static async Task WaitForOpenConnectionsAsync(HardeningRpcServer server, int expected, CancellationToken cancellationToken)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            int open = server.Application.Server.Settings.ConnectionGate.Open;
            while (open != expected && stopwatch.Elapsed < TimeSpan.FromSeconds(10))
            {
                await Task.Delay(25, cancellationToken).ConfigureAwait(false);
                open = server.Application.Server.Settings.ConnectionGate.Open;
            }

            if (open != expected)
            {
                throw new InvalidOperationException("Expected " + expected + " open server connections, found " + open + ".");
            }
        }

        private static Task<HardeningRpcServer> StartSmallLimitServerAsync(CancellationToken cancellationToken)
        {
            return HardeningRpcServer.StartAsync(cancellationToken, new RpcServerLimits { MaximumRecordLength = SmallRecordLimit });
        }

        private static async Task<string?> CheckIdleAsync(HardeningRpcTarget target, bool sessionListener, CancellationToken cancellationToken)
        {
            await using HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(target.Port, cancellationToken).ConfigureAwait(false);
            await HardeningRpcHeaderCases.RequireNullSucceedsAsync(target, socket, 1, cancellationToken).ConfigureAwait(false);
            Stopwatch stopwatch = Stopwatch.StartNew();
            HardeningReadResult result = await socket.ReadReplyAsync(TimeSpan.FromSeconds(6), cancellationToken).ConfigureAwait(false);
            if (sessionListener)
            {
                return result.Outcome == HardeningReadOutcome.Silent
                    ? null
                    : target + ": a session listener must keep an idle connection for at least five minutes, but it was " + result.Outcome + ".";
            }

            if (result.Outcome != HardeningReadOutcome.Closed || stopwatch.Elapsed < TimeSpan.FromSeconds(1.5))
            {
                return target + ": an idle connection must be closed near the 2 s idle timeout, but it was " + result.Outcome + " after " + stopwatch.Elapsed + ".";
            }

            return null;
        }

        private static void RequireOutOfRange(Action action, string context)
        {
            try
            {
                action();
            }
            catch (ArgumentOutOfRangeException)
            {
                return;
            }

            throw new InvalidOperationException(context + " must be rejected with ArgumentOutOfRangeException.");
        }
    }
}
