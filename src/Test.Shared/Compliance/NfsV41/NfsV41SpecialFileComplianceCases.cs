namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 compliance cases for special files and malformed filehandles (RFC 8881 Sections 18.4, 18.16, 18.22,
    /// 18.32, 15.1.2.1 and 15.1.4.1): CREATE of named pipes and sockets, the type they report, the errors of OPEN,
    /// READ and WRITE on them, CREATE of a device on an unprivileged host, and PUTFH of bytes not in the server's
    /// handle format.
    /// </summary>
    internal static class NfsV41SpecialFileComplianceCases
    {
        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Case("Op.CREATE.SpecialFiles", "RFC 8881 18.4.3: CREATE makes a named pipe and a socket that GETATTR, LOOKUP and READDIR report as NF4FIFO and NF4SOCK; a second CREATE is NFS4ERR_EXIST, OPEN, READ and WRITE of one NFS4ERR_WRONG_TYPE (15.1.2.9), RENAME and REMOVE work on it", new[] { "CREATE", "OPEN", "READ", "WRITE", "RENAME", "REMOVE" }, new[] { "CREATE:NFS4ERR_EXIST", "OPEN:NFS4ERR_WRONG_TYPE", "READ:NFS4ERR_WRONG_TYPE", "WRITE:NFS4ERR_WRONG_TYPE" }, CreateSpecialFilesAsync),
                Case("Op.CREATE.DeviceWithoutPrivilege", "RFC 8881 18.4.3 and 15.1.4.1: a server that may not create devices answers CREATE of NF4CHR and NF4BLK with NFS4ERR_BADTYPE and creates nothing", new[] { "CREATE" }, new[] { "CREATE:NFS4ERR_BADTYPE" }, CreateDeviceWithoutPrivilegeAsync),
                Case("Op.PUTFH.MalformedHandle", "RFC 8881 15.1.2.1 and 18.19.3: PUTFH of bytes that are not in the server's handle format is NFS4ERR_BADHANDLE, not NFS4ERR_STALE", new[] { "PUTFH" }, new[] { "PUTFH:NFS4ERR_BADHANDLE" }, PutFhMalformedHandleAsync),
            };
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, string[] entries, string[] errors, Func<CancellationToken, Task> body)
        {
            return ComplianceCases.Server(ComplianceProtocol.NfsV41, caseId, displayName, entries, body, errors);
        }

        private static async Task CreateSpecialFilesAsync(CancellationToken cancellationToken)
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            await CheckSpecialFileAsync(harness, nfs_ftype4.NF4FIFO, "pipe", cancellationToken).ConfigureAwait(false);
            await CheckSpecialFileAsync(harness, nfs_ftype4.NF4SOCK, "socket", cancellationToken).ConfigureAwait(false);

            // The export path is longer than sun_path on many hosts, so the socket is also made relative to its directory.
            await CheckSpecialFileAsync(harness, nfs_ftype4.NF4SOCK, "socket-" + new string('s', 120), cancellationToken).ConfigureAwait(false);
        }

        private static async Task CheckSpecialFileAsync(NfsV41ComplianceHarness harness, nfs_ftype4 type, string name, CancellationToken cancellationToken)
        {
            uint[] typeAndMode = NfsV41ComplianceHarness.Words(NfsV41ComplianceHarness.TypeAttribute, NfsV41ComplianceHarness.ModeAttribute);
            COMPOUND4res created = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                CreateSpecial(type, name, Nfs41WireOps.ModeAttribute(Convert.ToUInt32("640", 8))),
                Nfs41WireOps.GetAttr(typeAndMode)).ConfigureAwait(false);
            Nfs41WireAssert.Final(created, nfsstat4.NFS4_OK, "CREATE " + type + " " + name);
            Dictionary<uint, ulong> values = NfsV41ComplianceChecks.Decode(created.resarray![3].opgetattr!.resok4!.obj_attributes!);
            Nfs41WireAssert.True(values[NfsV41ComplianceHarness.TypeAttribute] == (ulong)type, "The new object has type " + type + ", got " + values[NfsV41ComplianceHarness.TypeAttribute] + ".");
            Nfs41WireAssert.True((values[NfsV41ComplianceHarness.ModeAttribute] & 0xFFFUL) == Convert.ToUInt64("640", 8), "The createattrs mode 0640 is set.");

            Nfs41WireAssert.Final(
                await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), CreateSpecial(type, name, Nfs41WireOps.EmptyAttributes())).ConfigureAwait(false),
                nfsstat4.NFS4ERR_EXIST,
                "a second CREATE of " + name);

            COMPOUND4res looked = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Lookup(name),
                Nfs41WireOps.GetAttr(NfsV41ComplianceHarness.Words(NfsV41ComplianceHarness.TypeAttribute))).ConfigureAwait(false);
            Nfs41WireAssert.Final(looked, nfsstat4.NFS4_OK, "LOOKUP " + name);
            Nfs41WireAssert.True(
                NfsV41ComplianceChecks.Decode(looked.resarray![3].opgetattr!.resok4!.obj_attributes!)[NfsV41ComplianceHarness.TypeAttribute] == (ulong)type,
                "LOOKUP reports type " + type + ".");

            COMPOUND4res listing = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.ReadDirectory(0UL, new byte[8], 65536U, NfsV41ComplianceHarness.Words(NfsV41ComplianceHarness.TypeAttribute))).ConfigureAwait(false);
            Nfs41WireAssert.Final(listing, nfsstat4.NFS4_OK, "READDIR of the root");
            bool listed = false;
            for (entry4? entry = listing.resarray![2].opreaddir!.resok4!.reply!.entries; entry is not null; entry = entry.nextentry)
            {
                if (NfsV41ComplianceChecks.Name(entry) == name)
                {
                    listed = true;
                    Nfs41WireAssert.True(NfsV41ComplianceChecks.Decode(entry.attrs!)[NfsV41ComplianceHarness.TypeAttribute] == (ulong)type, "READDIR reports type " + type + " for " + name + ".");
                }
            }

            Nfs41WireAssert.True(listed, "READDIR lists " + name + ".");

            Nfs41WireAssert.Final(
                await harness.SendAsync(
                    cancellationToken,
                    Nfs41WireOps.PutRootFh(),
                    Nfs41WireOps.Open(name, Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, harness.NextOwner(), false, createmode4.UNCHECKED4, null)).ConfigureAwait(false),
                nfsstat4.NFS4ERR_WRONG_TYPE,
                "OPEN of " + name);
            Nfs41WireAssert.Final(
                await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup(name), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0UL, 16U)).ConfigureAwait(false),
                nfsstat4.NFS4ERR_WRONG_TYPE,
                "READ of " + name);
            Nfs41WireAssert.Final(
                await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup(name), Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0UL, Encoding.ASCII.GetBytes("x"), stable_how4.FILE_SYNC4)).ConfigureAwait(false),
                nfsstat4.NFS4ERR_WRONG_TYPE,
                "WRITE of " + name);

            string renamed = name + "-renamed";
            Nfs41WireAssert.Final(
                await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.Rename(name, renamed)).ConfigureAwait(false),
                nfsstat4.NFS4_OK,
                "RENAME " + name);

            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove(renamed)).ConfigureAwait(false), nfsstat4.NFS4_OK, "REMOVE " + renamed);
            Nfs41WireAssert.True(!File.Exists(harness.Server.ExportPath(renamed)), renamed + " is gone after REMOVE.");
        }

        private static async Task CreateDeviceWithoutPrivilegeAsync(CancellationToken cancellationToken)
        {
            if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess)
            {
                return;
            }

            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            foreach (nfs_ftype4 type in new[] { nfs_ftype4.NF4CHR, nfs_ftype4.NF4BLK })
            {
                Nfs41WireAssert.Final(
                    await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), CreateSpecial(type, "device", Nfs41WireOps.EmptyAttributes())).ConfigureAwait(false),
                    nfsstat4.NFS4ERR_BADTYPE,
                    "CREATE " + type + " without privilege");
                Nfs41WireAssert.True(!File.Exists(harness.Server.ExportPath("device")), "The refused CREATE made nothing.");
            }
        }

        private static async Task PutFhMalformedHandleAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(
                await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(new byte[] { 0x61, 0x62, 0x63 })).ConfigureAwait(false),
                nfsstat4.NFS4ERR_BADHANDLE,
                "PUTFH of the 3-byte handle 'abc'");
        }

        private static nfs_argop4 CreateSpecial(nfs_ftype4 type, string name, fattr4 attributes)
        {
            createtype4 objectType = new createtype4 { type = type };
            if (type == nfs_ftype4.NF4CHR || type == nfs_ftype4.NF4BLK)
            {
                objectType.devdata = new specdata4 { specdata1 = 1U, specdata2 = 3U };
            }

            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_CREATE,
                opcreate = new CREATE4args
                {
                    objtype = objectType,
                    objname = Nfs41WireOps.Component(name),
                    createattrs = attributes,
                },
            };
        }
    }
}
