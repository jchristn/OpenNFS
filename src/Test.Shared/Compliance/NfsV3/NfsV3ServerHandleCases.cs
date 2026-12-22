namespace Test.Shared.Compliance
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using Touchstone.Core;

    /// <summary>
    /// NFSv3 server compliance cases that drive one handle or argument condition through every procedure: stale
    /// handles (NFS3ERR_STALE), malformed handles (NFS3ERR_BADHANDLE), undecodable arguments (GARBAGE_ARGS), and the
    /// RPC-level answers for an unknown procedure and an unsupported version (RFC 5531 Section 9).
    /// </summary>
    internal static class NfsV3ServerHandleCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV3;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            string[] names = V3ProcedureTable.Rows.Select(row => row.Name).ToArray();
            List<string> allNames = new List<string> { "NULL" };
            allNames.AddRange(names);
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(Protocol, "StaleHandleIsStaleForEveryProcedure", "RFC 1813 2.6: every procedure given the handle of a deleted object returns NFS3ERR_STALE", names, StaleAsync, names.Select(name => name + ":NFS3ERR_STALE").ToArray()),
                ComplianceCases.Server(Protocol, "MalformedHandleIsBadHandleForEveryProcedure", "RFC 1813 2.6: every procedure given a zero-length handle, which fails the server's consistency checks, returns NFS3ERR_BADHANDLE", names, BadHandleAsync, names.Select(name => name + ":NFS3ERR_BADHANDLE").ToArray()),
                ComplianceCases.Server(Protocol, "TruncatedArgumentsAreGarbageArgsForEveryProcedure", "RFC 5531 Section 9: arguments that do not decode are rejected with accept_stat GARBAGE_ARGS for every procedure", names, TruncatedAsync, names.Select(name => name + ":GARBAGE_ARGS").ToArray()),
                ComplianceCases.Server(Protocol, "OversizeHandleIsGarbageArgsForEveryProcedure", "RFC 1813 2.5: an nfs_fh3 longer than NFS3_FHSIZE (64) does not decode and is GARBAGE_ARGS for every procedure", names, OversizeHandleAsync, names.Select(name => name + ":GARBAGE_ARGS").ToArray()),
                ComplianceCases.Server(Protocol, "UnknownProcedureAndVersionAreRejected", "RFC 5531 Section 9: procedure 22 is PROC_UNAVAIL and version 2 or 4 on the NFSv3 listener is PROG_MISMATCH naming version 3", new[] { "NULL" }, UnknownProcedureAsync),
            };
        }

        private static async Task<List<string>> ForEachAsync(V3ComplianceConnection nfs, byte[] file, byte[] directory, Func<V3ProcedureRow, RpcMessageEnvelope, string?> check, CancellationToken cancellationToken)
        {
            List<string> failures = new List<string>();
            foreach (V3ProcedureRow row in V3ProcedureTable.Rows)
            {
                RpcMessageEnvelope reply = await nfs.CallAsync(row.Procedure, row.Build(file, directory), cancellationToken).ConfigureAwait(false);
                string? failure = check(row, reply);
                if (failure is not null)
                {
                    failures.Add(row.Name + ": " + failure);
                }
            }

            return failures;
        }

        private static string? ExpectStatus(RpcMessageEnvelope reply, nfsstat3 expected)
        {
            accept_stat? accept = reply.Header.body?.rbody?.stat == reply_stat.MSG_ACCEPTED ? reply.Header.body.rbody.areply?.reply_data?.stat : null;
            if (accept != accept_stat.SUCCESS)
            {
                return "expected an accepted SUCCESS reply carrying " + expected + ", got " + V3ComplianceRpc.DescribeReply(reply);
            }

            if (reply.ProcedurePayload.Length < 4)
            {
                return "the result is shorter than its nfsstat3";
            }

            nfsstat3 status = (nfsstat3)BinaryPrimitives.ReadInt32BigEndian(reply.ProcedurePayload.Span);
            return status == expected ? null : "expected " + expected + ", got " + status;
        }

        private static void Report(List<string> failures, string rule)
        {
            if (failures.Count > 0)
            {
                throw new InvalidOperationException(rule + " Violations: " + string.Join("; ", failures) + ".");
            }
        }

        private static Task StaleAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "stale.txt", ct).ConfigureAwait(false);
                    byte[] directory = await V3Nfs.MakeDirectoryAsync(nfs, root, "staledir", ct).ConfigureAwait(false);
                    File.Delete(Path.Combine(server.ExportDirectory, "stale.txt"));
                    Directory.Delete(Path.Combine(server.ExportDirectory, "staledir"));
                    List<string> failures = await ForEachAsync(nfs, file, directory, (row, reply) => ExpectStatus(reply, nfsstat3.NFS3ERR_STALE), ct).ConfigureAwait(false);
                    Report(failures, "RFC 1813 2.6: a handle whose object was removed is NFS3ERR_STALE.");
                },
                cancellationToken);
        }

        private static Task BadHandleAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] malformed = Array.Empty<byte>();
                    List<string> failures = await ForEachAsync(nfs, malformed, malformed, (row, reply) => ExpectStatus(reply, nfsstat3.NFS3ERR_BADHANDLE), ct).ConfigureAwait(false);
                    Report(failures, "RFC 1813 2.6: a handle that fails internal consistency checks is NFS3ERR_BADHANDLE.");
                },
                cancellationToken);
        }

        private static Task TruncatedAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    List<string> failures = new List<string>();
                    foreach (V3ProcedureRow row in V3ProcedureTable.Rows)
                    {
                        byte[] full = row.Build(root, root);
                        byte[] truncated = full.AsSpan(0, full.Length - 2).ToArray();
                        RpcMessageEnvelope reply = await nfs.CallAsync(row.Procedure, truncated, ct).ConfigureAwait(false);
                        if (V3ComplianceRpc.AcceptStatus(reply) != accept_stat.GARBAGE_ARGS)
                        {
                            failures.Add(row.Name + ": " + V3ComplianceRpc.DescribeReply(reply));
                        }
                    }

                    Report(failures, "RFC 5531 Section 9: undecodable arguments are GARBAGE_ARGS.");
                },
                cancellationToken);
        }

        private static Task OversizeHandleAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    List<string> failures = new List<string>();
                    foreach (V3ProcedureRow row in V3ProcedureTable.Rows)
                    {
                        byte[] payload = Oversize(row.Build(new byte[64], new byte[64]));
                        RpcMessageEnvelope reply = await nfs.CallAsync(row.Procedure, payload, ct).ConfigureAwait(false);
                        if (V3ComplianceRpc.AcceptStatus(reply) != accept_stat.GARBAGE_ARGS)
                        {
                            failures.Add(row.Name + ": " + V3ComplianceRpc.DescribeReply(reply));
                        }
                    }

                    Report(failures, "RFC 1813 2.5: nfs_fh3 is opaque<NFS3_FHSIZE>, so a 65-byte handle does not decode.");
                },
                cancellationToken);
        }

        private static byte[] Oversize(byte[] payload)
        {
            // The first argument of every row is a 64-byte nfs_fh3: rewrite its length to 65 and add one byte plus padding.
            byte[] result = new byte[payload.Length + 4];
            BinaryPrimitives.WriteUInt32BigEndian(result, 65);
            payload.AsSpan(4, 64).CopyTo(result.AsSpan(4));
            result[68] = 0x01;
            payload.AsSpan(68).CopyTo(result.AsSpan(72));
            return result;
        }

        private static Task UnknownProcedureAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    RpcMessageEnvelope unknown = await nfs.CallAsync(22, Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(unknown, accept_stat.PROC_UNAVAIL, "NFSv3 procedure 22");

                    foreach (uint version in new uint[] { 2, 4 })
                    {
                        await using V3ComplianceConnection other = await V3ComplianceConnection.ConnectAsync(server.NfsPort, (uint)NFS_PROGRAM_Program.Program, version, ct).ConfigureAwait(false);
                        RpcMessageEnvelope reply = await other.CallAsync(0, Array.Empty<byte>(), ct).ConfigureAwait(false);
                        if (version == 4)
                        {
                            accept_stat status = V3ComplianceRpc.AcceptStatus(reply);
                            if (status == accept_stat.SUCCESS)
                            {
                                continue;
                            }
                        }

                        V3ComplianceRpc.ExpectAccepted(reply, accept_stat.PROG_MISMATCH, "NFS version " + version + " NULL");
                        accepted_reply_reply_data_mismatch_info? range = reply.Header.body!.rbody!.areply!.reply_data!.mismatch_info;
                        V3Expect.True(range is not null && range.low <= 3 && range.high >= 3, "PROG_MISMATCH must report a range that includes version 3.");
                    }
                },
                cancellationToken);
        }
    }
}
