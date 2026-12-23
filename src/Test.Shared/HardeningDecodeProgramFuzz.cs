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
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Fuzz driver for the RPC programs whose procedures take one XDR argument (NFSv3, MOUNT v3, NLM v4, NSM, portmapper v2,
    /// rpcbind v3 and v4). Every iteration generates a valid argument for a random procedure from the vendored <c>.x</c>
    /// grammar, mutates it, and checks the reply against RFC 5531 Section 9: an argument the grammar rejects gets
    /// GARBAGE_ARGS, a valid one never does, nothing ever gets SYSTEM_ERR or throws, and a SUCCESS reply carries a result that
    /// is itself a valid encoding of the procedure's result type.
    /// </summary>
    internal static class HardeningDecodeProgramFuzz
    {
        internal static async Task<HardeningDecodeFuzzReport> RunAsync(
            string target,
            HardeningDecodeXdrGrammar grammar,
            IReadOnlyList<HardeningDecodeProcedure> procedures,
            Func<uint, ReadOnlyMemory<byte>, RpcMessageEnvelope> createCall,
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> dispatch,
            CancellationToken cancellationToken)
        {
            return await RunAsync(target, grammar, procedures, createCall, dispatch, null, cancellationToken).ConfigureAwait(false);
        }

            /// <summary>
        /// Runs the fuzz target; <paramref name="semanticRejection"/>, when given, names valid encodings the program may still
        /// answer with GARBAGE_ARGS because a field's value (not its encoding) is unusable, such as an empty NSM host name.
        /// </summary>
        internal static async Task<HardeningDecodeFuzzReport> RunAsync(
            string target,
            HardeningDecodeXdrGrammar grammar,
            IReadOnlyList<HardeningDecodeProcedure> procedures,
            Func<uint, ReadOnlyMemory<byte>, RpcMessageEnvelope> createCall,
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>> dispatch,
            Func<HardeningDecodeProcedure, byte[], bool>? semanticRejection,
            CancellationToken cancellationToken)
        {
            Random random = FuzzSettings.CreateRandom(target);
            int iterations = FuzzSettings.Iterations;
            HardeningDecodeFuzzReport report = new HardeningDecodeFuzzReport(target);
            Stopwatch stopwatch = Stopwatch.StartNew();
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                HardeningDecodeProcedure procedure = procedures[random.Next(procedures.Count)];
                byte[] valid = procedure.TakesVoid ? Array.Empty<byte>() : grammar.Generate(procedure.ArgumentType, random);
                StringBuilder mutation = new StringBuilder();
                byte[] payload = HardeningDecodeMutator.Mutate(valid, random, 0, mutation);
                bool expectValid = grammar.IsValid(procedure.ArgumentType, payload);
                string context = target + " seed " + FuzzSettings.Seed + " iteration " + iteration + " " + procedure.Name
                    + " mutation " + mutation + " payload " + HardeningDecodeMutator.Hex(payload, 96);

                RpcMessageEnvelope request = createCall(procedure.Number, payload);
                RpcMessageEnvelope reply = await HardeningDecodeHarness.CallAsync(token => dispatch(request, token), context, cancellationToken).ConfigureAwait(false);
                accept_stat? status = HardeningDecodeHarness.GetAcceptStatus(reply);
                report.Record(expectValid, status);
                if (status == accept_stat.SYSTEM_ERR)
                {
                    throw new InvalidOperationException("SYSTEM_ERR for a decode case: " + context);
                }

                if (reply.Header.xid != request.Header.xid)
                {
                    throw new InvalidOperationException("The reply xid " + reply.Header.xid + " does not match the call: " + context);
                }

                if (reply.Header.body?.rbody?.stat == reply_stat.MSG_DENIED || status == accept_stat.PROC_UNAVAIL)
                {
                    // An authentication rejection, or a procedure the program does not implement, comes before its
                    // arguments are decoded (RFC 5531 Section 9), so it is a correct answer whatever the payload.
                    continue;
                }

                if (!expectValid && status != accept_stat.GARBAGE_ARGS)
                {
                    throw new InvalidOperationException(
                        "An argument that is not a valid XDR encoding must get GARBAGE_ARGS (RFC 5531 Section 9), got " + HardeningDecodeHarness.Describe(reply) + ": " + context);
                }

                if (expectValid && status == accept_stat.GARBAGE_ARGS && (semanticRejection is null || !semanticRejection(procedure, payload)))
                {
                    throw new InvalidOperationException("A valid argument got GARBAGE_ARGS: " + context);
                }

                if (status == accept_stat.SUCCESS && !grammar.IsValid(procedure.ResultType, reply.ProcedurePayload))
                {
                    throw new InvalidOperationException(
                        "The SUCCESS reply is not a valid encoding of the procedure's result type: " + context
                        + " reply " + HardeningDecodeMutator.Hex(reply.ProcedurePayload.Span, 96));
                }
            }

            report.Finish(iterations, stopwatch.Elapsed);
            return report;
        }
    }
}
