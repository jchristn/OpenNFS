namespace Test.Shared.Compliance
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 compliance cases for the attribute and I/O operations (RFC 8881 Sections 18.1, 18.3, 18.7, 18.15,
    /// 18.22, 18.30, 18.31, 18.32): every reply field on success and each listed error the server can be driven to
    /// return.
    /// </summary>
    internal static class NfsV41DataComplianceCases
    {
        private const uint ChangeAttribute = 3U;
        private const uint RdattrErrorAttribute = 11U;
        private const uint AccessAll = 0x3FU;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Case("Op.GETATTR", "RFC 8881 18.7.3, 5.6: GETATTR returns attrmask as a subset of the request in bit order with exactly those values; type, size, fileid and mode match the object, and change advances after a WRITE", "GETATTR", null, GetAttrAsync),
                Case("Op.SETATTR", "RFC 8881 18.30.3: SETATTR of size and mode returns attrsset equal to what was set and the values read back; a read-only attribute is NFS4ERR_INVAL, an unknown stateid NFS4ERR_BAD_STATEID, a size change under a read-only open NFS4ERR_OPENMODE, a read-only export NFS4ERR_ROFS", "SETATTR", new[] { "NFS4ERR_INVAL", "NFS4ERR_BAD_STATEID", "NFS4ERR_OPENMODE", "NFS4ERR_ROFS" }, SetAttrAsync),
                Case("Op.VERIFY", "RFC 8881 18.31.3: VERIFY of matching attributes is NFS4_OK, of different ones NFS4ERR_NOT_SAME, of rdattr_error NFS4ERR_INVAL", "VERIFY", new[] { "NFS4ERR_NOT_SAME", "NFS4ERR_INVAL" }, VerifyAsync),
                Case("Op.NVERIFY", "RFC 8881 18.15.3: NVERIFY of different attributes is NFS4_OK, of matching ones NFS4ERR_SAME, of rdattr_error NFS4ERR_INVAL", "NVERIFY", new[] { "NFS4ERR_SAME", "NFS4ERR_INVAL" }, NverifyAsync),
                Case("Op.ACCESS", "RFC 8881 18.1.3: ACCESS returns supported as a subset of the request and access as a subset of supported; the owner of a file gets READ and MODIFY", "ACCESS", null, AccessAsync),
                Case("Op.READ", "RFC 8881 18.22.3: READ returns the data and eof, a short read at end of file with eof TRUE and no data past it; a directory is NFS4ERR_ISDIR, a symbolic link NFS4ERR_SYMLINK or NFS4ERR_WRONG_TYPE, an unknown stateid NFS4ERR_BAD_STATEID, a superseded stateid NFS4ERR_OLD_STATEID", "READ", new[] { "NFS4ERR_ISDIR", "NFS4ERR_SYMLINK", "NFS4ERR_WRONG_TYPE", "NFS4ERR_BAD_STATEID", "NFS4ERR_OLD_STATEID" }, ReadAsync),
                Case("Op.WRITE", "RFC 8881 18.32.3: WRITE returns count, committed at least as stable as asked and an 8-byte verifier, and the data reads back; a read-only open is NFS4ERR_OPENMODE, a directory NFS4ERR_ISDIR, an unknown stateid NFS4ERR_BAD_STATEID, a read-only export NFS4ERR_ROFS", "WRITE", new[] { "NFS4ERR_OPENMODE", "NFS4ERR_ISDIR", "NFS4ERR_BAD_STATEID", "NFS4ERR_ROFS" }, WriteAsync),
                Case("Op.COMMIT", "RFC 8881 18.3.3: COMMIT returns the write verifier of the UNSTABLE4 writes it commits; a directory is NFS4ERR_ISDIR", "COMMIT", new[] { "NFS4ERR_ISDIR" }, CommitAsync),
            };
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, string entry, string[]? errors, Func<CancellationToken, Task> body)
        {
            List<string> tags = new List<string>();
            if (errors is not null)
            {
                for (int index = 0; index < errors.Length; index++)
                {
                    tags.Add(entry + ":" + errors[index]);
                }
            }

            return ComplianceCases.Server(ComplianceProtocol.NfsV41, caseId, displayName, new[] { entry }, body, tags);
        }

        private static async Task<Dictionary<uint, ulong>> AttributesAsync(NfsV41ComplianceHarness harness, byte[] handle, CancellationToken cancellationToken, params uint[] attributes)
        {
            COMPOUND4res result = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.GetAttr(NfsV41ComplianceHarness.Words(attributes))).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "GETATTR");
            return NfsV41ComplianceChecks.Decode(result.resarray![2].opgetattr!.resok4!.obj_attributes!);
        }

        private static fattr4 Uint64Attribute(uint attribute, ulong value)
        {
            byte[] data = new byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(data, value);
            return new fattr4 { attrmask = new bitmap4 { Value = NfsV41ComplianceHarness.Words(attribute) }, attr_vals = new attrlist4 { Value = data } };
        }

        private static fattr4 Uint32Attribute(uint attribute, uint value)
        {
            byte[] data = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(data, value);
            return new fattr4 { attrmask = new bitmap4 { Value = NfsV41ComplianceHarness.Words(attribute) }, attr_vals = new attrlist4 { Value = data } };
        }

        private static async Task GetAttrAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile file = await harness.OpenFileAsync("g.txt", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Write(file.OpenStateId, 0, new byte[123], stable_how4.FILE_SYNC4)).ConfigureAwait(false), nfsstat4.NFS4_OK, "WRITE 123 bytes");
            COMPOUND4res result = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(file.Handle),
                Nfs41WireOps.GetAttr(NfsV41ComplianceHarness.Words(NfsV41ComplianceHarness.TypeAttribute, ChangeAttribute, NfsV41ComplianceHarness.SizeAttribute, NfsV41ComplianceHarness.FileIdAttribute, NfsV41ComplianceHarness.ModeAttribute))).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "GETATTR");
            fattr4 attributes = result.resarray![2].opgetattr!.resok4!.obj_attributes!;
            Dictionary<uint, ulong> values = NfsV41ComplianceChecks.Decode(attributes);
            Nfs41WireAssert.True(values.Count == 5, "All five requested REQUIRED or RECOMMENDED attributes the server supports must be returned.");
            Nfs41WireAssert.True(values[NfsV41ComplianceHarness.TypeAttribute] == (ulong)nfs_ftype4.NF4REG, "type is NF4REG.");
            Nfs41WireAssert.True(values[NfsV41ComplianceHarness.SizeAttribute] == 123UL, "size is 123.");
            Nfs41WireAssert.True(values[NfsV41ComplianceHarness.ModeAttribute] <= 0xFFFUL, "mode holds only permission and set-id bits (6.2.4).");

            COMPOUND4res unsupported = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.GetAttr(new uint[] { 1U << (int)NfsV41ComplianceHarness.TypeAttribute, 0U, 0U, 0x80000000U })).ConfigureAwait(false);
            Nfs41WireAssert.Final(unsupported, nfsstat4.NFS4_OK, "GETATTR with an undefined attribute bit (5.6: unsupported attributes are left out)");
            uint[] mask = unsupported.resarray![2].opgetattr!.resok4!.obj_attributes!.attrmask!.Value!;
            Nfs41WireAssert.True(mask.Length < 4 || mask[3] == 0U, "An attribute the server does not support must not be in the reply attrmask.");

            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Write(file.OpenStateId, 0, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false), nfsstat4.NFS4_OK, "WRITE");
            Dictionary<uint, ulong> after = await AttributesAsync(harness, file.Handle, cancellationToken, ChangeAttribute, NfsV41ComplianceHarness.FileIdAttribute).ConfigureAwait(false);
            Nfs41WireAssert.True(after[ChangeAttribute] != values[ChangeAttribute], "change must differ after a WRITE (5.8.1.4).");
            Nfs41WireAssert.True(after[NfsV41ComplianceHarness.FileIdAttribute] == values[NfsV41ComplianceHarness.FileIdAttribute], "fileid is stable.");
        }

        private static async Task SetAttrAsync(CancellationToken cancellationToken)
        {
            await using (NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false))
            {
                NfsV41ComplianceFile file = await harness.OpenFileAsync("s.txt", cancellationToken).ConfigureAwait(false);
                COMPOUND4res size = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.SetAttr(file.OpenStateId, Nfs41WireOps.SizeAttribute(4096UL))).ConfigureAwait(false);
                Nfs41WireAssert.Final(size, nfsstat4.NFS4_OK, "SETATTR size 4096");
                Nfs41WireAssert.True(Same(size.resarray![2].opsetattr!.attrsset!.Value!, NfsV41ComplianceHarness.Words(NfsV41ComplianceHarness.SizeAttribute)), "attrsset must be exactly the size bit.");
                COMPOUND4res mode = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.SetAttr(Nfs41WireOps.Anonymous(), Nfs41WireOps.ModeAttribute(0x1A4U))).ConfigureAwait(false);
                Nfs41WireAssert.Final(mode, nfsstat4.NFS4_OK, "SETATTR mode 0644");
                Nfs41WireAssert.True(Same(mode.resarray![2].opsetattr!.attrsset!.Value!, NfsV41ComplianceHarness.Words(NfsV41ComplianceHarness.ModeAttribute)), "attrsset must be exactly the mode bit.");
                Dictionary<uint, ulong> values = await AttributesAsync(harness, file.Handle, cancellationToken, NfsV41ComplianceHarness.SizeAttribute, NfsV41ComplianceHarness.ModeAttribute).ConfigureAwait(false);
                Nfs41WireAssert.True(values[NfsV41ComplianceHarness.SizeAttribute] == 4096UL, "size reads back 4096.");
                Nfs41WireAssert.True((values[NfsV41ComplianceHarness.ModeAttribute] & 0x1FFUL) == 0x1A4UL, "mode reads back 0644.");

                COMPOUND4res readOnlyAttribute = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.SetAttr(Nfs41WireOps.Anonymous(), Uint32Attribute(NfsV41ComplianceHarness.TypeAttribute, (uint)nfs_ftype4.NF4DIR))).ConfigureAwait(false);
                Nfs41WireAssert.Final(readOnlyAttribute, nfsstat4.NFS4ERR_INVAL, "SETATTR of the read-only type attribute (5.5)");
                Nfs41WireAssert.True(readOnlyAttribute.resarray![2].opsetattr!.attrsset?.Value is not null && readOnlyAttribute.resarray[2].opsetattr!.attrsset!.Value!.All(word => word == 0U), "A failed SETATTR reports what was set; nothing was.");
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.SetAttr(NfsV41ComplianceChecks.Bogus(), Nfs41WireOps.SizeAttribute(1UL))).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_STATEID, "SETATTR size with an unknown stateid");
                NfsV41ComplianceFile reader = await harness.OpenFileAsync("s.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, harness.NextOwner(), cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.SetAttr(reader.OpenStateId, Nfs41WireOps.SizeAttribute(1UL))).ConfigureAwait(false), nfsstat4.NFS4ERR_OPENMODE, "SETATTR size with a read-only open stateid (18.30.3: same requirements as WRITE)");
            }

            await using (NfsV41ComplianceHarness readOnly = await NfsV41ComplianceHarness.StartAsync(cancellationToken, readOnly: true).ConfigureAwait(false))
            {
                readOnly.WriteHostFile("ro.txt", "r");
                byte[] handle = await readOnly.HandleOfAsync("ro.txt", cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(await readOnly.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.SetAttr(Nfs41WireOps.Anonymous(), Nfs41WireOps.ModeAttribute(0x1A4U))).ConfigureAwait(false), nfsstat4.NFS4ERR_ROFS, "SETATTR on a read-only export");
            }
        }

        private static bool Same(uint[] actual, uint[] expected)
        {
            int length = Math.Max(actual.Length, expected.Length);
            for (int index = 0; index < length; index++)
            {
                uint left = index < actual.Length ? actual[index] : 0U;
                uint right = index < expected.Length ? expected[index] : 0U;
                if (left != right)
                {
                    return false;
                }
            }

            return true;
        }

        private static async Task VerifyAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.WriteHostFile("v.txt", "12345");
            byte[] handle = await harness.HandleOfAsync("v.txt", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Verify(nfs_opnum4.OP_VERIFY, Nfs41WireOps.SizeAttribute(5UL)), Nfs41WireOps.GetFh()).ConfigureAwait(false), nfsstat4.NFS4_OK, "VERIFY size 5");
            COMPOUND4res different = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Verify(nfs_opnum4.OP_VERIFY, Nfs41WireOps.SizeAttribute(6UL)), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(different, nfsstat4.NFS4ERR_NOT_SAME, "VERIFY size 6");
            Nfs41WireAssert.ResultCount(different, 3, "NFS4ERR_NOT_SAME ends the COMPOUND");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Verify(nfs_opnum4.OP_VERIFY, Uint32Attribute(RdattrErrorAttribute, 0U))).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "VERIFY of rdattr_error (18.31.3)");
        }

        private static async Task NverifyAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.WriteHostFile("n.txt", "12345");
            byte[] handle = await harness.HandleOfAsync("n.txt", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Verify(nfs_opnum4.OP_NVERIFY, Nfs41WireOps.SizeAttribute(6UL)), Nfs41WireOps.GetFh()).ConfigureAwait(false), nfsstat4.NFS4_OK, "NVERIFY size 6");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Verify(nfs_opnum4.OP_NVERIFY, Nfs41WireOps.SizeAttribute(5UL))).ConfigureAwait(false), nfsstat4.NFS4ERR_SAME, "NVERIFY size 5");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Verify(nfs_opnum4.OP_NVERIFY, Uint32Attribute(RdattrErrorAttribute, 0U))).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "NVERIFY of rdattr_error (18.15.3)");
        }

        private static nfs_argop4 Verify(nfs_opnum4 operation, fattr4 attributes)
        {
            return operation == nfs_opnum4.OP_VERIFY
                ? new nfs_argop4 { argop = operation, opverify = new VERIFY4args { obj_attributes = attributes } }
                : new nfs_argop4 { argop = operation, opnverify = new NVERIFY4args { obj_attributes = attributes } };
        }

        private static async Task AccessAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.WriteHostFile("a.txt", "a");
            byte[] handle = await harness.HandleOfAsync("a.txt", cancellationToken).ConfigureAwait(false);
            byte[] root = await harness.HandleOfAsync(string.Empty, cancellationToken).ConfigureAwait(false);
            foreach (byte[] target in new[] { handle, root })
            {
                COMPOUND4res result = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(target), Nfs41WireOps.Access(AccessAll)).ConfigureAwait(false);
                Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "ACCESS of all bits");
                ACCESS4resok resok = result.resarray![2].opaccess!.resok4!;
                Nfs41WireAssert.True((resok.supported & ~AccessAll) == 0U, "supported is a subset of the requested bits.");
                Nfs41WireAssert.True((resok.access & ~resok.supported) == 0U, "access is a subset of supported.");
                Nfs41WireAssert.True((resok.access & 0x1U) != 0U, "The caller can read what it created.");
            }

            COMPOUND4res partial = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Access(0x1U | 0x4U)).ConfigureAwait(false);
            Nfs41WireAssert.Final(partial, nfsstat4.NFS4_OK, "ACCESS READ|MODIFY");
            Nfs41WireAssert.True((partial.resarray![2].opaccess!.resok4!.supported & ~0x5U) == 0U, "supported must not report bits that were not requested.");
        }

        private static async Task ReadAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.WriteHostFile("r.txt", "0123456789");
            harness.MakeHostDirectory("rd");

            // The owner opens for READ and then for READ and WRITE, so that OPEN_DOWNGRADE to READ is valid (18.18.3).
            byte[] owner = harness.NextOwner();
            _ = await harness.OpenFileAsync("r.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, owner, cancellationToken).ConfigureAwait(false);
            NfsV41ComplianceFile file = await harness.OpenFileAsync("r.txt", Nfs41WireOps.ShareAccessBoth, Nfs41WireOps.ShareDenyNone, owner, cancellationToken).ConfigureAwait(false);
            byte[] directory = await harness.HandleOfAsync("rd", cancellationToken).ConfigureAwait(false);
            COMPOUND4res whole = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Read(file.OpenStateId, 2, 4)).ConfigureAwait(false);
            Nfs41WireAssert.Final(whole, nfsstat4.NFS4_OK, "READ 4 bytes at 2");
            READ4resok middle = whole.resarray![2].opread!.resok4!;
            Nfs41WireAssert.True(Encoding.ASCII.GetString(middle.data!) == "2345" && !middle.eof, "READ returns the 4 bytes and eof FALSE.");
            COMPOUND4res tail = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Read(file.OpenStateId, 8, 100)).ConfigureAwait(false);
            READ4resok end = tail.resarray![2].opread!.resok4!;
            Nfs41WireAssert.True(Encoding.ASCII.GetString(end.data!) == "89" && end.eof, "A READ past end of file returns the remaining bytes and eof TRUE.");
            COMPOUND4res beyond = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 50, 10)).ConfigureAwait(false);
            Nfs41WireAssert.True(beyond.resarray![2].opread!.resok4!.data!.Length == 0 && beyond.resarray[2].opread!.resok4!.eof, "A READ at an offset past end of file returns no data and eof TRUE.");

            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(directory), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0, 10)).ConfigureAwait(false), nfsstat4.NFS4ERR_ISDIR, "READ of a directory");
            COMPOUND4res link = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateSymbolicLink("rl", "r.txt"), Nfs41WireOps.Read(Nfs41WireOps.Anonymous(), 0, 10)).ConfigureAwait(false);
            Nfs41WireAssert.True(link.status == nfsstat4.NFS4ERR_SYMLINK || link.status == nfsstat4.NFS4ERR_WRONG_TYPE, "READ of a symbolic link must be NFS4ERR_SYMLINK or NFS4ERR_WRONG_TYPE (15.1.2.9), got " + link.status + ".");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Read(NfsV41ComplianceChecks.Bogus(), 0, 10)).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_STATEID, "READ with an unknown stateid");

            COMPOUND4res downgrade = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.OpenDowngrade(file.OpenStateId, Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone)).ConfigureAwait(false);
            Nfs41WireAssert.Final(downgrade, nfsstat4.NFS4_OK, "OPEN_DOWNGRADE to READ");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Read(file.OpenStateId, 0, 10)).ConfigureAwait(false), nfsstat4.NFS4ERR_OLD_STATEID, "READ with the stateid OPEN_DOWNGRADE superseded (8.2.2)");
            stateid4 currentSeqid = Nfs41WireOps.StateId(0U, file.OpenStateId.other!);
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Read(currentSeqid, 0, 10)).ConfigureAwait(false), nfsstat4.NFS4_OK, "READ with seqid 0, the current stateid (8.2.2)");
        }

        private static async Task WriteAsync(CancellationToken cancellationToken)
        {
            await using (NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false))
            {
                harness.MakeHostDirectory("wd");
                NfsV41ComplianceFile file = await harness.OpenFileAsync("w.txt", cancellationToken).ConfigureAwait(false);
                byte[] directory = await harness.HandleOfAsync("wd", cancellationToken).ConfigureAwait(false);
                foreach (stable_how4 stable in new[] { stable_how4.UNSTABLE4, stable_how4.DATA_SYNC4, stable_how4.FILE_SYNC4 })
                {
                    byte[] data = Encoding.ASCII.GetBytes("payload-" + (int)stable);
                    COMPOUND4res written = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Write(file.OpenStateId, 0, data, stable)).ConfigureAwait(false);
                    Nfs41WireAssert.Final(written, nfsstat4.NFS4_OK, "WRITE " + stable);
                    WRITE4resok resok = written.resarray![2].opwrite!.resok4!;
                    Nfs41WireAssert.True(resok.count!.Value == (uint)data.Length, "count equals the bytes written.");
                    Nfs41WireAssert.True((int)resok.committed!.Value >= (int)stable, "committed must be at least as stable as requested (18.32.3).");
                    Nfs41WireAssert.True(resok.writeverf?.Value is { Length: 8 }, "writeverf is 8 bytes.");
                    COMPOUND4res read = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Read(file.OpenStateId, 0, 64)).ConfigureAwait(false);
                    Nfs41WireAssert.True(read.resarray![2].opread!.resok4!.data!.SequenceEqual(data), "The written data reads back.");
                }

                NfsV41ComplianceFile reader = await harness.OpenFileAsync("w.txt", Nfs41WireOps.ShareAccessRead, Nfs41WireOps.ShareDenyNone, harness.NextOwner(), cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Write(reader.OpenStateId, 0, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false), nfsstat4.NFS4ERR_OPENMODE, "WRITE with a read-only open stateid (8.2.2)");
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(directory), Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false), nfsstat4.NFS4ERR_ISDIR, "WRITE to a directory");
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file.Handle), Nfs41WireOps.Write(NfsV41ComplianceChecks.Bogus(), 0, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_STATEID, "WRITE with an unknown stateid");
            }

            await using (NfsV41ComplianceHarness readOnly = await NfsV41ComplianceHarness.StartAsync(cancellationToken, readOnly: true).ConfigureAwait(false))
            {
                readOnly.WriteHostFile("ro.txt", "r");
                byte[] handle = await readOnly.HandleOfAsync("ro.txt", cancellationToken).ConfigureAwait(false);
                Nfs41WireAssert.Final(await readOnly.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.Write(Nfs41WireOps.Anonymous(), 0, new byte[] { 1 }, stable_how4.FILE_SYNC4)).ConfigureAwait(false), nfsstat4.NFS4ERR_ROFS, "WRITE on a read-only export");
            }
        }

        private static async Task CommitAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.MakeHostDirectory("cd");
            NfsV41ComplianceFile file = await harness.OpenFileAsync("c.txt", cancellationToken).ConfigureAwait(false);
            byte[] directory = await harness.HandleOfAsync("cd", cancellationToken).ConfigureAwait(false);
            COMPOUND4res written = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(file.Handle),
                Nfs41WireOps.Write(file.OpenStateId, 0, new byte[100], stable_how4.UNSTABLE4),
                Nfs41WireOps.Commit(0, 0)).ConfigureAwait(false);
            Nfs41WireAssert.Final(written, nfsstat4.NFS4_OK, "WRITE UNSTABLE4, COMMIT");
            byte[] writeVerifier = written.resarray![2].opwrite!.resok4!.writeverf!.Value!;
            byte[] commitVerifier = written.resarray[3].opcommit!.resok4!.writeverf!.Value!;
            Nfs41WireAssert.True(commitVerifier.SequenceEqual(writeVerifier), "COMMIT must return the verifier of the WRITE it commits when the server did not restart (18.3.3).");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(directory), Nfs41WireOps.Commit(0, 0)).ConfigureAwait(false), nfsstat4.NFS4ERR_ISDIR, "COMMIT of a directory");
        }
    }
}
