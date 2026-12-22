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
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Seeded fuzzing of the RPC record-marking and call-header layers, in process and against every listener over TCP.
    /// Iterations come from <see cref="FuzzSettings"/>; failures name the seed and iteration.
    /// </summary>
    internal static class HardeningRpcFuzzCases
    {
        private const uint SentinelXidBase = 0xFEED0000;
        private const int InProcessMultiplier = 20;
        private static readonly uint[] _InterestingValues = { 0, 1, 2, 3, 4, 7, 255, 256, 399, 400, 401, 1024, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF, 100003, 100005, 100021, 100024, 390003 };

        internal static Task FuzzHeaderDecoderInProcessAsync(CancellationToken cancellationToken)
        {
            Random random = FuzzSettings.CreateRandom("rpc-header-decoder");
            int iterations = FuzzSettings.Iterations * InProcessMultiplier;
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] record = random.Next(4) == 0 ? RandomBytes(random, random.Next(0, 600)) : MutateCall(random, CreateBaseCall(random, (uint)iteration));
                try
                {
                    RpcMessageEnvelope? decoded = RpcCallHeaderDecoder.Decode(record, out RpcMessageEnvelope? rejection);
                    if (decoded is null == (rejection is null))
                    {
                        throw new InvalidOperationException("Decode must return exactly one of a message or a rejection.");
                    }

                    if (rejection is not null)
                    {
                        RpcMessageCodec.Encode(rejection);
                    }
                }
                catch (Exception exception) when (exception is XdrDataException || exception is InvalidDataException)
                {
                }
                catch (Exception exception)
                {
                    throw Failure("rpc-header-decoder", iteration, record, exception);
                }
            }

            return Task.CompletedTask;
        }

        internal static async Task FuzzRecordMarkingInProcessAsync(CancellationToken cancellationToken)
        {
            Random random = FuzzSettings.CreateRandom("rpc-record-marking");
            int iterations = FuzzSettings.Iterations * InProcessMultiplier;
            const int limit = 64 * 1024;
            RpcTransportOptions options = new RpcTransportOptions(new RpcTransportTimeouts(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)))
            {
                MaximumRecordLength = limit,
                RecordTimeout = TimeSpan.FromSeconds(5),
            };
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] stream = RandomFraming(random, MutateCall(random, CreateBaseCall(random, (uint)iteration)), allowInconsistent: true);
                using MemoryStream input = new MemoryStream();
                input.Write(stream);
                input.Position = 0;
                RpcTcpTransport transport = new RpcTcpTransport(input, options);
                long before = GC.GetAllocatedBytesForCurrentThread();
                try
                {
                    for (int record = 0; record < 8; record++)
                    {
                        await transport.ReceiveRecordAsync(cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (Exception exception) when (exception is RpcRecordLimitException || exception is EndOfStreamException || exception is InvalidDataException)
                {
                }
                catch (Exception exception)
                {
                    throw Failure("rpc-record-marking", iteration, stream, exception);
                }

                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                long bound = (3L * Math.Min(limit, stream.Length)) + (256 * 1024);
                if (allocated > bound)
                {
                    throw Failure("rpc-record-marking", iteration, stream, new InvalidOperationException("Receiving " + stream.Length + " bytes allocated " + allocated + " bytes (bound " + bound + ")."));
                }
            }
        }

        internal static async Task FuzzCallHeadersOverTcpAsync(CancellationToken cancellationToken)
        {
            await FuzzOverTcpAsync(
                "rpc-header-tcp",
                (random, target, iteration) => HardeningRawSocket.Frame(MutateCall(random, HardeningRpcWire.Call((uint)iteration, target.Program, target.Version, PickProcedure(random)))),
                cancellationToken).ConfigureAwait(false);
        }

        internal static async Task FuzzRecordMarkingOverTcpAsync(CancellationToken cancellationToken)
        {
            await FuzzOverTcpAsync(
                "rpc-record-tcp",
                (random, target, iteration) =>
                {
                    byte[] call = HardeningRpcWire.Call((uint)iteration, target.Program, target.Version, 0);
                    if (random.Next(3) == 0)
                    {
                        call = MutateCall(random, call);
                    }

                    return RandomFraming(random, call, allowInconsistent: false);
                },
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task FuzzOverTcpAsync(string name, Func<Random, HardeningRpcTarget, int, byte[]> generate, CancellationToken cancellationToken)
        {
            RpcServerLimits limits = new RpcServerLimits { MaximumRecordLength = 64 * 1024, RecordTimeout = TimeSpan.FromSeconds(10) };
            await using HardeningRpcServer server = await HardeningRpcServer.StartAsync(cancellationToken, limits).ConfigureAwait(false);
            int iterations = FuzzSettings.Iterations;
            List<string> failures = new List<string>();
            Dictionary<string, int> outcomes = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (HardeningRpcTarget target in server.Targets)
            {
                string targetName = name + "-" + target.Name;
                Random random = FuzzSettings.CreateRandom(targetName);
                HardeningRawSocket socket = await HardeningRawSocket.ConnectAsync(target.Port, cancellationToken).ConfigureAwait(false);
                try
                {
                    for (int iteration = 0; iteration < iterations && failures.Count < 5; iteration++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        byte[] input = generate(random, target, iteration);
                        uint sentinel = SentinelXidBase + (uint)(iteration & 0xFFFF);
                        byte[] sentinelCall = HardeningRawSocket.Frame(HardeningRpcWire.Call(sentinel, target.Program, target.Version, 0));
                        bool written = await socket.TryWriteAsync(input, cancellationToken).ConfigureAwait(false)
                            && await socket.TryWriteAsync(sentinelCall, cancellationToken).ConfigureAwait(false);
                        string outcome = written ? await DrainUntilSentinelAsync(socket, sentinel, cancellationToken).ConfigureAwait(false) : "closed";
                        outcomes[outcome.StartsWith("fail", StringComparison.Ordinal) ? "fail" : outcome] = (outcomes.TryGetValue(outcome, out int count) ? count : 0) + 1;
                        if (outcome.StartsWith("fail", StringComparison.Ordinal))
                        {
                            failures.Add(targetName + " seed " + FuzzSettings.Seed + " iteration " + iteration + ": " + outcome + " input " + Convert.ToHexString(input, 0, Math.Min(input.Length, 96)));
                        }

                        if (outcome != "answered")
                        {
                            await socket.DisposeAsync().ConfigureAwait(false);
                            socket = await HardeningRawSocket.ConnectAsync(target.Port, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
                finally
                {
                    await socket.DisposeAsync().ConfigureAwait(false);
                }
            }

            if (failures.Count != 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
            }

            // Every listener still serves, and every fuzzed connection was released (no leaked connection slots).
            await HardeningRpcTransportCases.RequireAllTargetsServeAsync(server, cancellationToken).ConfigureAwait(false);
            await HardeningRpcTransportCases.WaitForOpenConnectionsAsync(server, 0, cancellationToken).ConfigureAwait(false);
        }

        private static async Task<string> DrainUntilSentinelAsync(HardeningRawSocket socket, uint sentinel, CancellationToken cancellationToken)
        {
            for (int replies = 0; replies < 64; replies++)
            {
                HardeningReadResult result = await socket.ReadReplyAsync(TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
                if (result.Outcome == HardeningReadOutcome.Closed)
                {
                    return "closed";
                }

                if (result.Outcome == HardeningReadOutcome.Silent)
                {
                    return "fail: no reply and no close within 10 s (hang)";
                }

                RpcMessageEnvelope reply = result.Reply!;
                accept_stat? status = reply.Header.body?.rbody?.areply?.reply_data?.stat;
                if (status == accept_stat.SYSTEM_ERR)
                {
                    return "fail: SYSTEM_ERR (an unhandled server exception) for xid " + reply.Header.xid;
                }

                if (reply.Header.xid == sentinel)
                {
                    return status == accept_stat.SUCCESS ? "answered" : "fail: the sentinel NULL got " + HardeningRpcWire.Describe(reply);
                }
            }

            return "fail: more than 64 replies before the sentinel";
        }

        private static uint PickProcedure(Random random)
        {
            int choice = random.Next(10);
            if (choice < 6)
            {
                return 0;
            }

            if (choice < 9)
            {
                return (uint)random.Next(0, 30);
            }

            return (uint)random.Next();
        }

        private static byte[] CreateBaseCall(Random random, uint xid)
        {
            byte[] credential = random.Next(2) == 0
                ? Array.Empty<byte>()
                : HardeningRpcWire.AuthSysBody("fuzz-" + random.Next(1000), (uint)random.Next(), (uint)random.Next(), new uint[random.Next(0, 17)]);
            return HardeningRpcWire.Call(
                xid,
                _InterestingValues[random.Next(_InterestingValues.Length)],
                (uint)random.Next(0, 6),
                PickProcedure(random),
                credentialFlavor: credential.Length == 0 ? HardeningRpcWire.AuthNone : HardeningRpcWire.AuthSys,
                credentialBody: credential,
                arguments: RandomBytes(random, random.Next(0, 64)));
        }

        private static byte[] MutateCall(Random random, byte[] call)
        {
            byte[] mutated = (byte[])call.Clone();
            int mutations = random.Next(1, 5);
            for (int index = 0; index < mutations; index++)
            {
                switch (random.Next(6))
                {
                    case 0:
                        if (mutated.Length > 0)
                        {
                            mutated[random.Next(mutated.Length)] ^= (byte)(1 << random.Next(8));
                        }

                        break;
                    case 1:
                    case 2:
                        // Overwrite a header word (xid excepted, so replies stay attributable) with an interesting value.
                        int words = Math.Min(mutated.Length / 4, 16);
                        if (words > 1)
                        {
                            int word = random.Next(1, words);
                            uint value = _InterestingValues[random.Next(_InterestingValues.Length)];
                            mutated[word * 4] = (byte)(value >> 24);
                            mutated[(word * 4) + 1] = (byte)(value >> 16);
                            mutated[(word * 4) + 2] = (byte)(value >> 8);
                            mutated[(word * 4) + 3] = (byte)value;
                        }

                        break;
                    case 3:
                        Array.Resize(ref mutated, random.Next(4, Math.Max(5, mutated.Length)));
                        break;
                    case 4:
                        byte[] tail = RandomBytes(random, random.Next(1, 32));
                        int length = mutated.Length;
                        Array.Resize(ref mutated, length + tail.Length);
                        tail.CopyTo(mutated, length);
                        break;
                    default:
                        if (mutated.Length > 8)
                        {
                            mutated[random.Next(4, mutated.Length)] = (byte)random.Next(256);
                        }

                        break;
                }
            }

            return mutated;
        }

        private static byte[] RandomFraming(Random random, byte[] payload, bool allowInconsistent)
        {
            using MemoryStream framed = new MemoryStream();
            int offset = 0;
            while (true)
            {
                if (random.Next(8) == 0)
                {
                    framed.Write(HardeningRawSocket.FragmentHeader(false, 0));
                }

                int remaining = payload.Length - offset;
                int length = remaining == 0 ? 0 : random.Next(1, remaining + 1);
                bool last = offset + length == payload.Length && random.Next(10) != 0;
                if (offset + length == payload.Length && !allowInconsistent)
                {
                    last = true;
                }

                uint declared = (uint)length;
                if (allowInconsistent && random.Next(10) == 0)
                {
                    declared = _InterestingValues[random.Next(_InterestingValues.Length)] & 0x7FFFFFFF;
                }

                framed.Write(HardeningRawSocket.FragmentHeader(last, declared));
                framed.Write(payload, offset, length);
                offset += length;
                if (last || (offset == payload.Length && random.Next(2) == 0))
                {
                    break;
                }

                if (offset == payload.Length && !allowInconsistent)
                {
                    break;
                }
            }

            return framed.ToArray();
        }

        private static byte[] RandomBytes(Random random, int length)
        {
            byte[] bytes = new byte[length];
            random.NextBytes(bytes);
            return bytes;
        }

        private static InvalidOperationException Failure(string target, int iteration, byte[] input, Exception exception)
        {
            return new InvalidOperationException(
                target + " seed " + FuzzSettings.Seed + " iteration " + iteration + " threw " + exception.GetType().Name + ": " + exception.Message
                + " input " + Convert.ToHexString(input, 0, Math.Min(input.Length, 96)),
                exception);
        }
    }
}
