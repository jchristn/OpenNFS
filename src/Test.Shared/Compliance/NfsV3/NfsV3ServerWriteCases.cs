namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using Touchstone.Core;

    /// <summary>
    /// NFSv3 server compliance cases for WRITE and COMMIT (RFC 1813 3.3.7 and 3.3.21).
    /// </summary>
    internal static class NfsV3ServerWriteCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV3;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(Protocol, "WriteReturnsCountCommittedAndVerifier", "RFC 1813 3.3.7: WRITE returns file_wcc, count, a committed level at least the requested one and the same 8-byte verifier for every write", new[] { "WRITE" }, WriteAsync),
                ComplianceCases.Server(Protocol, "WriteOnReadOnlyExportIsRofs", "RFC 1813 3.3.7: WRITE on a read-only export is NFS3ERR_ROFS", new[] { "WRITE" }, WriteReadOnlyAsync, new[] { "WRITE:NFS3ERR_ROFS" }),
                ComplianceCases.Server(Protocol, "WriteToDirectoryIsInvalOrIsDir", "RFC 1813 3.3.7: WRITE to a directory is refused with NFS3ERR_INVAL (or NFS3ERR_ISDIR)", new[] { "WRITE" }, WriteDirectoryAsync, new[] { "WRITE:NFS3ERR_INVAL" }),
                ComplianceCases.Server(Protocol, "WriteCountBeyondDataIsGarbageArgs", "RFC 1813 3.3.7: a WRITE whose count exceeds the opaque data length is GARBAGE_ARGS or NFS3ERR_INVAL", new[] { "WRITE" }, WriteCountMismatchAsync, new[] { "WRITE:NFS3ERR_INVAL" }),
                ComplianceCases.Server(Protocol, "CommitReturnsWriteVerifier", "RFC 1813 3.3.21: COMMIT after UNSTABLE writes returns file_wcc and the verifier the writes returned, and the data is on disk", new[] { "COMMIT", "WRITE" }, CommitAsync),
            };
        }

        private static Task WriteAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "w.bin", ct).ConfigureAwait(false);
                    WRITE3res unstable = await V3Nfs.WriteAsync(nfs, file, 0, new byte[] { 1, 2, 3, 4 }, stable_how.UNSTABLE, ct).ConfigureAwait(false);
                    V3Expect.Status(unstable.status, nfsstat3.NFS3_OK, "WRITE UNSTABLE");
                    V3Expect.Wcc(unstable.resok?.file_wcc, ftype3.NF3REG, "WRITE file_wcc");
                    V3Expect.True(unstable.resok!.count!.Value!.Value == 4, "WRITE must report count 4.");
                    V3Expect.True(unstable.resok.committed is not null, "WRITE must report committed.");
                    V3Expect.True(unstable.resok.verf?.Value?.Length == 8, "WRITE verifier is NFS3_WRITEVERFSIZE (8) bytes.");

                    WRITE3res fileSync = await V3Nfs.WriteAsync(nfs, file, 4, new byte[] { 5, 6 }, stable_how.FILE_SYNC, ct).ConfigureAwait(false);
                    V3Expect.Status(fileSync.status, nfsstat3.NFS3_OK, "WRITE FILE_SYNC");
                    V3Expect.True(fileSync.resok!.committed == stable_how.FILE_SYNC, "WRITE FILE_SYNC must be committed FILE_SYNC (RFC 1813 3.3.7: committed is at least stable).");
                    V3Expect.True(fileSync.resok.verf!.Value!.SequenceEqual(unstable.resok.verf!.Value!), "WRITE verifiers must not change while the server runs.");
                    V3Expect.True(fileSync.resok.file_wcc!.before!.attributes!.size!.Value!.Value == 4 && fileSync.resok.file_wcc.after!.attributes!.size!.Value!.Value == 6, "WRITE file_wcc must show size 4 before and 6 after.");

                    WRITE3res dataSync = await V3Nfs.WriteAsync(nfs, file, 10, new byte[] { 9 }, stable_how.DATA_SYNC, ct).ConfigureAwait(false);
                    V3Expect.True(dataSync.resok!.committed == stable_how.DATA_SYNC || dataSync.resok.committed == stable_how.FILE_SYNC, "WRITE DATA_SYNC must be committed DATA_SYNC or FILE_SYNC.");
                    byte[] content = File.ReadAllBytes(Path.Combine(server.ExportDirectory, "w.bin"));
                    V3Expect.True(content.Length == 11 && content[4] == 5 && content[5] == 6 && content[6] == 0 && content[10] == 9, "WRITE past end of file leaves a zero-filled gap.");
                },
                cancellationToken);
        }

        private static Task WriteReadOnlyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] readOnlyRoot = await server.MountAsync(V3ComplianceServer.ReadOnlyExportPath, ct).ConfigureAwait(false);
                    byte[] file = await V3Nfs.LookupHandleAsync(nfs, readOnlyRoot, "ro.txt", ct).ConfigureAwait(false);
                    WRITE3res result = await V3Nfs.WriteAsync(nfs, file, 0, new byte[] { 1 }, stable_how.FILE_SYNC, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_ROFS, "WRITE on a read-only export");
                    V3Expect.True(File.ReadAllText(Path.Combine(server.ReadOnlyDirectory, "ro.txt")) == "read-only", "A refused WRITE must not change the file.");
                },
                cancellationToken);
        }

        private static Task WriteDirectoryAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    WRITE3res result = await V3Nfs.WriteAsync(nfs, root, 0, new byte[] { 1 }, stable_how.FILE_SYNC, ct).ConfigureAwait(false);
                    V3Expect.True(result.status == nfsstat3.NFS3ERR_INVAL || result.status == nfsstat3.NFS3ERR_ISDIR, "WRITE to a directory must be NFS3ERR_INVAL or NFS3ERR_ISDIR, got " + result.status + ".");
                },
                cancellationToken);
        }

        private static Task WriteCountMismatchAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "mismatch.bin", ct).ConfigureAwait(false);
                    WRITE3args arguments = new WRITE3args
                    {
                        file = V3Xdr.Fh(file),
                        offset = V3Xdr.Offset(0),
                        count = V3Xdr.Count(100),
                        stable = stable_how.FILE_SYNC,
                        data = new byte[] { 1, 2, 3 },
                    };
                    OpenNFS.Rpc.RpcMessages.RpcMessageEnvelope reply = await nfs.CallAsync(V3Nfs.Write, V3ComplianceRpc.Encode(arguments, static (v, w) => v.WriteTo(w)), ct).ConfigureAwait(false);
                    OpenNFS.Rpc.Generated.accept_stat accept = V3ComplianceRpc.AcceptStatus(reply);
                    if (accept == OpenNFS.Rpc.Generated.accept_stat.GARBAGE_ARGS)
                    {
                        return;
                    }

                    WRITE3res result = V3ComplianceRpc.Decode(reply, WRITE3res.ReadFrom, "WRITE count 100 with 3 data bytes");
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_INVAL, "WRITE whose count (100) exceeds the data (3 bytes)");
                },
                cancellationToken);
        }

        private static Task CommitAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "c.bin", ct).ConfigureAwait(false);
                    WRITE3res write = await V3Nfs.WriteAsync(nfs, file, 0, new byte[] { 7, 7, 7 }, stable_how.UNSTABLE, ct).ConfigureAwait(false);
                    COMMIT3res commit = await V3Nfs.CommitAsync(nfs, file, 0, 0, ct).ConfigureAwait(false);
                    V3Expect.Status(commit.status, nfsstat3.NFS3_OK, "COMMIT");
                    V3Expect.Wcc(commit.resok?.file_wcc, ftype3.NF3REG, "COMMIT file_wcc");
                    V3Expect.True(commit.resok!.verf!.Value!.SequenceEqual(write.resok!.verf!.Value!), "COMMIT must return the verifier of the WRITEs it commits (RFC 1813 3.3.21).");
                    V3Expect.True(File.ReadAllBytes(Path.Combine(server.ExportDirectory, "c.bin")).Length == 3, "Committed data must be in the file.");
                },
                cancellationToken);
        }
    }
}
