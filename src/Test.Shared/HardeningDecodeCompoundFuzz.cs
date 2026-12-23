namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Fuzz driver for the NFSv4.0, v4.1, and v4.2 COMPOUND procedure. Each iteration builds a COMPOUND of random operations
    /// whose arguments come from the minor version's vendored <c>.x</c> grammar (behind PUTROOTFH, and for v4.1 and v4.2 behind
    /// a SEQUENCE on a live session), mutates it, and checks the reply: GARBAGE_ARGS only for an undecodable COMPOUND header or
    /// trailing bytes, no result after the first operation that cannot be decoded, and that operation's result
    /// NFS4ERR_BADXDR, NFS4ERR_OP_ILLEGAL for an operation number outside the minor version, NFS4ERR_BADHANDLE for a PUTFH
    /// handle longer than NFS4_FHSIZE (RFC 7530 Sections 13.1 and 15.2.4, RFC 8881 Sections 15.1 and 16.2.3).
    /// </summary>
    internal sealed class HardeningDecodeCompoundFuzz
    {
        internal const uint NfsProgram = 100003U;

        internal const uint NfsVersion = 4U;

        internal const uint CompoundProcedure = 1U;

        internal const uint OpPutFh = 22U;

        internal const uint OpPutRootFh = 24U;

        internal const uint OpSequence = 53U;

        internal const uint OpIllegal = 10044U;

        internal const int Ok = 0;

        internal const int BadHandle = 10001;

        internal const int Resource = 10018;

        internal const int BadXdr = 10036;

        internal const int OpIllegalStatus = 10044;

        internal const int MinorVersMismatch = 10021;

        internal const int ServerFault = 10006;

        private const uint MaximumOperations = 1024U;

        private static readonly HashSet<uint> AttributeCarryingOperations = new HashSet<uint> { 6U, 17U, 18U, 34U, 37U };

        private static readonly HashSet<uint> SessionControlOperations = new HashSet<uint> { 41U, 42U, 43U, 44U, 53U, 57U };

        private readonly HardeningDecodeHarness _Harness;
        private readonly HardeningDecodeXdrGrammar _Grammar;
        private readonly uint _MinorVersion;
        private readonly Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> _Dispatch;
        private readonly HashSet<long> _DefinedOperations;
        private readonly List<uint> _RandomOperations = new List<uint>();
        private byte[]? _SessionId;
        private uint _SequenceId;
        private int _ClientCounter;

        internal HardeningDecodeCompoundFuzz(
            HardeningDecodeHarness harness,
            uint minorVersion,
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> dispatch)
        {
            _Harness = harness;
            _MinorVersion = minorVersion;
            _Dispatch = dispatch;
            _Grammar = minorVersion == 0U
                ? HardeningDecodeXdrGrammar.Load("nfs4/nfs4_0.x")
                : HardeningDecodeXdrGrammar.Load("nfs4/nfs4_" + minorVersion + ".x", "rpc/rpc_msg.x");
            _Grammar.Override = OverrideValue;
            _DefinedOperations = new HashSet<long>(_Grammar.GetUnionCaseValues("nfs_argop4"));

            // OP_ILLEGAL (10044) is in the argument union, but every listener answers it like any undefined number: an
            // OP_ILLEGAL result that ends decoding.
            _DefinedOperations.Remove(OpIllegal);
            foreach (long operation in _DefinedOperations)
            {
                if (minorVersion > 0 && SessionControlOperations.Contains((uint)operation))
                {
                    continue;
                }

                _RandomOperations.Add((uint)operation);
            }

            _RandomOperations.Sort();
        }

        internal HardeningDecodeXdrGrammar Grammar => _Grammar;

        internal bool UsesSessions => _MinorVersion > 0;

        internal async Task<HardeningDecodeFuzzReport> RunAsync(string target, CancellationToken cancellationToken)
        {
            Random random = FuzzSettings.CreateRandom(target);
            int iterations = FuzzSettings.Iterations;
            HardeningDecodeFuzzReport report = new HardeningDecodeFuzzReport(target);
            Stopwatch stopwatch = Stopwatch.StartNew();
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (UsesSessions && _SessionId is null)
                {
                    await EstablishSessionAsync(cancellationToken).ConfigureAwait(false);
                }

                List<byte[]> operations = new List<byte[]>();
                bool withPrefix = random.Next(10) != 0;
                if (withPrefix)
                {
                    if (UsesSessions)
                    {
                        operations.Add(EncodeSequence(_SessionId!, _SequenceId));
                    }

                    operations.Add(EncodeOperation(OpPutRootFh, w => { }));
                }

                int randomCount = 1 + random.Next(5);
                StringBuilder chosen = new StringBuilder();
                for (int index = 0; index < randomCount; index++)
                {
                    uint opcode = random.Next(25) == 0 ? (uint)random.Next(0, 80) : _RandomOperations[random.Next(_RandomOperations.Count)];
                    chosen.Append(opcode).Append(' ');
                    XdrWriter operationWriter = new XdrWriter();
                    if (_DefinedOperations.Contains(opcode))
                    {
                        _Grammar.WriteUnionArm("nfs_argop4", opcode, random, operationWriter);
                    }
                    else
                    {
                        operationWriter.WriteUInt32(opcode);
                    }

                    operations.Add(operationWriter.ToArray());
                }

                byte[] valid = EncodeCompound(Encoding.ASCII.GetBytes("fuzz"), _MinorVersion, (uint)operations.Count, operations);
                int protectedPrefix = random.Next(4) == 0 ? 0 : 16 + (withPrefix ? PrefixLength(operations) : 0);
                StringBuilder mutation = new StringBuilder();
                byte[] payload = HardeningDecodeMutator.Mutate(valid, random, protectedPrefix, mutation);
                string context = "seed " + FuzzSettings.Seed + " iteration " + iteration + " ops " + chosen
                    + "mutation " + mutation + " payload " + HardeningDecodeMutator.Hex(payload, 160);
                HardeningDecodeCompoundExpectation expectation = Analyze(payload);
                RpcMessageEnvelope request = _Harness.CreateCall(NfsProgram, NfsVersion, CompoundProcedure, payload);
                RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => _Dispatch(request, token), target + " " + context, cancellationToken).ConfigureAwait(false);
                HardeningDecodeCompoundReply? parsed = Check(target, expectation, reply, context);
                report.Record(expectation.Kind == HardeningDecodeCompoundFailureKind.None, parsed is null ? HardeningDecodeHarness.Describe(reply) : "status " + parsed.Status);
                if (UsesSessions)
                {
                    if (parsed is not null && parsed.Opcodes.Count > 0 && parsed.Opcodes[0] == OpSequence && parsed.Statuses[0] == Ok)
                    {
                        _SequenceId++;
                    }
                    else if (withPrefix)
                    {
                        _SessionId = null;
                    }
                }
            }

            report.Finish(iterations, stopwatch.Elapsed);
            return report;
        }

        internal async Task EstablishSessionAsync(CancellationToken cancellationToken)
        {
            int client = Interlocked.Increment(ref _ClientCounter);
            byte[] exchange = EncodeOperation(42U, w =>
            {
                w.WriteFixedOpaque(new byte[] { 1, 2, 3, 4, 5, 6, 7, (byte)client });
                w.WriteVariableOpaque(Encoding.ASCII.GetBytes("hardening-decode-" + _MinorVersion + "-" + client));
                w.WriteUInt32(0U);
                w.WriteUInt32(0U);
                w.WriteUInt32(0U);
            });
            HardeningDecodeCompoundReply exchanged = await SendValidAsync(new List<byte[]> { exchange }, cancellationToken).ConfigureAwait(false);
            XdrReader exchangeReader = exchanged.ReaderAt(0);
            ulong clientId = exchangeReader.ReadUInt64();
            uint sequence = exchangeReader.ReadUInt32();
            byte[] create = EncodeOperation(43U, w =>
            {
                w.WriteUInt64(clientId);
                w.WriteUInt32(sequence);
                w.WriteUInt32(0U);
                WriteChannel(w);
                WriteChannel(w);
                w.WriteUInt32(0x40000000U);
                w.WriteUInt32(1U);
                w.WriteUInt32(0U);
            });
            HardeningDecodeCompoundReply created = await SendValidAsync(new List<byte[]> { create }, cancellationToken).ConfigureAwait(false);
            _SessionId = created.ReaderAt(0).ReadFixedOpaque(16);
            _SequenceId = 1U;
        }

        internal async Task<HardeningDecodeCompoundReply> SendValidAsync(List<byte[]> operations, CancellationToken cancellationToken)
        {
            byte[] payload = EncodeCompound(Encoding.ASCII.GetBytes("setup"), _MinorVersion, (uint)operations.Count, operations);
            RpcMessageEnvelope request = _Harness.CreateCall(NfsProgram, NfsVersion, CompoundProcedure, payload);
            RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => _Dispatch(request, token), "setup", cancellationToken).ConfigureAwait(false);
            HardeningDecodeCompoundReply parsed = HardeningDecodeCompoundReply.Parse(reply, _Grammar)
                ?? throw new InvalidOperationException("The setup COMPOUND was not accepted: " + HardeningDecodeHarness.Describe(reply));
            if (parsed.Status != Ok)
            {
                throw new InvalidOperationException("The setup COMPOUND failed with status " + parsed.Status + ".");
            }

            return parsed;
        }

        internal byte[] EncodeSequenceForSession()
        {
            return EncodeSequence(_SessionId!, _SequenceId);
        }

        internal void AdvanceSequence()
        {
            _SequenceId++;
        }

        internal static byte[] EncodeCompound(byte[] tag, uint minorVersion, uint declaredCount, IReadOnlyList<byte[]> operations)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(tag);
            writer.WriteUInt32(minorVersion);
            writer.WriteUInt32(declaredCount);
            byte[] header = writer.ToArray();
            int length = header.Length;
            foreach (byte[] operation in operations)
            {
                length += operation.Length;
            }

            byte[] payload = new byte[length];
            Buffer.BlockCopy(header, 0, payload, 0, header.Length);
            int offset = header.Length;
            foreach (byte[] operation in operations)
            {
                Buffer.BlockCopy(operation, 0, payload, offset, operation.Length);
                offset += operation.Length;
            }

            return payload;
        }

        internal static byte[] EncodeOperation(uint opcode, Action<XdrWriter> writeArguments)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(opcode);
            writeArguments(writer);
            return writer.ToArray();
        }

        internal static byte[] EncodeSequence(byte[] sessionId, uint sequenceId)
        {
            return EncodeOperation(OpSequence, w =>
            {
                w.WriteFixedOpaque(sessionId);
                w.WriteUInt32(sequenceId);
                w.WriteUInt32(0U);
                w.WriteUInt32(0U);
                w.WriteBoolean(false);
            });
        }

        internal static byte[] EncodePutFileHandle(byte[] handle)
        {
            return EncodeOperation(OpPutFh, w => w.WriteVariableOpaque(handle));
        }

        internal HardeningDecodeCompoundExpectation Analyze(byte[] payload)
        {
            XdrReader reader = new XdrReader(payload);
            uint declared;
            uint minor;
            try
            {
                reader.ReadVariableOpaque(4096U);
                minor = reader.ReadUInt32();
                declared = reader.ReadUInt32();
            }
            catch (XdrDataException)
            {
                return new HardeningDecodeCompoundExpectation(HardeningDecodeCompoundFailureKind.GarbageArgs, -1, 0U, 0U);
            }

            if (minor != _MinorVersion)
            {
                return new HardeningDecodeCompoundExpectation(HardeningDecodeCompoundFailureKind.MinorVersionMismatch, -1, 0U, declared);
            }

            for (uint index = 0; index < declared; index++)
            {
                if (reader.RemainingLength < 4)
                {
                    return new HardeningDecodeCompoundExpectation(HardeningDecodeCompoundFailureKind.BadXdr, (int)index, OpIllegal, declared);
                }

                int position = reader.Position;
                uint opcode = new XdrReader(payload.AsMemory(position)).ReadUInt32();
                if (!_DefinedOperations.Contains(opcode))
                {
                    return new HardeningDecodeCompoundExpectation(HardeningDecodeCompoundFailureKind.OpIllegal, (int)index, OpIllegal, declared);
                }

                if (index == MaximumOperations)
                {
                    return new HardeningDecodeCompoundExpectation(HardeningDecodeCompoundFailureKind.Resource, (int)index, opcode, declared);
                }

                if (!_Grammar.TryConsume("nfs_argop4", reader))
                {
                    HardeningDecodeCompoundFailureKind kind = HardeningDecodeCompoundFailureKind.BadXdr;
                    if (opcode == OpPutFh && payload.Length - position >= 8)
                    {
                        uint length = new XdrReader(payload.AsMemory(position + 4)).ReadUInt32();
                        if (length > 128U && length <= (uint)(payload.Length - position - 8))
                        {
                            kind = HardeningDecodeCompoundFailureKind.BadHandle;
                        }
                    }

                    return new HardeningDecodeCompoundExpectation(kind, (int)index, opcode, declared);
                }
            }

            if (reader.RemainingLength != 0)
            {
                return new HardeningDecodeCompoundExpectation(HardeningDecodeCompoundFailureKind.GarbageArgs, -1, 0U, declared);
            }

            return new HardeningDecodeCompoundExpectation(HardeningDecodeCompoundFailureKind.None, -1, 0U, declared);
        }

        internal HardeningDecodeCompoundReply? Check(string target, HardeningDecodeCompoundExpectation expectation, RpcMessageEnvelope reply, string context)
        {
            string where = target + " " + context;
            accept_stat? status = HardeningDecodeHarness.GetAcceptStatus(reply);
            if (expectation.Kind == HardeningDecodeCompoundFailureKind.GarbageArgs)
            {
                if (status != accept_stat.GARBAGE_ARGS)
                {
                    throw new InvalidOperationException("An undecodable COMPOUND header or trailing bytes must get GARBAGE_ARGS, got " + HardeningDecodeHarness.Describe(reply) + ": " + where);
                }

                return null;
            }

            if (status != accept_stat.SUCCESS)
            {
                throw new InvalidOperationException("A COMPOUND whose header decodes must be accepted with SUCCESS, got " + HardeningDecodeHarness.Describe(reply) + " (" + expectation + "): " + where);
            }

            HardeningDecodeCompoundReply parsed = HardeningDecodeCompoundReply.Parse(reply, _Grammar)
                ?? throw new InvalidOperationException("The COMPOUND4res is not a valid encoding: " + where + " reply " + HardeningDecodeMutator.Hex(reply.ProcedurePayload.Span, 160));
            int count = parsed.Statuses.Count;
            int last = count == 0 ? Ok : parsed.Statuses[count - 1];
            bool emptyMismatch = count == 0 && parsed.Status == MinorVersMismatch && expectation.Kind == HardeningDecodeCompoundFailureKind.MinorVersionMismatch;
            if (parsed.Status != last && !emptyMismatch)
            {
                throw new InvalidOperationException("The COMPOUND status " + parsed.Status + " is not the status of the last result " + last + ": " + where);
            }

            for (int index = 0; index < count; index++)
            {
                int resultStatus = parsed.Statuses[index];
                if (index < count - 1 && resultStatus != Ok)
                {
                    throw new InvalidOperationException("Result " + index + " failed with " + resultStatus + " but later results follow: " + where);
                }

                if (resultStatus == ServerFault)
                {
                    throw new InvalidOperationException("Result " + index + " (op " + parsed.Opcodes[index] + ") is NFS4ERR_SERVERFAULT, an unexpected server failure: " + where);
                }

                bool beforeFailure = expectation.FailureIndex < 0 || index < expectation.FailureIndex;
                if (resultStatus == BadXdr && beforeFailure && !AttributeCarryingOperations.Contains(parsed.Opcodes[index]))
                {
                    throw new InvalidOperationException("Result " + index + " (op " + parsed.Opcodes[index] + ") is NFS4ERR_BADXDR although its arguments decode: " + where);
                }
            }

            if (expectation.Kind == HardeningDecodeCompoundFailureKind.MinorVersionMismatch)
            {
                if (parsed.Status != MinorVersMismatch || count != 0)
                {
                    throw new InvalidOperationException("An unsupported minor version must get NFS4ERR_MINOR_VERS_MISMATCH and no results, got " + parsed.Status + " with " + count + " results: " + where);
                }

                return parsed;
            }

            if (expectation.FailureIndex < 0)
            {
                if (count > expectation.DeclaredCount)
                {
                    throw new InvalidOperationException("The reply has " + count + " results for " + expectation.DeclaredCount + " operations: " + where);
                }

                return parsed;
            }

            if (count > expectation.FailureIndex + 1)
            {
                throw new InvalidOperationException("The reply has results after operation " + expectation.FailureIndex + ", which cannot be decoded (" + expectation + "): " + where);
            }

            if (count == expectation.FailureIndex + 1 && (count == 1 || parsed.Statuses[count - 2] == Ok))
            {
                int expected = expectation.Kind switch
                {
                    HardeningDecodeCompoundFailureKind.BadHandle => BadHandle,
                    HardeningDecodeCompoundFailureKind.OpIllegal => OpIllegalStatus,
                    HardeningDecodeCompoundFailureKind.Resource => Resource,
                    _ => BadXdr,
                };

                if (last != expected || parsed.Opcodes[count - 1] != expectation.FailureOpcode)
                {
                    throw new InvalidOperationException(
                        "Operation " + expectation.FailureIndex + " (" + expectation + ") must get op " + expectation.FailureOpcode + " status " + expected
                        + ", got op " + parsed.Opcodes[count - 1] + " status " + last + ": " + where);
                }
            }

            return parsed;
        }

        private static int PrefixLength(List<byte[]> operations)
        {
            int length = 0;
            for (int index = 0; index < operations.Count && index < 2; index++)
            {
                if (operations[index].Length >= 4 && (operations[index][3] == OpSequence || operations[index][3] == OpPutRootFh))
                {
                    length += operations[index].Length;
                }
            }

            return length;
        }

        private static void WriteChannel(XdrWriter writer)
        {
            writer.WriteUInt32(0U);
            writer.WriteUInt32(1024U * 1024U);
            writer.WriteUInt32(1024U * 1024U);
            writer.WriteUInt32(64U * 1024U);
            writer.WriteUInt32(64U);
            writer.WriteUInt32(4U);
            writer.WriteUInt32(0U);
        }

        private bool OverrideValue(string typeName, Random random, XdrWriter writer)
        {
            switch (typeName)
            {
                case "nfs_fh4":
                    if (random.Next(10) < 7)
                    {
                        writer.WriteVariableOpaque(random.Next(2) == 0 ? _Harness.RootHandle : _Harness.FileHandle);
                        return true;
                    }

                    return false;
                case "component4":
                    if (random.Next(2) == 0)
                    {
                        string[] names = new string[] { "hello.txt", "dir", "new.txt", "..", "." };
                        writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(names[random.Next(names.Length)]));
                        return true;
                    }

                    return false;
                default:
                    return false;
            }
        }
    }
}
