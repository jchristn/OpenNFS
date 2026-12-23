namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Protocol.V3.Replay;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.Replay;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Server;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Duplicate request cache bounds (RpcReplayCache, the NFSv3 DRC), NfsStateLimits validation, and a fuzz target for
    /// the state store's per-owner range accounting.
    /// </summary>
    internal static class HardeningLimitsCacheCases
    {
        private const string SuiteId = "HardeningLimitSuites";
        private const string RangeFuzzTarget = "HardeningStoreLockRanges";
        private const int FuzzBytes = 48;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                Case("ReplayCacheEntryBoundEvictsOldest", "RpcReplayCache never holds more than MaximumEntries and evicts the oldest entry first", EntryBoundAsync),
                Case("ReplayCacheByteBoundEvictsOldest", "RpcReplayCache keeps the measured size within MaximumBytes and refuses a single entry larger than the bound", ByteBoundAsync),
                Case("V3DrcBoundedAndNonIdempotentOnly", "The NFSv3 duplicate request cache keeps at most MaximumDuplicateRequestEntries replies and MaximumDuplicateRequestBytes, caches only non-idempotent procedures, and still replays the newest WRITE", V3DrcAsync),
                Case("StateLimitsValidateRanges", "NfsStateLimits rejects values outside each documented range and reports the documented defaults", ValidationAsync),
                Case("StoreLockRangeAccountingFuzz", "Fuzz: InMemoryNfsStateStore per-owner range merging and MaximumLockRangesPerOwner match a byte-map model under random LOCK and LOCKU", RangeFuzzAsync),
            };
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: execute);
        }

        private static Task EntryBoundAsync(CancellationToken cancellationToken)
        {
            DateTimeOffset now = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
            RpcReplayCache<int, string> cache = new RpcReplayCache<int, string>(TimeSpan.FromMinutes(5), 3, long.MaxValue, null);
            for (int key = 1; key <= 10; key++)
            {
                cache.Store(key, "reply-" + key, now);
                if (cache.Count > 3)
                {
                    throw new InvalidOperationException("The replay cache holds " + cache.Count + " entries, past its bound of 3.");
                }
            }

            if (cache.TryGet(7, now, out _) || !cache.TryGet(8, now, out string? kept) || kept != "reply-8" || !cache.TryGet(10, now, out _))
            {
                throw new InvalidOperationException("Expected the three newest entries (8, 9, 10) to remain and older ones to be evicted.");
            }

            RpcReplayCache<int, string> defaults = new RpcReplayCache<int, string>(TimeSpan.FromMinutes(5));
            for (int key = 0; key < RpcReplayCache<int, string>.DefaultMaximumEntries + 100; key++)
            {
                defaults.Store(key, "r", now);
            }

            if (defaults.Count != RpcReplayCache<int, string>.DefaultMaximumEntries)
            {
                throw new InvalidOperationException("The default replay cache must stop at " + RpcReplayCache<int, string>.DefaultMaximumEntries + " entries, not " + defaults.Count + ".");
            }

            return Task.CompletedTask;
        }

        private static Task ByteBoundAsync(CancellationToken cancellationToken)
        {
            DateTimeOffset now = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
            RpcReplayCache<int, byte[]> cache = new RpcReplayCache<int, byte[]>(TimeSpan.FromMinutes(5), 1000, 10, static value => value.Length);
            for (int key = 0; key < 20; key++)
            {
                cache.Store(key, new byte[4], now);
                if (cache.TotalBytes > 10)
                {
                    throw new InvalidOperationException("The replay cache holds " + cache.TotalBytes + " bytes, past its bound of 10.");
                }
            }

            if (cache.Count != 2 || !cache.TryGet(19, now, out _) || !cache.TryGet(18, now, out _))
            {
                throw new InvalidOperationException("Expected the two newest 4-byte entries to remain within the 10-byte bound.");
            }

            cache.Store(100, new byte[11], now);
            if (cache.TryGet(100, now, out _) || cache.Count != 2)
            {
                throw new InvalidOperationException("An entry larger than the byte bound must not be cached or evict others.");
            }

            cache.Store(19, new byte[1], now);
            if (cache.TotalBytes != 5)
            {
                throw new InvalidOperationException("Replacing an entry must account its new size; total is " + cache.TotalBytes + ".");
            }

            if (cache.PurgeExpired(now + TimeSpan.FromMinutes(6)) != 2 || cache.TotalBytes != 0)
            {
                throw new InvalidOperationException("Purging must free every expired entry and its bytes.");
            }

            return Task.CompletedTask;
        }

        private static RpcMessageEnvelope Call(uint xid, ulong procedure, int payloadLength)
        {
            byte[] payload = new byte[payloadLength];
            payload[0] = (byte)xid;
            return RpcMessageFactory.CreateCall(
                xid: xid,
                program: (uint)NFS_PROGRAM_Program.Program,
                version: (uint)NFS_PROGRAM_Program.Version_NFS_V3,
                procedure: (uint)procedure,
                credential: RpcAuthenticationCodec.CreateNone(),
                verifier: RpcAuthenticationCodec.CreateNone(),
                procedurePayload: payload);
        }

        private static RpcMessageEnvelope Reply(uint xid, int payloadLength)
        {
            return RpcMessageFactory.CreateAcceptedReply(xid: xid, status: accept_stat.SUCCESS, procedurePayload: new byte[payloadLength]);
        }

        private static Task V3DrcAsync(CancellationToken cancellationToken)
        {
            NfsStateLimits limits = new NfsStateLimits
            {
                MaximumDuplicateRequestEntries = 8,
                MaximumDuplicateRequestBytes = NfsStateLimits.MinimumDuplicateRequestBytes,
            };
            Nfs3DuplicateRequestCache cache = new Nfs3DuplicateRequestCache(limits: limits);
            for (uint xid = 1; xid <= 100; xid++)
            {
                cache.StoreReply(Call(xid, NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_WRITE, 16), Reply(xid, 32));
            }

            if (cache.Count != 8)
            {
                throw new InvalidOperationException("The NFSv3 DRC must stop at MaximumDuplicateRequestEntries (8), not " + cache.Count + ".");
            }

            for (uint xid = 1000; xid < 1010; xid++)
            {
                cache.StoreReply(Call(xid, NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_CREATE, 16), Reply(xid, 20 * 1024));
                if (cache.TotalBytes > NfsStateLimits.MinimumDuplicateRequestBytes)
                {
                    throw new InvalidOperationException("The NFSv3 DRC holds " + cache.TotalBytes + " bytes, past MaximumDuplicateRequestBytes.");
                }
            }

            RpcMessageEnvelope newest = Call(1009, NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_CREATE, 16);
            if (!cache.TryGetReplay(newest, out RpcMessageEnvelope? replay) || replay is null || replay.Header.xid != 1009U)
            {
                throw new InvalidOperationException("The newest non-idempotent reply must still be replayed under eviction pressure.");
            }

            RpcMessageEnvelope read = Call(5000, NFS_PROGRAM_Program.Procedure_NFS_V3_NFSPROC3_READ, 16);
            cache.StoreReply(read, Reply(5000, 128));
            if (cache.TryGetReplay(read, out _))
            {
                throw new InvalidOperationException("READ is idempotent and must not be cached (RFC 1813 Section 4.11).");
            }

            return Task.CompletedTask;
        }

        private static Task ValidationAsync(CancellationToken cancellationToken)
        {
            NfsStateLimits defaults = new NfsStateLimits();
            if (defaults.MaximumClients != NfsStateLimits.DefaultMaximumClients
                || defaults.MaximumOpensPerClient != NfsStateLimits.DefaultMaximumOpensPerClient
                || defaults.MaximumOpenOwnersPerClient != NfsStateLimits.DefaultMaximumOpenOwnersPerClient
                || defaults.MaximumLockOwnersPerClient != NfsStateLimits.DefaultMaximumLockOwnersPerClient
                || defaults.MaximumLockRangesPerOwner != NfsStateLimits.DefaultMaximumLockRangesPerOwner
                || defaults.MaximumSessionsPerClient != NfsStateLimits.DefaultMaximumSessionsPerClient
                || defaults.MaximumSlotsPerSession != NfsStateLimits.DefaultMaximumSlotsPerSession
                || defaults.MaximumConnectionsPerSession != NfsStateLimits.DefaultMaximumConnectionsPerSession
                || defaults.MaximumSessionReplyCacheBytes != NfsStateLimits.DefaultMaximumSessionReplyCacheBytes
                || defaults.MaximumDuplicateRequestEntries != NfsStateLimits.DefaultMaximumDuplicateRequestEntries
                || defaults.MaximumDuplicateRequestBytes != NfsStateLimits.DefaultMaximumDuplicateRequestBytes
                || new NfsStateSettings().Limits is null)
            {
                throw new InvalidOperationException("NfsStateLimits must start at its documented defaults.");
            }

            List<Action> invalid = new List<Action>
            {
                () => _ = new NfsStateLimits { MaximumClients = 0 },
                () => _ = new NfsStateLimits { MaximumClients = NfsStateLimits.MaximumCountLimit + 1 },
                () => _ = new NfsStateLimits { MaximumOpensPerClient = 0 },
                () => _ = new NfsStateLimits { MaximumOpenOwnersPerClient = -1 },
                () => _ = new NfsStateLimits { MaximumLockOwnersPerClient = 0 },
                () => _ = new NfsStateLimits { MaximumLockRangesPerOwner = 0 },
                () => _ = new NfsStateLimits { MaximumSessionsPerClient = 1025 },
                () => _ = new NfsStateLimits { MaximumSlotsPerSession = 0 },
                () => _ = new NfsStateLimits { MaximumSlotsPerSession = 1025 },
                () => _ = new NfsStateLimits { MaximumConnectionsPerSession = 4097 },
                () => _ = new NfsStateLimits { MaximumSessionReplyCacheBytes = NfsStateLimits.MinimumSessionReplyCacheBytes - 1L },
                () => _ = new NfsStateLimits { MaximumSessionReplyCacheBytes = NfsStateLimits.MaximumByteLimit + 1L },
                () => _ = new NfsStateLimits { MaximumDuplicateRequestEntries = 0 },
                () => _ = new NfsStateLimits { MaximumDuplicateRequestBytes = 1L },
                () => _ = new InMemoryNfsStateStore(0),
                () => _ = new RpcReplayCache<int, int>(TimeSpan.FromSeconds(1), 0, 1L, null),
                () => _ = new RpcReplayCache<int, int>(TimeSpan.FromSeconds(1), 1, 0L, null),
            };
            for (int index = 0; index < invalid.Count; index++)
            {
                try
                {
                    invalid[index]();
                }
                catch (ArgumentOutOfRangeException)
                {
                    continue;
                }

                throw new InvalidOperationException("Invalid limit #" + index + " was accepted.");
            }

            try
            {
                _ = new NfsStateSettings { Limits = null! };
            }
            catch (ArgumentNullException)
            {
                return Task.CompletedTask;
            }

            throw new InvalidOperationException("NfsStateSettings.Limits must reject null.");
        }

        private static NfsStateLock CreateLock(string owner, ulong first, ulong last, bool exclusive)
        {
            return new NfsStateLock(
                "file-1",
                "instance|client",
                "instance",
                new NfsLockOwner("client", new byte[] { (byte)owner[0] }, 0),
                new NfsLockRange(first, last - first + 1UL),
                exclusive);
        }

        private static int CountRuns(int[] model)
        {
            int runs = 0;
            for (int index = 0; index < model.Length; index++)
            {
                if (model[index] != 0 && (index == 0 || model[index - 1] != model[index]))
                {
                    runs++;
                }
            }

            return runs;
        }

        private static async Task RangeFuzzAsync(CancellationToken cancellationToken)
        {
            Random random = FuzzSettings.CreateRandom(RangeFuzzTarget);
            int iterations = FuzzSettings.Iterations;
            int seed = FuzzSettings.Seed;
            DateTimeOffset now = new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int limit = random.Next(1, 6);
                InMemoryNfsStateStore store = new InMemoryNfsStateStore(limit);

                // 0 = unlocked, 1 = shared, 2 = exclusive, for the one owner under test.
                int[] model = new int[FuzzBytes];
                int steps = random.Next(1, 24);
                for (int step = 0; step < steps; step++)
                {
                    ulong first = (ulong)random.Next(0, FuzzBytes);
                    ulong last = Math.Min((ulong)(FuzzBytes - 1), first + (ulong)random.Next(0, 8));
                    bool exclusive = random.Next(2) == 0;
                    NfsStateLock request = CreateLock("a", first, last, exclusive);
                    string context = " (seed " + seed + ", iteration " + iteration + ", step " + step + ", limit " + limit + ", bytes " + first + "-" + last + ")";
                    if (random.Next(3) == 0)
                    {
                        await store.ReleaseLockAsync(request, cancellationToken).ConfigureAwait(false);
                        for (ulong b = first; b <= last; b++)
                        {
                            model[b] = 0;
                        }
                    }
                    else
                    {
                        int[] projected = (int[])model.Clone();
                        for (ulong b = first; b <= last; b++)
                        {
                            projected[b] = exclusive ? 2 : 1;
                        }

                        bool fits = CountRuns(projected) <= limit;
                        NfsStateLockResult result = await store.TryAcquireLockAsync(request, NfsStateConflictScope.AllInstances, now, cancellationToken).ConfigureAwait(false);
                        if (result.Granted != fits || result.LimitExceeded == fits)
                        {
                            throw new InvalidOperationException("Expected the lock to be " + (fits ? "granted" : "refused for the range bound") + " but got granted=" + result.Granted + " limitExceeded=" + result.LimitExceeded + context + ".");
                        }

                        if (fits)
                        {
                            model = projected;
                        }
                    }

                    int expectedRuns = CountRuns(model);
                    if (store.LockCount != expectedRuns)
                    {
                        throw new InvalidOperationException("The store holds " + store.LockCount + " ranges for the owner but the model has " + expectedRuns + context + ".");
                    }
                }

                for (int b = 0; b < FuzzBytes; b++)
                {
                    NfsStateLock probe = new NfsStateLock("file-1", "instance|other", "instance", new NfsLockOwner("other", new byte[] { 0x7F }, 0), new NfsLockRange((ulong)b, 1UL), exclusive: false);
                    NfsStateLockResult shared = await store.TestLockAsync(probe, NfsStateConflictScope.AllInstances, now, cancellationToken).ConfigureAwait(false);
                    if (shared.Granted != (model[b] != 2))
                    {
                        throw new InvalidOperationException("Byte " + b + " should be " + (model[b] == 2 ? "exclusively locked" : "free of exclusive locks") + " (seed " + seed + ", iteration " + iteration + ").");
                    }
                }
            }
        }
    }
}
