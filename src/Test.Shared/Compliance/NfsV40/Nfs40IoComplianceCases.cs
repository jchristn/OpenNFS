namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 data operations: READ, WRITE and COMMIT (RFC 7530 Sections 16.23, 16.36 and 16.3).
    /// </summary>
    internal static class Nfs40IoComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Server("ReadPositive", "RFC 7530 16.23: READ returns the data and eof, with an open stateid, the anonymous stateid and the READ bypass stateid; a read at or past the end returns no data and eof", Names("READ"), Names(), ReadPositiveAsync),
                Server("ReadErrors", "RFC 7530 16.23: READ errors ISDIR on a directory, INVAL on another non-file, OPENMODE (write-only open) and NOFILEHANDLE", Names("READ"), Names("READ:NFS4ERR_ISDIR", "READ:NFS4ERR_INVAL", "READ:NFS4ERR_OPENMODE", "READ:NFS4ERR_NOFILEHANDLE"), ReadErrorsAsync),
                Server("WritePositive", "RFC 7530 16.36: WRITE stores the data, returns count, committed at least as stable as asked and a verifier that COMMIT repeats", Names("WRITE", "COMMIT"), Names(), WritePositiveAsync),
                ServerRaw("ReadUnknownStateId", "RFC 7530 9.1.4 and 16.23: READ with a stateid the server never issued is NFS4ERR_BAD_STATEID, and with an older seqid NFS4ERR_OLD_STATEID; SETATTR of size likewise", Names("READ", "SETATTR"), Names("READ:NFS4ERR_BAD_STATEID", "READ:NFS4ERR_OLD_STATEID", "SETATTR:NFS4ERR_BAD_STATEID"), cancellationToken => WithServerAsync(ReadUnknownStateIdAsync, cancellationToken)),
                ServerRaw("WriteAnonymousStateId", "RFC 7530 9.1.4.3: WRITE with the anonymous stateid succeeds when no share reservation or lock conflicts", Names("WRITE"), Names(), cancellationToken => WithServerAsync(WriteAnonymousStateIdAsync, cancellationToken)),
                Server("WriteErrors", "RFC 7530 16.36: WRITE errors ISDIR, BAD_STATEID, OPENMODE (read-only open), ROFS and NOFILEHANDLE", Names("WRITE"), Names("WRITE:NFS4ERR_ISDIR", "WRITE:NFS4ERR_BAD_STATEID", "WRITE:NFS4ERR_OPENMODE", "WRITE:NFS4ERR_ROFS", "WRITE:NFS4ERR_NOFILEHANDLE"), WriteErrorsAsync),
                Server("CommitErrors", "RFC 7530 16.3: COMMIT errors ISDIR on a directory, SYMLINK or INVAL on a symbolic link, and NOFILEHANDLE", Names("COMMIT"), Names("COMMIT:NFS4ERR_ISDIR", "COMMIT:NFS4ERR_NOFILEHANDLE"), CommitErrorsAsync),
            };
        }

        private static async Task ReadPositiveAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            byte[] content = Encoding.UTF8.GetBytes(Nfs40ComplianceServer.FileContent);
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "read-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res whole = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(opened.StateId, 0UL, 4096U)).ConfigureAwait(false);
            Nfs40Check.Ok(whole, "READ with the open stateid");
            READ4resok wholeResult = whole.resarray![1].opread!.resok4!;
            Nfs40Check.That(wholeResult.data.AsSpan().SequenceEqual(content), "READ returns the file content.");
            Nfs40Check.That(wholeResult.eof, "READ to the end sets eof.");

            COMPOUND4res part = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(Nfs40Ops.AnonymousStateId, 6UL, 4U)).ConfigureAwait(false);
            Nfs40Check.Ok(part, "READ with the anonymous stateid");
            READ4resok partResult = part.resarray![1].opread!.resok4!;
            Nfs40Check.That(Encoding.UTF8.GetString(partResult.data!) == "comp" && !partResult.eof, "A partial READ returns the range without eof.");

            COMPOUND4res bypass = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(Nfs40Ops.BypassStateId, 0UL, 5U)).ConfigureAwait(false);
            Nfs40Check.Ok(bypass, "READ with the READ bypass stateid");
            Nfs40Check.That(Encoding.UTF8.GetString(bypass.resarray![1].opread!.resok4!.data!) == "hello", "The bypass stateid reads the data.");

            COMPOUND4res past = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(opened.StateId, 1000UL, 10U)).ConfigureAwait(false);
            Nfs40Check.Ok(past, "READ past the end");
            READ4resok pastResult = past.resarray![1].opread!.resok4!;
            Nfs40Check.That((pastResult.data?.Length ?? 0) == 0 && pastResult.eof, "READ past the end returns no data and eof (RFC 7530 16.23.5).");
        }

        private static async Task ReadErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.Read(Nfs40Ops.AnonymousStateId, 0UL, 10U)).ConfigureAwait(false), nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_ISDIR, "READ of a directory");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateSymlink("lnk", "file.txt")).ConfigureAwait(false), "CREATE symlink");
            COMPOUND4res link = await client.SendAtAsync("lnk", cancellationToken, Nfs40Ops.Read(Nfs40Ops.AnonymousStateId, 0UL, 10U)).ConfigureAwait(false);
            Nfs40Check.Fails(link, nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_INVAL, "READ of a symbolic link (RFC 7530 16.23.5: NFS4ERR_INVAL for a non-file that is not a directory)");


            Nfs40OpenedFile writeOnly = await client.OpenAsync(string.Empty, "file.txt", "write-only-owner", 0U, Nfs40Ops.AccessWrite, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            COMPOUND4res openMode = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(writeOnly.Handle), Nfs40Ops.Read(writeOnly.StateId, 0UL, 10U)).ConfigureAwait(false);
            nfsstat4 openModeStatus = Nfs40Ops.StatusOf(Nfs40Check.Last(openMode));
            Nfs40Check.That(openModeStatus == nfsstat4.NFS4ERR_OPENMODE || openModeStatus == nfsstat4.NFS4_OK, "READ with a write-only open is NFS4ERR_OPENMODE, or allowed (RFC 7530 9.1.4.4 lets a server allow it), got " + openModeStatus + ".");

            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.Read(Nfs40Ops.AnonymousStateId, 0UL, 10U)).ConfigureAwait(false), nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_NOFILEHANDLE, "READ without a filehandle");
        }

        private static async Task WritePositiveAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "written.txt", "write-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, true, cancellationToken).ConfigureAwait(false);
            byte[] data = Encoding.UTF8.GetBytes("unstable-bytes");
            COMPOUND4res unstable = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Write(opened.StateId, 0UL, stable_how4.UNSTABLE4, data)).ConfigureAwait(false);
            Nfs40Check.Ok(unstable, "WRITE UNSTABLE4");
            WRITE4resok unstableResult = unstable.resarray![1].opwrite!.resok4!;
            Nfs40Check.That(unstableResult.count!.Value == (uint)data.Length, "WRITE count is the data length.");
            Nfs40Check.That(unstableResult.writeverf?.Value?.Length == 8, "WRITE returns an 8-byte verifier.");

            COMPOUND4res commit = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Commit(0UL, 0U)).ConfigureAwait(false);
            Nfs40Check.Ok(commit, "COMMIT of the whole file");
            Nfs40Check.That(commit.resarray![1].opcommit!.resok4!.writeverf!.Value.AsSpan().SequenceEqual(unstableResult.writeverf!.Value), "COMMIT returns the WRITE verifier while the server has not restarted (RFC 7530 16.3.4).");

            byte[] more = Encoding.UTF8.GetBytes("+file-sync");
            COMPOUND4res fileSync = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Write(opened.StateId, (ulong)data.Length, stable_how4.FILE_SYNC4, more), Nfs40Ops.GetAttr(4)).ConfigureAwait(false);
            Nfs40Check.Ok(fileSync, "WRITE FILE_SYNC4");
            Nfs40Check.That(fileSync.resarray![1].opwrite!.resok4!.committed == stable_how4.FILE_SYNC4, "committed is FILE_SYNC4 when FILE_SYNC4 was asked (RFC 7530 16.36.4).");
            Nfs40Check.That(Nfs40AttributeValues.Decode(fileSync.resarray[2].opgetattr!.resok4!.obj_attributes!).Number(4) == (ulong)(data.Length + more.Length), "size grows with the write.");

            COMPOUND4res empty = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Write(opened.StateId, 0UL, stable_how4.DATA_SYNC4, Array.Empty<byte>())).ConfigureAwait(false);
            Nfs40Check.Ok(empty, "WRITE of zero bytes");
            Nfs40Check.That(empty.resarray![1].opwrite!.resok4!.count!.Value == 0U, "A zero-length WRITE returns count 0.");

            COMPOUND4res closed = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Close(opened.StateId, opened.NextSeqid)).ConfigureAwait(false);
            Nfs40Check.Ok(closed, "CLOSE");
            Nfs40Check.That(File.ReadAllText(server.HostPath("written.txt")) == "unstable-bytes+file-sync", "The host file holds the written data.");

        }

        private static async Task ReadUnknownStateIdAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "old-read-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            stateid4 bogus = Nfs40OpenComplianceCases.Unissued(opened.StateId, 7);
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Read(bogus, 0UL, 10U)).ConfigureAwait(false), nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_BAD_STATEID, "READ with a stateid the server never issued");
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.SetAttr(bogus, Nfs40Ops.SizeAttribute(1UL))).ConfigureAwait(false), nfs_opnum4.OP_SETATTR, nfsstat4.NFS4ERR_BAD_STATEID, "SETATTR size with a stateid the server never issued");
            stateid4 earlierInstance = new stateid4 { seqid = 1U, other = new byte[] { 0, 0, 0, 1, 7, 7, 7, 7, 7, 7, 7, 7 } };
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Read(earlierInstance, 0UL, 10U)).ConfigureAwait(false), nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_STALE_STATEID, "READ with a stateid of an earlier server instance (RFC 7530 13.1.5.6)");
            await client.ReopenAsync(opened, string.Empty, "file.txt", "old-read-owner", Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, cancellationToken).ConfigureAwait(false);
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.OpenDowngrade(opened.StateId, opened.NextSeqid, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone)).ConfigureAwait(false), "OPEN_DOWNGRADE");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.Read(opened.StateId, 0UL, 10U)).ConfigureAwait(false), nfs_opnum4.OP_READ, nfsstat4.NFS4ERR_OLD_STATEID, "READ with the stateid seqid before OPEN_DOWNGRADE");
        }

        private static async Task WriteAnonymousStateIdAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res anonymous = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Write(Nfs40Ops.AnonymousStateId, 0UL, stable_how4.FILE_SYNC4, Encoding.UTF8.GetBytes("U"))).ConfigureAwait(false);
            Nfs40Check.Ok(anonymous, "WRITE with the anonymous stateid");
        }

        private static async Task WriteErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            byte[] data = new byte[] { 1, 2, 3 };
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.Write(Nfs40Ops.AnonymousStateId, 0UL, stable_how4.FILE_SYNC4, data)).ConfigureAwait(false), nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_ISDIR, "WRITE to a directory");
            Nfs40OpenedFile readOnlyOpen = await client.OpenAsync(string.Empty, "file.txt", "read-only-owner", 0U, Nfs40Ops.AccessRead, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            stateid4 bogus = Nfs40OpenComplianceCases.Unissued(readOnlyOpen.StateId, 5);
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Write(bogus, 0UL, stable_how4.FILE_SYNC4, data)).ConfigureAwait(false), nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_BAD_STATEID, "WRITE with a stateid the server never issued");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(readOnlyOpen.Handle), Nfs40Ops.Write(readOnlyOpen.StateId, 0UL, stable_how4.FILE_SYNC4, data)).ConfigureAwait(false), nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_OPENMODE, "WRITE with an open for READ only");
            byte[] readOnly = await server.GetReadOnlyRootHandleAsync(cancellationToken).ConfigureAwait(false);
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(readOnly), Nfs40Ops.Lookup("readme.txt"), Nfs40Ops.Write(Nfs40Ops.AnonymousStateId, 0UL, stable_how4.FILE_SYNC4, data)).ConfigureAwait(false), nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_ROFS, "WRITE in a read-only export");
            Nfs40Check.That(File.ReadAllText(Path.Combine(server.ReadOnlyDirectory, "readme.txt")) == "read-only", "The read-only file is unchanged.");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.Write(Nfs40Ops.AnonymousStateId, 0UL, stable_how4.FILE_SYNC4, data)).ConfigureAwait(false), nfs_opnum4.OP_WRITE, nfsstat4.NFS4ERR_NOFILEHANDLE, "WRITE without a filehandle");
        }

        private static async Task CommitErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.Commit(0UL, 0U)).ConfigureAwait(false), nfs_opnum4.OP_COMMIT, nfsstat4.NFS4ERR_ISDIR, "COMMIT of a directory");
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.CreateSymlink("lnk", "file.txt")).ConfigureAwait(false), "CREATE symlink");
            COMPOUND4res link = await client.SendAtAsync("lnk", cancellationToken, Nfs40Ops.Commit(0UL, 0U)).ConfigureAwait(false);
            nfsstat4 linkStatus = Nfs40Ops.StatusOf(Nfs40Check.Last(link));
            Nfs40Check.That(linkStatus == nfsstat4.NFS4ERR_SYMLINK || linkStatus == nfsstat4.NFS4ERR_INVAL, "COMMIT of a symbolic link is NFS4ERR_SYMLINK or NFS4ERR_INVAL, got " + linkStatus + ".");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.Commit(0UL, 0U)).ConfigureAwait(false), nfs_opnum4.OP_COMMIT, nfsstat4.NFS4ERR_NOFILEHANDLE, "COMMIT without a filehandle");
        }
    }
}
