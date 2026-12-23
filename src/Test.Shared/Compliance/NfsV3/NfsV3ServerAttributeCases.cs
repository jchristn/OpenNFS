namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using Touchstone.Core;

    /// <summary>
    /// NFSv3 server compliance cases for NULL, GETATTR, SETATTR, ACCESS, FSSTAT, FSINFO and PATHCONF (RFC 1813 3.3.0 to
    /// 3.3.4 and 3.3.18 to 3.3.20), over TCP against an in-process server.
    /// </summary>
    internal static class NfsV3ServerAttributeCases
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
                ComplianceCases.Server(Protocol, "NullReturnsEmptySuccess", "RFC 1813 3.3.0: NULL returns an accepted SUCCESS reply with no result", new[] { "NULL" }, NullAsync),
                ComplianceCases.Server(Protocol, "GetAttrReturnsCompleteAttributes", "RFC 1813 3.3.1: GETATTR returns every fattr3 field with the object's type, size and link count", new[] { "GETATTR" }, GetAttrAsync),
                ComplianceCases.Server(Protocol, "SetAttrChangesModeAndSizeWithWcc", "RFC 1813 3.3.2: SETATTR sets mode and size and returns obj_wcc with before and after attributes", new[] { "SETATTR" }, SetAttrAsync, skipReason: V3Platform.ModeBitsSkipReason),
                ComplianceCases.Server(Protocol, "SetAttrGuardMismatchIsNotSync", "RFC 1813 3.3.2: a sattrguard3 ctime that does not match is NFS3ERR_NOT_SYNC and changes nothing", new[] { "SETATTR" }, SetAttrGuardAsync, new[] { "SETATTR:NFS3ERR_NOT_SYNC" }),
                ComplianceCases.Server(Protocol, "SetAttrOnReadOnlyExportIsRofs", "RFC 1813 3.3.2: SETATTR on a read-only export is NFS3ERR_ROFS", new[] { "SETATTR" }, SetAttrReadOnlyAsync, new[] { "SETATTR:NFS3ERR_ROFS" }),
                ComplianceCases.Server(Protocol, "SetAttrSizeOfDirectoryIsInval", "RFC 1813 3.3.2: setting the size of a directory is refused with NFS3ERR_INVAL (or NFS3ERR_ISDIR)", new[] { "SETATTR" }, SetAttrDirectorySizeAsync, new[] { "SETATTR:NFS3ERR_INVAL" }),
                ComplianceCases.Server(Protocol, "AccessGrantsSubsetOfRequestedBits", "RFC 1813 3.3.4: ACCESS returns a subset of the requested bits with post-op attributes, and no MODIFY on a read-only export", new[] { "ACCESS" }, AccessAsync),
                ComplianceCases.Server(Protocol, "FsStatReportsConsistentCounts", "RFC 1813 3.3.18: FSSTAT returns attributes and tbytes >= fbytes >= abytes, tfiles >= ffiles >= afiles", new[] { "FSSTAT" }, FsStatAsync),
                ComplianceCases.Server(Protocol, "FsInfoReportsTransferSizes", "RFC 1813 3.3.19: FSINFO returns rtmax >= rtpref, wtmax >= wtpref, dtpref, maxfilesize, time_delta and FSF3 properties", new[] { "FSINFO" }, FsInfoAsync),
                ComplianceCases.Server(Protocol, "PathConfReportsPosixLimits", "RFC 1813 3.3.20: PATHCONF returns attributes, linkmax, name_max and the POSIX flags", new[] { "PATHCONF" }, PathConfAsync),
            };
        }

        private static Task NullAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    RpcMessageEnvelope reply = await nfs.CallAsync(V3Nfs.Null, System.Array.Empty<byte>(), ct).ConfigureAwait(false);
                    V3ComplianceRpc.ExpectAccepted(reply, accept_stat.SUCCESS, "NULL");
                    V3Expect.True(reply.ProcedurePayload.Length == 0, "NULL returns void (RFC 1813 3.3.0), got " + reply.ProcedurePayload.Length + " bytes.");
                },
                cancellationToken);
        }

        private static Task GetAttrAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    GETATTR3res rootAttributes = await V3Nfs.GetAttrAsync(nfs, root, ct).ConfigureAwait(false);
                    V3Expect.Status(rootAttributes.status, nfsstat3.NFS3_OK, "GETATTR of the export root");
                    V3Expect.Attributes(rootAttributes.resok?.obj_attributes, ftype3.NF3DIR, "GETATTR of the export root");

                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "g.txt", ct).ConfigureAwait(false);
                    WRITE3res write = await V3Nfs.WriteAsync(nfs, file, 0, new byte[] { 1, 2, 3, 4, 5 }, stable_how.FILE_SYNC, ct).ConfigureAwait(false);
                    V3Expect.Status(write.status, nfsstat3.NFS3_OK, "WRITE");
                    GETATTR3res fileAttributes = await V3Nfs.GetAttrAsync(nfs, file, ct).ConfigureAwait(false);
                    V3Expect.Status(fileAttributes.status, nfsstat3.NFS3_OK, "GETATTR of a file");
                    fattr3 attributes = fileAttributes.resok!.obj_attributes!;
                    V3Expect.Attributes(attributes, ftype3.NF3REG, "GETATTR of a file");
                    V3Expect.True(attributes.size!.Value!.Value == 5, "GETATTR size must be 5 after a 5-byte write, got " + attributes.size.Value.Value + ".");
                    V3Expect.True(attributes.nlink!.Value >= 1, "GETATTR nlink of a file must be at least 1.");
                    V3Expect.True(attributes.fileid!.Value!.Value != rootAttributes.resok!.obj_attributes!.fileid!.Value!.Value, "Distinct objects need distinct fileids (RFC 1813 2.5).");
                    V3Expect.True(attributes.fsid!.Value == rootAttributes.resok.obj_attributes.fsid!.Value, "Objects of one export report one fsid.");
                },
                cancellationToken);
        }

        private static Task SetAttrAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "s.txt", ct).ConfigureAwait(false);
                    _ = await V3Nfs.WriteAsync(nfs, file, 0, new byte[100], stable_how.FILE_SYNC, ct).ConfigureAwait(false);

                    SETATTR3res mode = await V3Nfs.SetAttrAsync(nfs, file, V3Xdr.Sattr(0x180), null, ct).ConfigureAwait(false);
                    V3Expect.Status(mode.status, nfsstat3.NFS3_OK, "SETATTR mode 0600");
                    V3Expect.Wcc(mode.resok?.obj_wcc, ftype3.NF3REG, "SETATTR mode");
                    V3Expect.True((mode.resok!.obj_wcc!.after!.attributes!.mode!.Value!.Value & 0x1FF) == 0x180, "SETATTR: the after attributes must carry mode 0600.");

                    SETATTR3res size = await V3Nfs.SetAttrAsync(nfs, file, V3Xdr.SattrSize(10), null, ct).ConfigureAwait(false);
                    V3Expect.Status(size.status, nfsstat3.NFS3_OK, "SETATTR size 10");
                    V3Expect.Wcc(size.resok?.obj_wcc, ftype3.NF3REG, "SETATTR size");
                    V3Expect.True(size.resok!.obj_wcc!.before!.attributes!.size!.Value!.Value == 100, "SETATTR: wcc before size must be the old size 100.");
                    V3Expect.True(size.resok.obj_wcc.after!.attributes!.size!.Value!.Value == 10, "SETATTR: wcc after size must be 10.");

                    GETATTR3res current = await V3Nfs.GetAttrAsync(nfs, file, ct).ConfigureAwait(false);
                    SETATTR3res guarded = await V3Nfs.SetAttrAsync(nfs, file, V3Xdr.Sattr(0x1A4), current.resok!.obj_attributes!.ctime, ct).ConfigureAwait(false);
                    V3Expect.Status(guarded.status, nfsstat3.NFS3_OK, "SETATTR with a matching ctime guard");
                },
                cancellationToken);
        }

        private static Task SetAttrGuardAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] file = await V3Nfs.CreateFileAsync(nfs, root, "guard.txt", ct).ConfigureAwait(false);
                    SETATTR3res result = await V3Nfs.SetAttrAsync(nfs, file, V3Xdr.Sattr(0x100), V3Xdr.Time(1, 1), ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_NOT_SYNC, "SETATTR with a stale ctime guard");
                    GETATTR3res after = await V3Nfs.GetAttrAsync(nfs, file, ct).ConfigureAwait(false);
                    V3Expect.True((after.resok!.obj_attributes!.mode!.Value!.Value & 0x1FF) != 0x100, "SETATTR NFS3ERR_NOT_SYNC must not change the mode.");
                },
                cancellationToken);
        }

        private static Task SetAttrReadOnlyAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] readOnlyRoot = await server.MountAsync(V3ComplianceServer.ReadOnlyExportPath, ct).ConfigureAwait(false);
                    byte[] file = await V3Nfs.LookupHandleAsync(nfs, readOnlyRoot, "ro.txt", ct).ConfigureAwait(false);
                    SETATTR3res result = await V3Nfs.SetAttrAsync(nfs, file, V3Xdr.Sattr(0x180), null, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3ERR_ROFS, "SETATTR on a read-only export");
                },
                cancellationToken);
        }

        private static Task SetAttrDirectorySizeAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    byte[] directory = await V3Nfs.MakeDirectoryAsync(nfs, root, "sized", ct).ConfigureAwait(false);
                    SETATTR3res result = await V3Nfs.SetAttrAsync(nfs, directory, V3Xdr.SattrSize(0), null, ct).ConfigureAwait(false);
                    V3Expect.True(result.status == nfsstat3.NFS3ERR_INVAL || result.status == nfsstat3.NFS3ERR_ISDIR, "SETATTR of the size of a directory must be refused with NFS3ERR_INVAL (or NFS3ERR_ISDIR as Linux knfsd answers), got " + result.status + ".");
                },
                cancellationToken);
        }

        private static Task AccessAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    uint all = (uint)(Nfs3Constants.ACCESS3_READ | Nfs3Constants.ACCESS3_LOOKUP | Nfs3Constants.ACCESS3_MODIFY
                        | Nfs3Constants.ACCESS3_EXTEND | Nfs3Constants.ACCESS3_DELETE | Nfs3Constants.ACCESS3_EXECUTE);
                    ACCESS3res directory = await V3Nfs.AccessAsync(nfs, root, all, ct).ConfigureAwait(false);
                    V3Expect.Status(directory.status, nfsstat3.NFS3_OK, "ACCESS of the export root");
                    V3Expect.PostOp(directory.resok?.obj_attributes, ftype3.NF3DIR, "ACCESS");
                    uint granted = directory.resok!.access!.Value;
                    V3Expect.True((granted & ~all) == 0, "ACCESS must return a subset of the requested bits (RFC 1813 3.3.4).");
                    V3Expect.True((granted & (uint)Nfs3Constants.ACCESS3_LOOKUP) != 0, "ACCESS: uid 0 may look up in the export root.");

                    ACCESS3res readOnly = await V3Nfs.AccessAsync(nfs, root, (uint)Nfs3Constants.ACCESS3_READ, ct).ConfigureAwait(false);
                    V3Expect.True((readOnly.resok!.access!.Value & ~(uint)Nfs3Constants.ACCESS3_READ) == 0, "ACCESS with only READ requested must not grant other bits.");

                    byte[] readOnlyRoot = await server.MountAsync(V3ComplianceServer.ReadOnlyExportPath, ct).ConfigureAwait(false);
                    byte[] file = await V3Nfs.LookupHandleAsync(nfs, readOnlyRoot, "ro.txt", ct).ConfigureAwait(false);
                    ACCESS3res readOnlyFile = await V3Nfs.AccessAsync(nfs, file, all, ct).ConfigureAwait(false);
                    V3Expect.Status(readOnlyFile.status, nfsstat3.NFS3_OK, "ACCESS on a read-only export");
                    V3Expect.True((readOnlyFile.resok!.access!.Value & (uint)(Nfs3Constants.ACCESS3_MODIFY | Nfs3Constants.ACCESS3_EXTEND)) == 0, "ACCESS must not grant MODIFY or EXTEND on a read-only export.");
                },
                cancellationToken);
        }

        private static Task FsStatAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    FSSTAT3res result = await V3Nfs.FsStatAsync(nfs, root, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "FSSTAT");
                    FSSTAT3resok ok = result.resok!;
                    V3Expect.PostOp(ok.obj_attributes, ftype3.NF3DIR, "FSSTAT");
                    V3Expect.True(ok.tbytes!.Value!.Value >= ok.fbytes!.Value!.Value && ok.fbytes.Value.Value >= ok.abytes!.Value!.Value, "FSSTAT: tbytes >= fbytes >= abytes.");
                    V3Expect.True(ok.tfiles!.Value!.Value >= ok.ffiles!.Value!.Value && ok.ffiles.Value.Value >= ok.afiles!.Value!.Value, "FSSTAT: tfiles >= ffiles >= afiles.");
                    V3Expect.True(ok.invarsec is not null, "FSSTAT: invarsec must be present.");
                },
                cancellationToken);
        }

        private static Task FsInfoAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    FSINFO3res result = await V3Nfs.FsInfoAsync(nfs, root, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "FSINFO");
                    FSINFO3resok ok = result.resok!;
                    V3Expect.PostOp(ok.obj_attributes, ftype3.NF3DIR, "FSINFO");
                    V3Expect.True(ok.rtmax!.Value > 0 && ok.rtpref!.Value > 0 && ok.rtmax.Value >= ok.rtpref.Value, "FSINFO: rtmax >= rtpref > 0.");
                    V3Expect.True(ok.wtmax!.Value > 0 && ok.wtpref!.Value > 0 && ok.wtmax.Value >= ok.wtpref.Value, "FSINFO: wtmax >= wtpref > 0.");
                    V3Expect.True(ok.rtmult is not null && ok.wtmult is not null, "FSINFO: rtmult and wtmult must be present.");
                    V3Expect.True(ok.dtpref!.Value > 0, "FSINFO: dtpref > 0.");
                    V3Expect.True(ok.maxfilesize!.Value!.Value > 0, "FSINFO: maxfilesize > 0.");
                    V3Expect.True(ok.time_delta?.seconds is not null && ok.time_delta.nseconds!.Value < 1000000000U, "FSINFO: time_delta must be a valid nfstime3.");
                    uint known = (uint)(Nfs3Constants.FSF3_LINK | Nfs3Constants.FSF3_SYMLINK | Nfs3Constants.FSF3_HOMOGENEOUS | Nfs3Constants.FSF3_CANSETTIME);
                    V3Expect.True((ok.properties!.Value & ~known) == 0, "FSINFO: properties carries only the FSF3 bits of RFC 1813 3.3.19.");
                },
                cancellationToken);
        }

        private static Task PathConfAsync(CancellationToken cancellationToken)
        {
            return V3Scenario.RunAsync(
                async (server, nfs, root, ct) =>
                {
                    PATHCONF3res result = await V3Nfs.PathConfAsync(nfs, root, ct).ConfigureAwait(false);
                    V3Expect.Status(result.status, nfsstat3.NFS3_OK, "PATHCONF");
                    PATHCONF3resok ok = result.resok!;
                    V3Expect.PostOp(ok.obj_attributes, ftype3.NF3DIR, "PATHCONF");
                    V3Expect.True(ok.linkmax!.Value >= 1, "PATHCONF: linkmax >= 1.");
                    V3Expect.True(ok.name_max!.Value >= 1, "PATHCONF: name_max >= 1.");
                },
                cancellationToken);
        }
    }
}
