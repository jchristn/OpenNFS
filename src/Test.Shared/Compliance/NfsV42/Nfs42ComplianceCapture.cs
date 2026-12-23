namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using OpenNFS.Protocol.V42.Generated;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Decodes the NFSv4 COMPOUND calls and replies a <see cref="FaultInjectingRpcProxy"/> recorded between
    /// OpenNFS.Client and the server, as RFC 7863 types.
    /// </summary>
    internal static class Nfs42ComplianceCapture
    {
        /// <summary>Decodes the recorded COMPOUND calls in order.</summary>
        /// <param name="proxy">The proxy.</param>
        /// <returns>The calls.</returns>
        internal static List<COMPOUND4args> Calls(FaultInjectingRpcProxy proxy)
        {
            ArgumentNullException.ThrowIfNull(proxy);
            List<COMPOUND4args> calls = new List<COMPOUND4args>();
            IReadOnlyList<CapturedRpcEnvelope> captured = proxy.CapturedClientRequests;
            for (int index = 0; index < captured.Count; index++)
            {
                if (captured[index].CallBody?.proc != 1U)
                {
                    continue;
                }

                XdrReader reader = new XdrReader(captured[index].Envelope.ProcedurePayload);
                calls.Add(COMPOUND4args.ReadFrom(reader));
            }

            return calls;
        }

        /// <summary>Decodes the recorded COMPOUND replies in order.</summary>
        /// <param name="proxy">The proxy.</param>
        /// <returns>The replies.</returns>
        internal static List<COMPOUND4res> Replies(FaultInjectingRpcProxy proxy)
        {
            ArgumentNullException.ThrowIfNull(proxy);
            List<COMPOUND4res> replies = new List<COMPOUND4res>();
            IReadOnlyList<CapturedRpcEnvelope> captured = proxy.CapturedServerReplies;
            for (int index = 0; index < captured.Count; index++)
            {
                if (captured[index].Envelope.ProcedurePayload.Length == 0)
                {
                    continue;
                }

                XdrReader reader = new XdrReader(captured[index].Envelope.ProcedurePayload);
                replies.Add(COMPOUND4res.ReadFrom(reader));
            }

            return replies;
        }

        /// <summary>Describes the operation numbers of a call, for example <c>SEQUENCE,PUTFH,SEEK</c>.</summary>
        /// <param name="call">The call.</param>
        /// <returns>The description.</returns>
        internal static string Shape(COMPOUND4args call)
        {
            ArgumentNullException.ThrowIfNull(call);
            nfs_argop4[] operations = call.argarray ?? Array.Empty<nfs_argop4>();
            List<string> names = new List<string>();
            for (int index = 0; index < operations.Length; index++)
            {
                names.Add((operations[index].argop ?? nfs_opnum4.OP_ILLEGAL).ToString().Substring(3));
            }

            return string.Join(",", names);
        }

        /// <summary>Finds the last call with a given shape.</summary>
        /// <param name="calls">Calls.</param>
        /// <param name="shape">Shape.</param>
        /// <returns>The call.</returns>
        /// <exception cref="InvalidOperationException">No call has that shape.</exception>
        internal static COMPOUND4args Last(IReadOnlyList<COMPOUND4args> calls, string shape)
        {
            for (int index = calls.Count - 1; index >= 0; index--)
            {
                if (Shape(calls[index]) == shape)
                {
                    return calls[index];
                }
            }

            throw new InvalidOperationException("The client sent no " + shape + " COMPOUND; it sent: " + Describe(calls) + ".");
        }

        /// <summary>Describes every call.</summary>
        /// <param name="calls">Calls.</param>
        /// <returns>The description.</returns>
        internal static string Describe(IReadOnlyList<COMPOUND4args> calls)
        {
            List<string> shapes = new List<string>();
            for (int index = 0; index < calls.Count; index++)
            {
                shapes.Add("[" + Shape(calls[index]) + "]");
            }

            return string.Join(" ", shapes);
        }
    }
}
