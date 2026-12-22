namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 attribute requests the pynfs nfs4.0 suite checks strictly: write-only attributes in GETATTR and READDIR,
    /// the READDIR maxcount of an empty directory and the ACCESS bits that have meaning per object type (RFC 7530 5.5,
    /// 16.1.4, 16.7.4 and 16.24.4).
    /// </summary>
    internal static class Nfs40AttributeStrictComplianceCases
    {
        private const int Size = 4;

        private const int TimeAccessSet = 48;

        private const int TimeModifySet = 54;

        private const uint AccessLookup = 0x02U;

        private const uint AccessDelete = 0x10U;

        private const uint AccessAll = 0x3FU;

        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Server("GetAttrWriteOnlyIsInval", "RFC 7530 5.5 and 16.7.4: GETATTR of the write-only time_access_set or time_modify_set is NFS4ERR_INVAL", Names("GETATTR"), Names("GETATTR:NFS4ERR_INVAL"), GetAttrWriteOnlyAsync),
                Server("ReadDirWriteOnlyAndEmptyMaxcount", "RFC 7530 16.24.4: READDIR of a write-only attribute is NFS4ERR_INVAL; maxcount counts READDIR4resok only, so 16 bytes list an empty directory and 15 are NFS4ERR_TOOSMALL", Names("READDIR"), Names("READDIR:NFS4ERR_INVAL", "READDIR:NFS4ERR_TOOSMALL"), ReadDirWriteOnlyAndMaxcountAsync),
                Server("AccessBitsPerType", "RFC 7530 16.1.4: supported is a subset of the request, and LOOKUP and DELETE are not supported for a regular file", Names("ACCESS"), Names(), AccessBitsPerTypeAsync),
            };
        }

        private static async Task GetAttrWriteOnlyAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.GetAttr(Size, TimeAccessSet)).ConfigureAwait(false), nfs_opnum4.OP_GETATTR, nfsstat4.NFS4ERR_INVAL, "GETATTR of time_access_set");
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.GetAttr(Size, TimeModifySet)).ConfigureAwait(false), nfs_opnum4.OP_GETATTR, nfsstat4.NFS4ERR_INVAL, "GETATTR of time_modify_set");
        }

        private static async Task ReadDirWriteOnlyAndMaxcountAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(server.HostPath("empty"));
            Nfs40Check.Fails(await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.ReadDir(0UL, new byte[8], 4096U, 8192U, TimeAccessSet)).ConfigureAwait(false), nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_INVAL, "READDIR of time_access_set");
            Nfs40Check.Fails(await client.SendAtAsync("empty", cancellationToken, Nfs40Ops.ReadDir(0UL, new byte[8], 15U, 15U)).ConfigureAwait(false), nfs_opnum4.OP_READDIR, nfsstat4.NFS4ERR_TOOSMALL, "READDIR of an empty directory with maxcount 15");
            COMPOUND4res fits = await client.SendAtAsync("empty", cancellationToken, Nfs40Ops.ReadDir(0UL, new byte[8], 16U, 16U)).ConfigureAwait(false);
            Nfs40Check.Ok(fits, "READDIR of an empty directory with maxcount 16");
            READDIR4resok listing = Nfs40Check.Last(fits).opreaddir!.resok4!;
            Nfs40Check.That(listing.reply!.entries is null && listing.reply.eof, "The empty directory lists no entries and eof.");
        }

        private static async Task AccessBitsPerTypeAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res none = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Access(0U)).ConfigureAwait(false);
            Nfs40Check.Ok(none, "ACCESS with an empty request");
            Nfs40Check.That(Nfs40Check.Last(none).opaccess!.resok4!.supported == 0U, "An empty request supports nothing.");

            COMPOUND4res file = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Access(AccessAll)).ConfigureAwait(false);
            Nfs40Check.Ok(file, "ACCESS of every right on a file");
            Nfs40Check.That((Nfs40Check.Last(file).opaccess!.resok4!.supported & (AccessLookup | AccessDelete)) == 0U, "LOOKUP and DELETE have no meaning for a regular file.");

            COMPOUND4res directory = await client.SendAtAsync("sub", cancellationToken, Nfs40Ops.Access(AccessAll)).ConfigureAwait(false);
            Nfs40Check.Ok(directory, "ACCESS of every right on a directory");
            Nfs40Check.That((Nfs40Check.Last(directory).opaccess!.resok4!.supported & (AccessLookup | AccessDelete)) == (AccessLookup | AccessDelete), "LOOKUP and DELETE are supported for a directory.");
        }
    }
}
