namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Generated;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using Touchstone.Core;
    using static Test.Shared.Compliance.Nfs40ComplianceRun;

    /// <summary>
    /// NFSv4.0 procedure and COMPOUND rules (RFC 7530 Sections 15.1, 15.2 and 16.38) and the filehandle operations
    /// PUTFH, PUTROOTFH, PUTPUBFH, GETFH, SAVEFH, RESTOREFH and LOOKUPP (16.8, 16.14, 16.20 to 16.22, 16.29, 16.30).
    /// </summary>
    internal static class Nfs40CompoundComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                ServerRaw("NullProcedure", "RFC 7530 15.1: NULL answers SUCCESS with an empty result", Names("NULL"), Names(), NullProcedureAsync),
                Server("CompoundEchoesTagAndStopsAtFirstError", "RFC 7530 15.2.4: the reply tag equals the request tag, results stop at the first failure and the COMPOUND status is that failure", Names("COMPOUND", "PUTROOTFH", "GETFH"), Names("GETFH:NFS4ERR_NOFILEHANDLE"), CompoundEchoesTagAndStopsAtFirstErrorAsync),
                Server("CompoundEmptyIsOk", "RFC 7530 15.2: a COMPOUND with no operations succeeds with no results", Names("COMPOUND"), Names(), CompoundEmptyIsOkAsync),
                Server("CompoundMinorVersionMismatch", "RFC 7530 15.2.4: an unsupported minorversion gets NFS4ERR_MINOR_VERS_MISMATCH and a zero-length result array", Names("COMPOUND"), Names("COMPOUND:NFS4ERR_MINOR_VERS_MISMATCH"), CompoundMinorVersionMismatchAsync),
                Server("UndefinedOperationIsOpIllegal", "RFC 7530 15.2.4: an operation number outside 3 to 39 is answered with OP_ILLEGAL and NFS4ERR_OP_ILLEGAL after the operations before it", Names("COMPOUND", "ILLEGAL"), Names("ILLEGAL:NFS4ERR_OP_ILLEGAL"), UndefinedOperationIsOpIllegalAsync),
                Server("IllegalOperationIsOpIllegal", "RFC 7530 16.38: OP_ILLEGAL (10044) gets NFS4ERR_OP_ILLEGAL", Names("ILLEGAL"), Names("ILLEGAL:NFS4ERR_OP_ILLEGAL"), IllegalOperationIsOpIllegalAsync),
                Server("UndecodableArgumentsAreBadXdr", "RFC 7530 15.2.4: arguments that do not decode get NFS4ERR_BADXDR at that operation (or GARBAGE_ARGS for one-pass decoding)", Names("COMPOUND", "LOOKUP", "PUTFH"), Names("LOOKUP:NFS4ERR_BADXDR", "PUTFH:NFS4ERR_BADXDR"), UndecodableArgumentsAreBadXdrAsync),
                Server("PutRootFhAndGetFh", "RFC 7530 16.22 and 16.8: PUTROOTFH sets the root, GETFH returns a filehandle of at most NFS4_FHSIZE bytes that PUTFH accepts", Names("PUTROOTFH", "GETFH", "PUTFH"), Names(), PutRootFhAndGetFhAsync),
                Server("PutPubFh", "RFC 7530 16.21: PUTPUBFH sets the public filehandle (the root here)", Names("PUTPUBFH"), Names(), PutPubFhAsync),
                Server("PutFhBadAndStaleHandles", "RFC 7530 16.20: PUTFH of an empty handle is NFS4ERR_BADHANDLE, of an unknown handle NFS4ERR_STALE or NFS4ERR_BADHANDLE", Names("PUTFH"), Names("PUTFH:NFS4ERR_BADHANDLE", "PUTFH:NFS4ERR_STALE"), PutFhBadAndStaleHandlesAsync),
                Server("GetFhWithoutFileHandle", "RFC 7530 16.8: GETFH with no current filehandle is NFS4ERR_NOFILEHANDLE", Names("GETFH"), Names("GETFH:NFS4ERR_NOFILEHANDLE"), GetFhWithoutFileHandleAsync),
                Server("SaveFhRestoreFh", "RFC 7530 16.29 and 16.30: SAVEFH and RESTOREFH swap the current filehandle; SAVEFH needs a current filehandle and RESTOREFH a saved one (NFS4ERR_RESTOREFH)", Names("SAVEFH", "RESTOREFH"), Names("SAVEFH:NFS4ERR_NOFILEHANDLE", "RESTOREFH:NFS4ERR_RESTOREFH"), SaveFhRestoreFhAsync),
                Server("LookupParent", "RFC 7530 16.14: LOOKUPP moves to the parent; NFS4ERR_NOENT at the root, NFS4ERR_NOTDIR on a file or symbolic link (16.14.5), NFS4ERR_NOFILEHANDLE without a filehandle", Names("LOOKUPP"), Names("LOOKUPP:NFS4ERR_NOENT", "LOOKUPP:NFS4ERR_NOTDIR", "LOOKUPP:NFS4ERR_NOFILEHANDLE"), LookupParentAsync),
            };
        }

        internal static byte[] RawCompound(uint declaredCount, params byte[][] operations)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteVariableOpaque(Encoding.UTF8.GetBytes("raw"));
            writer.WriteUInt32(0U);
            writer.WriteUInt32(declaredCount);
            byte[] header = writer.ToArray();
            int length = header.Length;
            for (int index = 0; index < operations.Length; index++)
            {
                length += operations[index].Length;
            }

            byte[] payload = new byte[length];
            Buffer.BlockCopy(header, 0, payload, 0, header.Length);
            int offset = header.Length;
            for (int index = 0; index < operations.Length; index++)
            {
                Buffer.BlockCopy(operations[index], 0, payload, offset, operations[index].Length);
                offset += operations[index].Length;
            }

            return payload;
        }

        internal static byte[] Word(uint value)
        {
            XdrWriter writer = new XdrWriter();
            writer.WriteUInt32(value);
            return writer.ToArray();
        }

        private static async Task NullProcedureAsync(CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceServer server = Nfs40ComplianceServer.Start();
            await using Nfs40ComplianceClient client = await Nfs40ComplianceClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope reply = await client.CallAsync(100003U, 4U, 0U, Array.Empty<byte>(), cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(reply.Header.body?.rbody?.areply?.reply_data?.stat == accept_stat.SUCCESS, "NULL must be accepted with SUCCESS.");
            Nfs40Check.That(reply.ProcedurePayload.Length == 0, "NULL returns no result data (RFC 7530 15.1.3).");
        }

        private static async Task CompoundEchoesTagAndStopsAtFirstErrorAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendRawCompoundAsync(
                Nfs40ComplianceClient.Encode("tag-\u00e9-42", 0U, new[] { Nfs40Ops.GetFh(), Nfs40Ops.PutRootFh(), Nfs40Ops.GetFh() }),
                cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(Encoding.UTF8.GetString(result.tag?.Value?.Value ?? Array.Empty<byte>()) == "tag-\u00e9-42", "The reply tag must equal the request tag.");
            Nfs40Check.That(result.resarray?.Length == 1, "Execution stops at the first failing operation: one result expected, got " + result.resarray?.Length + ".");
            Nfs40Check.Fails(result, nfs_opnum4.OP_GETFH, nfsstat4.NFS4ERR_NOFILEHANDLE, "GETFH first");

            COMPOUND4res ok = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(ok, "PUTROOTFH, GETFH");
            Nfs40Check.That(ok.resarray!.Length == 2 && ok.resarray[0].resop == nfs_opnum4.OP_PUTROOTFH && ok.resarray[1].resop == nfs_opnum4.OP_GETFH, "One result per operation, in order.");
        }

        private static async Task CompoundEmptyIsOkAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendAsync(Array.Empty<nfs_argop4>(), cancellationToken).ConfigureAwait(false);
            Nfs40Check.That(result.status == nfsstat4.NFS4_OK && (result.resarray?.Length ?? 0) == 0, "An empty COMPOUND succeeds with no results, got " + result.status + ".");
        }

        private static async Task CompoundMinorVersionMismatchAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            for (uint minor = 1U; minor <= 3U; minor++)
            {
                COMPOUND4res result = await client.SendRawCompoundAsync(
                    Nfs40ComplianceClient.Encode("minor", minor, new[] { Nfs40Ops.PutRootFh(), Nfs40Ops.GetFh() }),
                    cancellationToken).ConfigureAwait(false);
                Nfs40Check.That(result.status == nfsstat4.NFS4ERR_MINOR_VERS_MISMATCH, "minorversion " + minor + " must get NFS4ERR_MINOR_VERS_MISMATCH, got " + result.status + ".");
                Nfs40Check.That((result.resarray?.Length ?? 0) == 0, "NFS4ERR_MINOR_VERS_MISMATCH comes with a zero-length result array.");
                Nfs40Check.That(Encoding.UTF8.GetString(result.tag?.Value?.Value ?? Array.Empty<byte>()) == "minor", "The reply tag must equal the request tag.");
            }
        }

        private static async Task UndefinedOperationIsOpIllegalAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            uint[] undefined = new uint[] { 0U, 1U, 2U, 40U, 53U, 999U };
            for (int index = 0; index < undefined.Length; index++)
            {
                byte[] payload = RawCompound(
                    3U,
                    Nfs40ComplianceClient.EncodeOperation(Nfs40Ops.PutRootFh()),
                    Word(undefined[index]),
                    Nfs40ComplianceClient.EncodeOperation(Nfs40Ops.GetFh()));
                COMPOUND4res result = await client.SendRawCompoundAsync(payload, cancellationToken).ConfigureAwait(false);
                Nfs40Check.That(result.resarray?.Length == 2, "Operation " + undefined[index] + ": PUTROOTFH runs, then one OP_ILLEGAL result" + Nfs40Check.Describe(result) + ".");
                Nfs40Check.Fails(result, nfs_opnum4.OP_ILLEGAL, nfsstat4.NFS4ERR_OP_ILLEGAL, "operation " + undefined[index]);
                Nfs40Check.That(Nfs40Ops.StatusOf(result.resarray![0]) == nfsstat4.NFS4_OK, "PUTROOTFH before the undefined operation is executed.");
            }
        }

        private static async Task IllegalOperationIsOpIllegalAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.Illegal(), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.That(result.resarray?.Length == 2, "OP_ILLEGAL stops the COMPOUND" + Nfs40Check.Describe(result) + ".");
            Nfs40Check.Fails(result, nfs_opnum4.OP_ILLEGAL, nfsstat4.NFS4ERR_OP_ILLEGAL, "OP_ILLEGAL");
        }

        private static async Task UndecodableArgumentsAreBadXdrAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            // LOOKUP whose component claims 64 bytes but carries 3, then a PUTFH handle longer than NFS4_FHSIZE.
            byte[] truncatedLookup = RawCompound(2U, Nfs40ComplianceClient.EncodeOperation(Nfs40Ops.PutRootFh()), Word(15U), Word(64U), new byte[] { 0x61, 0x62, 0x63, 0x00 });
            await ExpectBadXdrAsync(client, truncatedLookup, nfs_opnum4.OP_LOOKUP, 1, cancellationToken).ConfigureAwait(false);

            XdrWriter longHandle = new XdrWriter();
            longHandle.WriteUInt32(22U);
            longHandle.WriteVariableOpaque(new byte[129]);
            byte[] oversizedPutFh = RawCompound(1U, longHandle.ToArray());
            RpcMessageEnvelope oversizedReply = await client.SendRawAsync(oversizedPutFh, cancellationToken).ConfigureAwait(false);
            if (oversizedReply.Header.body?.rbody?.areply?.reply_data?.stat != accept_stat.GARBAGE_ARGS)
            {
                // nfs_fh4 is opaque<NFS4_FHSIZE>, so the argument does not decode (NFS4ERR_BADXDR, 15.2.4); a handle the
                // server could never have issued also fails its consistency checks (NFS4ERR_BADHANDLE, 13.1.2.1), and
                // the server may report either.
                COMPOUND4res oversized = Nfs40ComplianceClient.DecodeReply(oversizedReply);
                nfsstat4? putFhStatus = oversized.resarray is { Length: 1 } && oversized.resarray[0].resop == nfs_opnum4.OP_PUTFH ? Nfs40Ops.StatusOf(oversized.resarray[0]) : null;
                Nfs40Check.That(
                    putFhStatus == nfsstat4.NFS4ERR_BADXDR || putFhStatus == nfsstat4.NFS4ERR_BADHANDLE,
                    "PUTFH of a handle longer than NFS4_FHSIZE must end the COMPOUND with NFS4ERR_BADXDR or NFS4ERR_BADHANDLE" + Nfs40Check.Describe(oversized) + ".");
            }
        }

        private static async Task ExpectBadXdrAsync(Nfs40ComplianceClient client, byte[] payload, nfs_opnum4 operation, int index, CancellationToken cancellationToken)
        {
            RpcMessageEnvelope reply = await client.SendRawAsync(payload, cancellationToken).ConfigureAwait(false);
            accept_stat? stat = reply.Header.body?.rbody?.areply?.reply_data?.stat;
            if (stat == accept_stat.GARBAGE_ARGS)
            {
                return;
            }

            COMPOUND4res result = Nfs40ComplianceClient.DecodeReply(reply);
            Nfs40Check.That(result.resarray?.Length == index + 1, "The undecodable " + operation + " is the last result" + Nfs40Check.Describe(result) + ".");
            Nfs40Check.Fails(result, operation, nfsstat4.NFS4ERR_BADXDR, "undecodable " + operation);
        }

        private static async Task PutRootFhAndGetFhAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res root = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(root, "PUTROOTFH, GETFH");
            byte[] handle = root.resarray![1].opgetfh!.resok4!.@object!.Value!;
            Nfs40Check.That(handle.Length > 0 && handle.Length <= 128, "A filehandle is 1 to NFS4_FHSIZE (128) bytes (RFC 7530 4.2.1), got " + handle.Length + ".");
            byte[] rw = await client.GetHandleAsync("sub", cancellationToken).ConfigureAwait(false);
            COMPOUND4res again = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(rw), Nfs40Ops.GetFh(), Nfs40Ops.GetAttr(1)).ConfigureAwait(false);
            Nfs40Check.Ok(again, "PUTFH, GETFH");
            Nfs40Check.That(again.resarray![1].opgetfh!.resok4!.@object!.Value!.AsSpan().SequenceEqual(rw), "GETFH after PUTFH returns the same handle.");
            Nfs40AttributeValues type = Nfs40AttributeValues.Decode(again.resarray[2].opgetattr!.resok4!.obj_attributes!);
            Nfs40Check.That(type.Number(1) == (ulong)nfs_ftype4.NF4DIR, "The export root is a directory.");
        }

        private static async Task PutPubFhAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendAsync(cancellationToken, Nfs40Ops.PutPubFh(), Nfs40Ops.GetFh(), Nfs40Ops.GetAttr(1), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(result, "PUTPUBFH, GETFH, GETATTR");
            COMPOUND4res root = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.That(result.resarray![1].opgetfh!.resok4!.@object!.Value!.AsSpan().SequenceEqual(root.resarray![1].opgetfh!.resok4!.@object!.Value!), "The public filehandle is the root here.");
        }

        private static async Task PutFhBadAndStaleHandlesAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res empty = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(Array.Empty<byte>()), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Fails(empty, nfs_opnum4.OP_PUTFH, nfsstat4.NFS4ERR_BADHANDLE, "PUTFH of an empty handle");

            byte[] unknown = new byte[32];
            for (int index = 0; index < unknown.Length; index++)
            {
                unknown[index] = (byte)(0xA5 ^ index);
            }

            COMPOUND4res stale = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(unknown), Nfs40Ops.GetFh()).ConfigureAwait(false);
            nfsstat4 status = Nfs40Ops.StatusOf(Nfs40Check.Last(stale));
            Nfs40Check.That(
                stale.resarray!.Length == 1 && (status == nfsstat4.NFS4ERR_STALE || status == nfsstat4.NFS4ERR_BADHANDLE),
                "PUTFH of a handle the server never issued is NFS4ERR_STALE or NFS4ERR_BADHANDLE (RFC 7530 4.2.3, 13.1.2), got " + status + ".");

            // A handle for a file that existed and was removed is stale (RFC 7530 4.2.3).
            System.IO.File.WriteAllText(server.HostPath("gone.txt"), "x");
            byte[] gone = await client.GetHandleAsync("gone.txt", cancellationToken).ConfigureAwait(false);
            System.IO.File.Delete(server.HostPath("gone.txt"));
            COMPOUND4res removed = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(gone), Nfs40Ops.GetAttr(1)).ConfigureAwait(false);
            Nfs40Check.That(removed.status == nfsstat4.NFS4ERR_STALE, "A handle of a removed file is NFS4ERR_STALE, got " + removed.status + Nfs40Check.Describe(removed) + ".");
        }

        private static async Task GetFhWithoutFileHandleAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendAsync(cancellationToken, Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Fails(result, nfs_opnum4.OP_GETFH, nfsstat4.NFS4ERR_NOFILEHANDLE, "GETFH alone");
        }

        private static async Task SaveFhRestoreFhAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            byte[] rw = await client.GetHandleAsync("sub", cancellationToken).ConfigureAwait(false);
            COMPOUND4res root = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.GetFh()).ConfigureAwait(false);
            COMPOUND4res swapped = await client.SendAsync(
                cancellationToken,
                Nfs40Ops.PutFh(rw),
                Nfs40Ops.SaveFh(),
                Nfs40Ops.PutRootFh(),
                Nfs40Ops.GetFh(),
                Nfs40Ops.RestoreFh(),
                Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(swapped, "PUTFH, SAVEFH, PUTROOTFH, GETFH, RESTOREFH, GETFH");
            Nfs40Check.That(swapped.resarray![3].opgetfh!.resok4!.@object!.Value!.AsSpan().SequenceEqual(root.resarray![1].opgetfh!.resok4!.@object!.Value!), "SAVEFH leaves the current filehandle unchanged until it is replaced.");
            Nfs40Check.That(swapped.resarray[5].opgetfh!.resok4!.@object!.Value!.AsSpan().SequenceEqual(rw), "RESTOREFH makes the saved filehandle current.");

            COMPOUND4res noCurrent = await client.SendAsync(cancellationToken, Nfs40Ops.SaveFh()).ConfigureAwait(false);
            Nfs40Check.Fails(noCurrent, nfs_opnum4.OP_SAVEFH, nfsstat4.NFS4ERR_NOFILEHANDLE, "SAVEFH without a current filehandle");
            COMPOUND4res noSaved = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.RestoreFh()).ConfigureAwait(false);
            Nfs40Check.Fails(noSaved, nfs_opnum4.OP_RESTOREFH, nfsstat4.NFS4ERR_RESTOREFH, "RESTOREFH without a saved filehandle");
        }

        private static async Task LookupParentAsync(Nfs40ComplianceServer server, Nfs40ComplianceClient client, CancellationToken cancellationToken)
        {
            System.IO.Directory.CreateDirectory(server.HostPath("parent/child"));
            System.IO.File.WriteAllText(server.HostPath("parent/file.txt"), "x");
            byte[] parent = await client.GetHandleAsync("parent", cancellationToken).ConfigureAwait(false);
            COMPOUND4res up = await client.SendAtAsync("parent/child", cancellationToken, Nfs40Ops.LookupP(), Nfs40Ops.GetFh()).ConfigureAwait(false);
            Nfs40Check.Ok(up, "LOOKUPP from rw/parent/child");
            Nfs40Check.That(Nfs40Check.Last(up).opgetfh!.resok4!.@object!.Value!.AsSpan().SequenceEqual(parent), "LOOKUPP returns the parent's filehandle.");

            byte[] readOnlyRoot = await server.GetReadOnlyRootHandleAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res exportRoot = await client.SendAsync(cancellationToken, Nfs40Ops.PutFh(readOnlyRoot), Nfs40Ops.LookupP(), Nfs40Ops.GetAttr(1)).ConfigureAwait(false);
            nfsstat4? exportRootStatus = exportRoot.status;
            Nfs40Check.That(exportRootStatus == nfsstat4.NFS4_OK || exportRootStatus == nfsstat4.NFS4ERR_NOENT, "LOOKUPP from the root of the /ro export moves up or reports NFS4ERR_NOENT, got " + exportRootStatus + ".");

            COMPOUND4res atRoot = await client.SendAsync(cancellationToken, Nfs40Ops.PutRootFh(), Nfs40Ops.LookupP()).ConfigureAwait(false);
            Nfs40Check.Fails(atRoot, nfs_opnum4.OP_LOOKUPP, nfsstat4.NFS4ERR_NOENT, "LOOKUPP at the root");
            COMPOUND4res onFile = await client.SendAtAsync("parent/file.txt", cancellationToken, Nfs40Ops.LookupP()).ConfigureAwait(false);
            Nfs40Check.Fails(onFile, nfs_opnum4.OP_LOOKUPP, nfsstat4.NFS4ERR_NOTDIR, "LOOKUPP on a file");
            COMPOUND4res link = await client.SendAtAsync("parent", cancellationToken, Nfs40Ops.CreateSymlink("link", "file.txt"), Nfs40Ops.LookupP()).ConfigureAwait(false);
            Nfs40Check.Fails(link, nfs_opnum4.OP_LOOKUPP, nfsstat4.NFS4ERR_NOTDIR, "LOOKUPP on a symbolic link");
            COMPOUND4res noHandle = await client.SendAsync(cancellationToken, Nfs40Ops.LookupP()).ConfigureAwait(false);
            Nfs40Check.Fails(noHandle, nfs_opnum4.OP_LOOKUPP, nfsstat4.NFS4ERR_NOFILEHANDLE, "LOOKUPP without a filehandle");
        }
    }
}
