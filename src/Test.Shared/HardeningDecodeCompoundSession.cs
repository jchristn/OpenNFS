namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;

    /// <summary>
    /// One minor version's COMPOUND endpoint for the targeted decode-hardening cases: for v4.1 and v4.2 it owns a session and
    /// puts a SEQUENCE in front of each request; every reply also passes the fuzz oracle's generic checks.
    /// </summary>
    internal sealed class HardeningDecodeCompoundSession
    {
        private readonly HardeningDecodeHarness _Harness;
        private readonly HardeningDecodeCompoundFuzz _Fuzz;
        private readonly Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> _Dispatch;

        private HardeningDecodeCompoundSession(
            HardeningDecodeHarness harness,
            uint minorVersion,
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> dispatch)
        {
            _Harness = harness;
            MinorVersion = minorVersion;
            _Dispatch = dispatch;
            _Fuzz = new HardeningDecodeCompoundFuzz(harness, minorVersion, dispatch);
        }

        internal uint MinorVersion { get; }

        internal string Name => "NFSv4." + MinorVersion;

        internal static Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> CreateDispatch(HardeningDecodeHarness harness, uint minorVersion)
        {
            switch (minorVersion)
            {
                case 0U:
                    return harness.Nfs40;
                case 1U:
                    return (request, token) => harness.Nfs41(request, HardeningDecodeHarness.ConnectionIdentity, token);
                default:
                    return (request, token) => harness.Nfs42(request, HardeningDecodeHarness.ConnectionIdentity, token);
            }
        }

        internal static async Task<HardeningDecodeCompoundSession> CreateAsync(HardeningDecodeHarness harness, uint minorVersion, CancellationToken cancellationToken)
        {
            HardeningDecodeCompoundSession session = new HardeningDecodeCompoundSession(harness, minorVersion, CreateDispatch(harness, minorVersion));
            if (minorVersion > 0U)
            {
                await session._Fuzz.EstablishSessionAsync(cancellationToken).ConfigureAwait(false);
            }

            return session;
        }

        internal List<byte[]> Prefix()
        {
            List<byte[]> operations = new List<byte[]>();
            if (MinorVersion > 0U)
            {
                operations.Add(_Fuzz.EncodeSequenceForSession());
            }

            return operations;
        }

        /// <summary>
        /// Returns the expected statuses: OK for the SEQUENCE prefix (when there is one) and for <paramref name="successes"/>
        /// further operations, then <paramref name="last"/> when it is not null.
        /// </summary>
        internal List<int> Successes(int successes, int? last)
        {
            List<int> statuses = new List<int>();
            int count = (MinorVersion > 0U ? 1 : 0) + successes;
            for (int index = 0; index < count; index++)
            {
                statuses.Add(HardeningDecodeCompoundFuzz.Ok);
            }

            if (last.HasValue)
            {
                statuses.Add(last.Value);
            }

            return statuses;
        }

        internal Task<HardeningDecodeCompoundReply> SendAsync(List<byte[]> operations, string context, CancellationToken cancellationToken)
        {
            return SendAsync(operations, (uint)operations.Count, context, cancellationToken);
        }

        internal async Task<HardeningDecodeCompoundReply> SendAsync(List<byte[]> operations, uint declaredCount, string context, CancellationToken cancellationToken)
        {
            byte[] payload = HardeningDecodeCompoundFuzz.EncodeCompound(Encoding.ASCII.GetBytes("case"), MinorVersion, declaredCount, operations);
            HardeningDecodeCompoundExpectation expectation = _Fuzz.Analyze(payload);
            RpcMessageEnvelope request = _Harness.CreateCall(
                HardeningDecodeCompoundFuzz.NfsProgram,
                HardeningDecodeCompoundFuzz.NfsVersion,
                HardeningDecodeCompoundFuzz.CompoundProcedure,
                payload);
            RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => _Dispatch(request, token), context, cancellationToken).ConfigureAwait(false);
            HardeningDecodeCompoundReply parsed = _Fuzz.Check(Name, expectation, reply, context)
                ?? throw new InvalidOperationException(context + ": the COMPOUND got " + HardeningDecodeHarness.Describe(reply) + ".");
            if (MinorVersion > 0U && parsed.Opcodes.Count > 0 && parsed.Opcodes[0] == HardeningDecodeCompoundFuzz.OpSequence && parsed.Statuses[0] == HardeningDecodeCompoundFuzz.Ok)
            {
                _Fuzz.AdvanceSequence();
            }

            return parsed;
        }

        internal async Task ExpectGarbageAsync(byte[] payload, string context, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope request = _Harness.CreateCall(
                HardeningDecodeCompoundFuzz.NfsProgram,
                HardeningDecodeCompoundFuzz.NfsVersion,
                HardeningDecodeCompoundFuzz.CompoundProcedure,
                payload);
            RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => _Dispatch(request, token), context, cancellationToken).ConfigureAwait(false);
            if (HardeningDecodeHarness.GetAcceptStatus(reply) != accept_stat.GARBAGE_ARGS)
            {
                throw new InvalidOperationException(context + " must get GARBAGE_ARGS (RFC 5531 Section 9), got " + HardeningDecodeHarness.Describe(reply) + ".");
            }
        }
    }
}
