namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V42.Generated;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.2 server cases for the filehandle operations the listener dispatches: PUTROOTFH, PUTFH, SAVEFH and LOOKUP
    /// (RFC 8881 18.19, 18.21, 18.28, 18.13).
    /// </summary>
    internal static class NfsV42ComplianceFileHandleCases
    {
        private const ComplianceProtocol Protocol = ComplianceProtocol.NfsV42;

        /// <summary>Adds the cases.</summary>
        /// <param name="cases">Destination.</param>
        internal static void AddTo(List<TestCaseDescriptor> cases)
        {
            cases.Add(ComplianceCases.Server(Protocol, "Server.PUTROOTFH.SetsRoot", "PUTROOTFH sets the root as the current filehandle; LOOKUP of an export entry then succeeds (RFC 8881 18.21.3)", new[] { "PUTROOTFH", "LOOKUP" }, PutRootFhAsync));
            cases.Add(ComplianceCases.Server(Protocol, "Server.PUTFH.Handles", "PUTFH accepts a handle the server issued, and gets NFS4ERR_BADHANDLE for an empty handle and NFS4ERR_STALE for the handle of a removed file (RFC 8881 18.19.3, 15.1.2)", new[] { "PUTFH" }, PutFhAsync, new[] { "PUTFH:NFS4ERR_BADHANDLE", "PUTFH:NFS4ERR_STALE" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.SAVEFH.Handles", "SAVEFH saves the current filehandle (COPY then uses it as the source) and gets NFS4ERR_NOFILEHANDLE without one (RFC 8881 18.28.3)", new[] { "SAVEFH" }, SaveFhAsync, new[] { "SAVEFH:NFS4ERR_NOFILEHANDLE" }));
            cases.Add(ComplianceCases.Server(Protocol, "Server.LOOKUP.Errors", "LOOKUP gets NFS4ERR_NOENT for a missing name, NFS4ERR_NOTDIR on a file, NFS4ERR_INVAL for an empty name and NFS4ERR_NOFILEHANDLE without a current filehandle (RFC 8881 18.13.3)", new[] { "LOOKUP" }, LookupErrorsAsync, new[] { "LOOKUP:NFS4ERR_NOENT", "LOOKUP:NFS4ERR_NOTDIR", "LOOKUP:NFS4ERR_INVAL", "LOOKUP:NFS4ERR_NOFILEHANDLE" }));
        }

        private static Task PutRootFhAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                COMPOUND4res result = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutRootFh(), Nfs42ComplianceOps.Lookup("dir"), Nfs42ComplianceOps.PutRootFh(), Nfs42ComplianceOps.Lookup("file")).ConfigureAwait(false);
                nfs_resop4[] results = Nfs42ComplianceAssert.AllOk(result, 5, "SEQUENCE, PUTROOTFH, LOOKUP dir, PUTROOTFH, LOOKUP file");
                Nfs42ComplianceAssert.Equal(nfs_opnum4.OP_PUTROOTFH, results[1].resop ?? nfs_opnum4.OP_ILLEGAL, "PUTROOTFH arm.");
                Nfs42ComplianceAssert.Equal(nfs_opnum4.OP_LOOKUP, results[4].resop ?? nfs_opnum4.OP_ILLEGAL, "LOOKUP arm.");
            }, cancellationToken);
        }

        private static Task PutFhAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                Nfs42ComplianceAssert.AllOk(await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.DirectoryHandle), Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle)).ConfigureAwait(false), 3, "SEQUENCE, PUTFH dir, PUTFH file");

                COMPOUND4res empty = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(Array.Empty<byte>())).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(empty, 2, nfs_opnum4.OP_PUTFH, nfsstat4.NFS4ERR_BADHANDLE, "RFC 8881 15.1.2.1, zero-length handle");

                byte[] victim = await fixture.Server.GetHandleAsync("victim", token).ConfigureAwait(false);
                File.Delete(Path.Combine(fixture.Server.ExportDirectory, "victim"));
                COMPOUND4res stale = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(victim)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(stale, 2, nfs_opnum4.OP_PUTFH, nfsstat4.NFS4ERR_STALE, "RFC 8881 15.1.2.7, handle of a removed file");
            }, cancellationToken);
        }

        private static Task SaveFhAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(true, async (fixture, token) =>
            {
                COMPOUND4res none = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.SaveFh()).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(none, 2, nfs_opnum4.OP_SAVEFH, nfsstat4.NFS4ERR_NOFILEHANDLE, "RFC 8881 18.28.3, no current filehandle");

                COMPOUND4res copy = await fixture.Client.SendInSessionAsync(
                    token,
                    Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle),
                    Nfs42ComplianceOps.SaveFh(),
                    Nfs42ComplianceOps.PutFh(fixture.TargetHandle),
                    Nfs42ComplianceOps.Copy(0UL, 0UL, 4UL, false, true, Array.Empty<netloc4>())).ConfigureAwait(false);
                Nfs42ComplianceAssert.AllOk(copy, 5, "SEQUENCE, PUTFH file, SAVEFH, PUTFH target, COPY");
                Nfs42ComplianceAssert.Equal("comp456789", File.ReadAllText(fixture.TargetPath), "COPY reads from the saved filehandle and writes to the current one (RFC 7862 15.2.3).");
            }, cancellationToken);
        }

        private static Task LookupErrorsAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceFixture.RunAsync(false, async (fixture, token) =>
            {
                COMPOUND4res missing = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutRootFh(), Nfs42ComplianceOps.Lookup("missing")).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(missing, 3, nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_NOENT, "RFC 8881 18.13.3, missing name");

                COMPOUND4res notDirectory = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutFh(fixture.Context.FileHandle), Nfs42ComplianceOps.Lookup("child")).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(notDirectory, 3, nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_NOTDIR, "RFC 8881 18.13.3, current filehandle is a file");

                COMPOUND4res emptyName = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.PutRootFh(), Nfs42ComplianceOps.Lookup(string.Empty)).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(emptyName, 3, nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_INVAL, "RFC 8881 18.13.3, zero-length name");

                COMPOUND4res noHandle = await fixture.Client.SendInSessionAsync(token, Nfs42ComplianceOps.Lookup("file")).ConfigureAwait(false);
                Nfs42ComplianceAssert.Last(noHandle, 2, nfs_opnum4.OP_LOOKUP, nfsstat4.NFS4ERR_NOFILEHANDLE, "RFC 8881 18.13.3, no current filehandle");
            }, cancellationToken);
        }
    }
}
