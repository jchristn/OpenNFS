namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Xdr;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 attribute operations: GETATTR, SETATTR, VERIFY, NVERIFY and ACCESS (RFC 7530 Sections 16.1, 16.7, 16.15,
    /// 16.32 and 16.35, attributes in Section 5).
    /// </summary>
    internal static class Nfs40AttributeComplianceCases
    {
        private static readonly int[] RequiredAttributes = new int[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 19 };

        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Server("GetAttrRequiredAttributes", "RFC 7530 16.7 and 5.6: GETATTR returns every REQUIRED attribute with a correct value, lowest number first", Names("GETATTR"), Names(), GetAttrRequiredAttributesAsync),
                ServerRaw("GetAttrOmitsUnsupported", "RFC 7530 16.7.4: GETATTR returns only supported attributes and sets only their bits; unknown attribute numbers are not an error", Names("GETATTR"), Names(), cancellationToken => WithServerAsync(GetAttrOmitsUnsupportedAsync, cancellationToken)),
                Server("GetAttrErrors", "RFC 7530 16.7: GETATTR without a filehandle is NFS4ERR_NOFILEHANDLE", Names("GETATTR"), Names("GETATTR:NFS4ERR_NOFILEHANDLE"), GetAttrErrorsAsync),
                Server("SetAttrPositive", "RFC 7530 16.32: SETATTR sets mode with the anonymous stateid and size with an open stateid; attrsset equals the request", Names("SETATTR"), Names(), SetAttrPositiveAsync),
                Server("SetAttrErrors", "RFC 7530 16.32: SETATTR errors INVAL or ATTRNOTSUPP (read-only attribute), ATTRNOTSUPP, BADXDR (short values), ROFS and NOFILEHANDLE, with attrsset in every reply", Names("SETATTR"), Names("SETATTR:NFS4ERR_ATTRNOTSUPP", "SETATTR:NFS4ERR_BADXDR", "SETATTR:NFS4ERR_ROFS", "SETATTR:NFS4ERR_NOFILEHANDLE"), SetAttrErrorsAsync),
                Server("VerifyPositiveAndErrors", "RFC 7530 16.35: VERIFY succeeds when attributes match, NOT_SAME otherwise, INVAL for rdattr_error and NOFILEHANDLE without a filehandle", Names("VERIFY"), Names("VERIFY:NFS4ERR_NOT_SAME", "VERIFY:NFS4ERR_INVAL", "VERIFY:NFS4ERR_NOFILEHANDLE"), VerifyAsync),
                Server("NVerifyPositiveAndErrors", "RFC 7530 16.15: NVERIFY succeeds when attributes differ, SAME when they match, INVAL for rdattr_error and NOFILEHANDLE without a filehandle", Names("NVERIFY"), Names("NVERIFY:NFS4ERR_SAME", "NVERIFY:NFS4ERR_INVAL", "NVERIFY:NFS4ERR_NOFILEHANDLE"), NVerifyAsync),
                Server("AccessPositiveAndErrors", "RFC 7530 16.1: ACCESS returns supported and access masks that are subsets of the request; NOFILEHANDLE without a filehandle", Names("ACCESS"), Names("ACCESS:NFS4ERR_NOFILEHANDLE"), AccessAsync),
            };
        }

        internal static async Task<Nfs40AttributeValues> GetAttributesAsync(Nfs40ComplianceClient client, string path, CancellationToken cancellationToken, params int[] attributes)
        {
            COMPOUND4res result = await client.SendAtAsync(path, cancellationToken, Nfs40Ops.GetAttr(attributes)).ConfigureAwait(false);
            Nfs40Check.Ok(result, "GETATTR of " + path);
            return Nfs40AttributeValues.Decode(Nfs40Check.Last(result).opgetattr!.resok4!.obj_attributes!);
        }

        private static bool IsSet(uint[] bitmap, int attribute)
        {
            int word = attribute / 32;
            return word < bitmap.Length && (bitmap[word] & (1U << (attribute % 32))) != 0U;
        }

        private static async Task GetAttrRequiredAttributesAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.GetFh(), Nfs40Ops.GetAttr(0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 19, 20, 33, 35, 53)).ConfigureAwait(false);
            Nfs40Check.Ok(result, "GETATTR of file.txt");
            byte[] handle = result.resarray![2].opgetfh!.resok4!.@object!.Value!;
            Nfs40AttributeValues values = Nfs40AttributeValues.Decode(result.resarray[3].opgetattr!.resok4!.obj_attributes!);
            uint[] supported = values.Bits(0);
            for (int index = 0; index < RequiredAttributes.Length; index++)
            {
                Nfs40Check.That(IsSet(supported, RequiredAttributes[index]), "supported_attrs includes REQUIRED attribute " + RequiredAttributes[index] + " (RFC 7530 5.6).");
            }

            int[] expectedPresent = new int[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 19 };
            for (int index = 0; index < expectedPresent.Length; index++)
            {
                Nfs40Check.That(values.Has(expectedPresent[index]), "GETATTR returns REQUIRED attribute " + expectedPresent[index] + ".");
            }

            for (int index = 1; index < values.Present.Count; index++)
            {
                Nfs40Check.That(values.Present[index] > values.Present[index - 1], "Attribute values are ordered lowest number first.");
            }

            Nfs40Check.That(values.Number(1) == (ulong)nfs_ftype4.NF4REG, "type is NF4REG.");
            ulong expireType = values.Number(2);
            Nfs40Check.That(expireType == 0UL || (expireType & ~0xFUL) == 0UL, "fh_expire_type is FH4_PERSISTENT or a combination of the volatile bits, got " + expireType + ".");
            Nfs40Check.That(values.Number(4) == (ulong)Nfs40ComplianceServer.FileContent.Length, "size is the file length.");
            Nfs40Check.That(values.Flag(5), "link_support is TRUE: the server supports LINK.");
            Nfs40Check.That(values.Flag(6), "symlink_support is TRUE: the server creates symbolic links.");
            Nfs40Check.That(!values.Flag(7), "named_attr is FALSE: OPENATTR is not supported.");
            Nfs40Check.That(values.Number(10) == (ulong)server.Lease.TotalSeconds, "lease_time is the server lease (" + server.Lease.TotalSeconds + " s), got " + values.Number(10) + ".");
            Nfs40Check.That(values.Opaque(19).AsSpan().SequenceEqual(handle), "filehandle equals GETFH.");
            Nfs40Check.That(values.Has(20) && values.Has(33) && values.Has(35) && values.Has(53), "The RECOMMENDED attributes fileid, mode, numlinks and time_modify are returned.");

            // The local file system's change is the file's time, and the Windows clock moves in steps of up to 16 ms.
            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            File.AppendAllText(server.HostPath("file.txt"), "!");
            Nfs40AttributeValues after = await GetAttributesAsync(client, "file.txt", cancellationToken, 3, 4).ConfigureAwait(false);
            Nfs40Check.That(after.Number(3) != values.Number(3), "change differs after the file is modified (RFC 7530 5.8.1.4).");
            Nfs40Check.That(after.Number(4) == values.Number(4) + 1UL, "size follows the file.");

            Nfs40AttributeValues directory = await GetAttributesAsync(client, "sub", cancellationToken, 1, 8).ConfigureAwait(false);
            Nfs40Check.That(directory.Number(1) == (ulong)nfs_ftype4.NF4DIR, "type of a directory is NF4DIR.");
            Nfs40Check.That(directory.Pair(8)[0] == values.Pair(8)[0] && directory.Pair(8)[1] == values.Pair(8)[1], "fsid is the same within one file system.");
        }

        private static async Task GetAttrOmitsUnsupportedAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40AttributeValues supportedValues = await GetAttributesAsync(client, "file.txt", cancellationToken, 0).ConfigureAwait(false);
            uint[] supported = supportedValues.Bits(0);
            bitmap4 request = new bitmap4 { Value = new uint[] { 0x12U, 0U, 0U, 0x80000000U } };
            COMPOUND4res result = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.GetAttrBitmap(request)).ConfigureAwait(false);
            Nfs40Check.Ok(result, "GETATTR with attribute 127 requested");
            fattr4 attributes = Nfs40Check.Last(result).opgetattr!.resok4!.obj_attributes!;
            uint[] returned = attributes.attrmask!.Value ?? Array.Empty<uint>();
            for (int word = 0; word < returned.Length; word++)
            {
                uint requested = word < request.Value.Length ? request.Value[word] : 0U;
                uint supportedWord = word < supported.Length ? supported[word] : 0U;
                Nfs40Check.That((returned[word] & ~(requested & supportedWord)) == 0U, "The reply bitmap holds only requested, supported attributes (word " + word + ").");
            }

            Nfs40AttributeValues decoded = Nfs40AttributeValues.Decode(attributes);
            Nfs40Check.That(decoded.Has(1) && decoded.Has(4), "type and size are returned.");
        }

        private static async Task GetAttrErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.GetAttr(1)).ConfigureAwait(false), nfs_opnum4.OP_GETATTR, nfsstat4.NFS4ERR_NOFILEHANDLE, "GETATTR without a filehandle");
        }

        private static async Task SetAttrPositiveAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            if (!OperatingSystem.IsWindows())
            {
                fattr4 mode = Nfs40Ops.ModeAttribute(Convert.ToUInt32("640", 8));
                COMPOUND4res setMode = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, mode), Nfs40Ops.GetAttr(33)).ConfigureAwait(false);
                Nfs40Check.Ok(setMode, "SETATTR mode");
                Nfs40Check.That(BitmapsEqual(setMode.resarray![2].opsetattr!.attrsset, mode.attrmask), "attrsset equals the requested mask.");
                Nfs40Check.That((Nfs40AttributeValues.Decode(setMode.resarray[3].opgetattr!.resok4!.obj_attributes!).Number(33) & 0xFFFUL) == Convert.ToUInt64("640", 8), "mode reads back as set.");
            }

            Nfs40OpenedFile opened = await client.OpenAsync(string.Empty, "file.txt", "setattr-owner", 0U, Nfs40Ops.AccessBoth, Nfs40Ops.DenyNone, false, cancellationToken).ConfigureAwait(false);
            fattr4 size = Nfs40Ops.SizeAttribute(5UL);
            COMPOUND4res setSize = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.SetAttr(opened.StateId, size), Nfs40Ops.GetAttr(4)).ConfigureAwait(false);
            Nfs40Check.Ok(setSize, "SETATTR size with the open stateid");
            Nfs40Check.That(BitmapsEqual(setSize.resarray![1].opsetattr!.attrsset, size.attrmask), "attrsset equals the requested mask.");
            Nfs40Check.That(Nfs40AttributeValues.Decode(setSize.resarray[2].opgetattr!.resok4!.obj_attributes!).Number(4) == 5UL, "size reads back as 5.");
            Nfs40Check.That(new FileInfo(server.HostPath("file.txt")).Length == 5L, "The host file is truncated.");
            fattr4 grow = Nfs40Ops.SizeAttribute(4096UL);
            Nfs40Check.Ok(await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(opened.Handle), Nfs40Ops.SetAttr(opened.StateId, grow)).ConfigureAwait(false), "SETATTR extends the file (servers MUST support extending, RFC 7530 16.32.5)");
            Nfs40Check.That(new FileInfo(server.HostPath("file.txt")).Length == 4096L, "The host file is extended.");
        }

        internal static bool BitmapsEqual(bitmap4? left, bitmap4? right)
        {
            uint[] a = left?.Value ?? Array.Empty<uint>();
            uint[] b = right?.Value ?? Array.Empty<uint>();
            int length = Math.Max(a.Length, b.Length);
            for (int index = 0; index < length; index++)
            {
                if ((index < a.Length ? a[index] : 0U) != (index < b.Length ? b[index] : 0U))
                {
                    return false;
                }
            }

            return true;
        }

        private static async Task SetAttrErrorsAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res readOnlyAttribute = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, Nfs40Ops.TypeAttribute(nfs_ftype4.NF4DIR))).ConfigureAwait(false);
            nfsstat4 readOnlyStatus = Nfs40Ops.StatusOf(Nfs40Check.Last(readOnlyAttribute));
            Nfs40Check.That(readOnlyStatus == nfsstat4.NFS4ERR_INVAL || readOnlyStatus == nfsstat4.NFS4ERR_ATTRNOTSUPP, "SETATTR of the read-only attribute type fails with NFS4ERR_INVAL or NFS4ERR_ATTRNOTSUPP, got " + readOnlyStatus + ".");
            Nfs40Check.That(Nfs40Check.Last(readOnlyAttribute).opsetattr!.attrsset is not null, "A failed SETATTR still returns attrsset.");

            Nfs40AttributeValues supported = await GetAttributesAsync(client, "file.txt", cancellationToken, 0).ConfigureAwait(false);
            int[] candidates = new int[] { 14, 25, 46 };
            int unsupported = -1;
            for (int index = 0; index < candidates.Length && unsupported < 0; index++)
            {
                if (!IsSet(supported.Bits(0), candidates[index]))
                {
                    unsupported = candidates[index];
                }
            }

            if (unsupported >= 0)
            {
                XdrWriter value = new XdrWriter();
                value.WriteBoolean(true);
                COMPOUND4res notSupported = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, Nfs40Ops.Attributes(Nfs40Ops.Bitmap(unsupported), value.ToArray()))).ConfigureAwait(false);
                Nfs40Check.Fails(notSupported, nfs_opnum4.OP_SETATTR, nfsstat4.NFS4ERR_ATTRNOTSUPP, "SETATTR of unsupported attribute " + unsupported);
            }

            COMPOUND4res shortValues = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, Nfs40Ops.Attributes(Nfs40Ops.Bitmap(4), new byte[] { 0, 0, 0, 1 }))).ConfigureAwait(false);
            Nfs40Check.Fails(shortValues, nfs_opnum4.OP_SETATTR, nfsstat4.NFS4ERR_BADXDR, "SETATTR whose attr_vals are shorter than the mask needs");

            byte[] readOnly = await server.GetReadOnlyRootHandleAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res readOnlyExport = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(readOnly), Nfs40Ops.Lookup("readme.txt"), Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, Nfs40Ops.ModeAttribute(Convert.ToUInt32("600", 8)))).ConfigureAwait(false);
            Nfs40Check.Fails(readOnlyExport, nfs_opnum4.OP_SETATTR, nfsstat4.NFS4ERR_ROFS, "SETATTR in a read-only export");

            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, Nfs40Ops.ModeAttribute(0U))).ConfigureAwait(false), nfs_opnum4.OP_SETATTR, nfsstat4.NFS4ERR_NOFILEHANDLE, "SETATTR without a filehandle");
        }

        private static async Task VerifyAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            ulong length = (ulong)Nfs40ComplianceServer.FileContent.Length;
            COMPOUND4res same = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Verify(Nfs40Ops.SizeAttribute(length)), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(same, "VERIFY of the true size (the current filehandle retains its value)");
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Verify(Nfs40Ops.SizeAttribute(length + 1UL)), Nfs40Ops.GetFh()).ConfigureAwait(false), nfs_opnum4.OP_VERIFY, nfsstat4.NFS4ERR_NOT_SAME, "VERIFY of a wrong size");
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Verify(RdattrError())).ConfigureAwait(false), nfs_opnum4.OP_VERIFY, nfsstat4.NFS4ERR_INVAL, "VERIFY of rdattr_error (RFC 7530 16.35.5)");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.Verify(Nfs40Ops.SizeAttribute(length))).ConfigureAwait(false), nfs_opnum4.OP_VERIFY, nfsstat4.NFS4ERR_NOFILEHANDLE, "VERIFY without a filehandle");
        }

        private static async Task NVerifyAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            ulong length = (ulong)Nfs40ComplianceServer.FileContent.Length;
            COMPOUND4res differs = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.NVerify(Nfs40Ops.SizeAttribute(length + 1UL)), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(differs, "NVERIFY of a wrong size");
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.NVerify(Nfs40Ops.SizeAttribute(length)), Nfs40Ops.GetFh()).ConfigureAwait(false), nfs_opnum4.OP_NVERIFY, nfsstat4.NFS4ERR_SAME, "NVERIFY of the true size");
            Nfs40Check.Fails(await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.NVerify(RdattrError())).ConfigureAwait(false), nfs_opnum4.OP_NVERIFY, nfsstat4.NFS4ERR_INVAL, "NVERIFY of rdattr_error (RFC 7530 16.15.4)");
            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.NVerify(Nfs40Ops.SizeAttribute(length))).ConfigureAwait(false), nfs_opnum4.OP_NVERIFY, nfsstat4.NFS4ERR_NOFILEHANDLE, "NVERIFY without a filehandle");
        }

        private static fattr4 RdattrError()
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(0U);
            return Nfs40Ops.Attributes(Nfs40Ops.Bitmap(11), writer.ToArray());
        }

        private static async Task AccessAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            const uint all = 0x3FU;
            COMPOUND4res file = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Access(all), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(file, "ACCESS of a file");
            ACCESS4resok fileAccess = file.resarray![2].opaccess!.resok4!;
            Nfs40Check.That((fileAccess.supported & ~all) == 0U && (fileAccess.access & ~fileAccess.supported) == 0U, "access is a subset of supported, which is a subset of the request.");
            Nfs40Check.That((fileAccess.access & 1U) != 0U, "The owner may read the file.");

            COMPOUND4res readOnly = await client.SendAtAsync("file.txt", cancellationToken, Nfs40Ops.Access(1U)).ConfigureAwait(false);
            Nfs40Check.Ok(readOnly, "ACCESS READ");
            Nfs40Check.That((Nfs40Check.Last(readOnly).opaccess!.resok4!.supported & ~1U) == 0U, "supported holds only the requested bits (RFC 7530 16.1.4).");

            byte[] readOnlyRoot = await server.GetReadOnlyRootHandleAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res readOnlyExport = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(readOnlyRoot), Nfs40Ops.Lookup("readme.txt"), Nfs40Ops.Access(all)).ConfigureAwait(false);
            Nfs40Check.Ok(readOnlyExport, "ACCESS in a read-only export");
            ACCESS4resok readOnlyAccess = Nfs40Check.Last(readOnlyExport).opaccess!.resok4!;
            Nfs40Check.That((readOnlyAccess.access & (0x04U | 0x08U)) == 0U, "MODIFY and EXTEND are not granted in a read-only export.");

            Nfs40Check.Fails(await client.SendAsync(cancellationToken, Nfs40Ops.Access(1U)).ConfigureAwait(false), nfs_opnum4.OP_ACCESS, nfsstat4.NFS4ERR_NOFILEHANDLE, "ACCESS without a filehandle");
        }
    }
}
