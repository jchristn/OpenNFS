namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NFSv4.1 compliance cases for the filehandle, namespace and security information operations (RFC 8881 Sections
    /// 18.4, 18.9, 18.13, 18.14, 18.19 to 18.29, 18.45): every reply field on success and each listed error the server
    /// can be driven to return.
    /// </summary>
    internal static class NfsV41NamespaceComplianceCases
    {
        private const uint NumLinksAttribute = 35U;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Case("Op.PUTFH", "RFC 8881 18.19.3: PUTFH makes the given filehandle current (GETFH returns it); a filehandle the server never issued is NFS4ERR_BADHANDLE, one of a removed object NFS4ERR_STALE", "PUTFH", new[] { "NFS4ERR_BADHANDLE", "NFS4ERR_STALE" }, PutFhAsync),
                Case("Op.PUTROOTFH", "RFC 8881 18.21.3: PUTROOTFH makes the root current; LOOKUPP from the root is NFS4ERR_NOENT", "PUTROOTFH", null, PutRootFhAsync),
                Case("Op.PUTPUBFH", "RFC 8881 18.20.3: PUTPUBFH sets a current filehandle that GETFH can return", "PUTPUBFH", null, PutPubFhAsync),
                Case("Op.GETFH", "RFC 8881 18.8.3, 4.2: GETFH returns the current filehandle, at most NFS4_FHSIZE bytes and stable across requests", "GETFH", null, GetFhAsync),
                Case("Op.SAVEFH", "RFC 8881 18.28.3: SAVEFH copies the current filehandle to the saved one and leaves the current one", "SAVEFH", null, SaveFhAsync),
                Case("Op.RESTOREFH", "RFC 8881 18.27.3: RESTOREFH makes the saved filehandle current; without a saved filehandle it is NFS4ERR_NOFILEHANDLE", "RESTOREFH", new[] { "NFS4ERR_NOFILEHANDLE" }, RestoreFhAsync),
                Case("Op.LOOKUP", "RFC 8881 18.13.3: LOOKUP makes the named object current; a missing name is NFS4ERR_NOENT, a file as directory NFS4ERR_NOTDIR, a symbolic link as directory NFS4ERR_SYMLINK, a zero-length or non-UTF-8 name NFS4ERR_INVAL, a name over the maximum NFS4ERR_NAMETOOLONG; on error the current filehandle is unchanged", "LOOKUP", new[] { "NFS4ERR_NOENT", "NFS4ERR_NOTDIR", "NFS4ERR_SYMLINK", "NFS4ERR_INVAL", "NFS4ERR_NAMETOOLONG" }, LookupAsync),
                Case("Op.LOOKUPP", "RFC 8881 18.14.3: LOOKUPP makes the parent current; at the root it is NFS4ERR_NOENT, on a file NFS4ERR_NOTDIR", "LOOKUPP", new[] { "NFS4ERR_NOENT", "NFS4ERR_NOTDIR" }, LookupParentAsync),
                Case("Op.SECINFO", "RFC 8881 18.29.3: SECINFO lists the flavors for a name (AUTH_SYS among them here) and consumes the current filehandle; a missing name is NFS4ERR_NOENT, a file as directory NFS4ERR_NOTDIR, a zero-length name NFS4ERR_INVAL", "SECINFO", new[] { "NFS4ERR_NOENT", "NFS4ERR_NOTDIR", "NFS4ERR_INVAL" }, SecInfoAsync),
                Case("Op.SECINFO_NO_NAME", "RFC 8881 18.45.3: SECINFO_NO_NAME lists the flavors of the current object or its parent and consumes the current filehandle; SECINFO_STYLE4_PARENT at the root is NFS4ERR_NOENT, on a file NFS4ERR_NOTDIR", "SECINFO_NO_NAME", new[] { "NFS4ERR_NOENT", "NFS4ERR_NOTDIR" }, SecInfoNoNameAsync),
                Case("Op.CREATE", "RFC 8881 18.4.3: CREATE of a directory or symbolic link returns change_info4 and attrset and makes the new object current; an existing name is NFS4ERR_EXIST, a regular file type NFS4ERR_BADTYPE, a file as directory NFS4ERR_NOTDIR, a zero-length name NFS4ERR_INVAL, a name over the maximum NFS4ERR_NAMETOOLONG, a read-only export NFS4ERR_ROFS", "CREATE", new[] { "NFS4ERR_EXIST", "NFS4ERR_BADTYPE", "NFS4ERR_NOTDIR", "NFS4ERR_INVAL", "NFS4ERR_NAMETOOLONG", "NFS4ERR_ROFS" }, CreateAsync),
                Case("Op.REMOVE", "RFC 8881 18.25.3: REMOVE returns change_info4 and the name is gone; a missing name is NFS4ERR_NOENT, a non-empty directory NFS4ERR_NOTEMPTY, a file as directory NFS4ERR_NOTDIR, a zero-length name NFS4ERR_INVAL, a read-only export NFS4ERR_ROFS", "REMOVE", new[] { "NFS4ERR_NOENT", "NFS4ERR_NOTEMPTY", "NFS4ERR_NOTDIR", "NFS4ERR_INVAL", "NFS4ERR_ROFS" }, RemoveAsync),
                Case("Op.RENAME", "RFC 8881 18.26.3: RENAME returns source and target change_info4; a missing source is NFS4ERR_NOENT, a directory onto a file NFS4ERR_EXIST, onto a non-empty directory NFS4ERR_EXIST or NFS4ERR_NOTEMPTY, a file as directory NFS4ERR_NOTDIR, a zero-length name NFS4ERR_INVAL", "RENAME", new[] { "NFS4ERR_NOENT", "NFS4ERR_EXIST", "NFS4ERR_NOTEMPTY", "NFS4ERR_NOTDIR", "NFS4ERR_INVAL" }, RenameAsync),
                Case("Op.LINK", "RFC 8881 18.9.3: LINK of the saved file into the current directory returns change_info4 and raises numlinks; an existing name is NFS4ERR_EXIST, a directory as source NFS4ERR_ISDIR, a file as target directory NFS4ERR_NOTDIR, a zero-length name NFS4ERR_INVAL", "LINK", new[] { "NFS4ERR_EXIST", "NFS4ERR_ISDIR", "NFS4ERR_NOTDIR", "NFS4ERR_INVAL" }, LinkAsync),
                Case("Op.READLINK", "RFC 8881 18.24.3: READLINK returns the link text; on a regular file it is NFS4ERR_INVAL or NFS4ERR_WRONG_TYPE", "READLINK", new[] { "NFS4ERR_INVAL", "NFS4ERR_WRONG_TYPE" }, ReadLinkAsync),
                Case("Op.READDIR", "RFC 8881 18.23.3: READDIR returns every entry once without . and .., cookies that resume after the entry, a cookie verifier and eof; on a file it is NFS4ERR_NOTDIR, a reserved cookie 1 or 2 NFS4ERR_BAD_COOKIE, a maxcount too small for one entry NFS4ERR_TOOSMALL", "READDIR", new[] { "NFS4ERR_NOTDIR", "NFS4ERR_BAD_COOKIE", "NFS4ERR_TOOSMALL" }, ReadDirectoryAsync),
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

        private static async Task PutFhAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.WriteHostFile("a.txt", "a");
            byte[] handle = await harness.HandleOfAsync("a.txt", cancellationToken).ConfigureAwait(false);
            COMPOUND4res put = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(handle), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(put, nfsstat4.NFS4_OK, "PUTFH, GETFH");
            Nfs41WireAssert.True(put.resarray![2].opgetfh!.resok4!.@object!.Value!.SequenceEqual(handle), "GETFH after PUTFH must return the same filehandle.");

            byte[] forged = new byte[handle.Length];
            for (int index = 0; index < forged.Length; index++)
            {
                forged[index] = (byte)(handle[index] ^ 0x5A);
            }

            COMPOUND4res bad = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(forged), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.True(
                bad.status == nfsstat4.NFS4ERR_BADHANDLE || bad.status == nfsstat4.NFS4ERR_STALE,
                "A filehandle the server never issued must be NFS4ERR_BADHANDLE or NFS4ERR_STALE (15.1.2.1), got " + bad.status + ".");
            COMPOUND4res empty = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(Array.Empty<byte>())).ConfigureAwait(false);
            Nfs41WireAssert.Final(empty, nfsstat4.NFS4ERR_BADHANDLE, "PUTFH of a zero-length filehandle");

            harness.WriteHostFile("gone.txt", "g");
            byte[] gone = await harness.HandleOfAsync("gone.txt", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove("gone.txt")).ConfigureAwait(false), nfsstat4.NFS4_OK, "REMOVE gone.txt");
            COMPOUND4res stale = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(gone), Nfs41WireOps.GetAttr(NfsV41ComplianceHarness.Words(NfsV41ComplianceHarness.TypeAttribute))).ConfigureAwait(false);
            Nfs41WireAssert.True(stale.status == nfsstat4.NFS4ERR_STALE, "The filehandle of a removed object must be NFS4ERR_STALE (4.2.3), got " + stale.status + ".");
        }

        private static async Task PutRootFhAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res root = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.GetFh(),
                Nfs41WireOps.GetAttr(NfsV41ComplianceHarness.Words(NfsV41ComplianceHarness.TypeAttribute))).ConfigureAwait(false);
            Nfs41WireAssert.Final(root, nfsstat4.NFS4_OK, "PUTROOTFH, GETFH, GETATTR");
            Dictionary<uint, ulong> values = NfsV41ComplianceChecks.Decode(root.resarray![3].opgetattr!.resok4!.obj_attributes!);
            Nfs41WireAssert.True(values[NfsV41ComplianceHarness.TypeAttribute] == (ulong)nfs_ftype4.NF4DIR, "The root is a directory.");
            COMPOUND4res parent = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false);
            Nfs41WireAssert.Final(parent, nfsstat4.NFS4ERR_NOENT, "LOOKUPP at the root");
            byte[] again = await harness.HandleOfAsync(string.Empty, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(again.SequenceEqual(root.resarray[2].opgetfh!.resok4!.@object!.Value!), "PUTROOTFH must set the same root filehandle each time.");
        }

        private static async Task PutPubFhAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await harness.SendAsync(cancellationToken, Nfs41WireOps.Simple(nfs_opnum4.OP_PUTPUBFH), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "PUTPUBFH, GETFH");
            byte[] handle = result.resarray![2].opgetfh!.resok4!.@object!.Value!;
            Nfs41WireAssert.True(handle.Length > 0 && handle.Length <= NfsV41ComplianceChecks.MaximumHandleSize, "The public filehandle must be 1 to NFS4_FHSIZE bytes.");
        }

        private static async Task GetFhAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.MakeHostDirectory("d");
            byte[] first = await harness.HandleOfAsync("d", cancellationToken).ConfigureAwait(false);
            byte[] second = await harness.HandleOfAsync("d", cancellationToken).ConfigureAwait(false);
            byte[] root = await harness.HandleOfAsync(string.Empty, cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(first.Length > 0 && first.Length <= NfsV41ComplianceChecks.MaximumHandleSize, "A filehandle is 1 to NFS4_FHSIZE bytes.");
            Nfs41WireAssert.True(first.SequenceEqual(second), "The filehandle of an object is the same in two requests (persistent or volatile, 4.2).");
            Nfs41WireAssert.True(!first.SequenceEqual(root), "Different objects have different filehandles.");
        }

        private static async Task SaveFhAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.MakeHostDirectory("s");
            byte[] root = await harness.HandleOfAsync(string.Empty, cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH),
                Nfs41WireOps.GetFh(),
                Nfs41WireOps.Lookup("s"),
                Nfs41WireOps.Simple(nfs_opnum4.OP_RESTOREFH),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "SAVEFH sequence");
            Nfs41WireAssert.True(result.resarray![3].opgetfh!.resok4!.@object!.Value!.SequenceEqual(root), "SAVEFH must leave the current filehandle unchanged.");
            Nfs41WireAssert.True(result.resarray[6].opgetfh!.resok4!.@object!.Value!.SequenceEqual(root), "The saved filehandle is the one current at SAVEFH.");
        }

        private static async Task RestoreFhAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.MakeHostDirectory("r");
            byte[] directory = await harness.HandleOfAsync("r", cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(directory),
                Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH),
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Simple(nfs_opnum4.OP_RESTOREFH),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "RESTOREFH sequence");
            Nfs41WireAssert.True(result.resarray![5].opgetfh!.resok4!.@object!.Value!.SequenceEqual(directory), "RESTOREFH must make the saved filehandle current.");
            COMPOUND4res none = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_RESTOREFH)).ConfigureAwait(false);
            Nfs41WireAssert.Final(none, nfsstat4.NFS4ERR_NOFILEHANDLE, "RESTOREFH without a saved filehandle in the COMPOUND");
        }

        private static async Task LookupAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.MakeHostDirectory("dir");
            harness.WriteHostFile("dir/f.txt", "f");
            byte[] root = await harness.HandleOfAsync(string.Empty, cancellationToken).ConfigureAwait(false);
            byte[] file = await harness.HandleOfAsync("dir/f.txt", cancellationToken).ConfigureAwait(false);
            COMPOUND4res link = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateSymbolicLink("ln", "dir")).ConfigureAwait(false);
            Nfs41WireAssert.Final(link, nfsstat4.NFS4_OK, "CREATE symbolic link");

            COMPOUND4res found = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("dir"), Nfs41WireOps.Lookup("f.txt"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(found, nfsstat4.NFS4_OK, "LOOKUP dir, f.txt");
            Nfs41WireAssert.True(found.resarray![4].opgetfh!.resok4!.@object!.Value!.SequenceEqual(file), "LOOKUP must make the named object current.");

            COMPOUND4res missing = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("absent")).ConfigureAwait(false);
            Nfs41WireAssert.Final(missing, nfsstat4.NFS4ERR_NOENT, "LOOKUP of a missing name");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file), Nfs41WireOps.Lookup("x")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "LOOKUP in a regular file");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("ln"), Nfs41WireOps.Lookup("f.txt")).ConfigureAwait(false), nfsstat4.NFS4ERR_SYMLINK, "LOOKUP in a symbolic link (15.1.2.9)");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), NfsV41ComplianceChecks.LookupRaw(Array.Empty<byte>())).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "LOOKUP of a zero-length name");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), NfsV41ComplianceChecks.LookupRaw(new byte[] { 0x61, 0xFF, 0x62 })).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "LOOKUP of a name that is not UTF-8");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup(NfsV41ComplianceChecks.LongName(300))).ConfigureAwait(false), nfsstat4.NFS4ERR_NAMETOOLONG, "LOOKUP of a 300-byte name");

            COMPOUND4res unchanged = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("absent"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.ResultCount(unchanged, 3, "the COMPOUND stops at the failing LOOKUP");
            COMPOUND4res afterError = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.True(afterError.resarray![2].opgetfh!.resok4!.@object!.Value!.SequenceEqual(root), "The root filehandle is unchanged.");
        }

        private static async Task LookupParentAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.MakeHostDirectory("p/q");
            harness.WriteHostFile("p/f.txt", "f");
            byte[] parent = await harness.HandleOfAsync("p", cancellationToken).ConfigureAwait(false);
            byte[] child = await harness.HandleOfAsync("p/q", cancellationToken).ConfigureAwait(false);
            byte[] file = await harness.HandleOfAsync("p/f.txt", cancellationToken).ConfigureAwait(false);
            COMPOUND4res up = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(child), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(up, nfsstat4.NFS4_OK, "LOOKUPP of p/q");
            Nfs41WireAssert.True(up.resarray![3].opgetfh!.resok4!.@object!.Value!.SequenceEqual(parent), "LOOKUPP must make the parent current.");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "LOOKUPP at the root");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file), Nfs41WireOps.Simple(nfs_opnum4.OP_LOOKUPP)).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "LOOKUPP of a regular file");
        }

        private static void CheckFlavors(SECINFO4resok? flavors, string label)
        {
            Nfs41WireAssert.True(flavors?.Value is { Length: > 0 }, label + ": at least one flavor must be listed.");
            bool system = false;
            foreach (secinfo4 flavor in flavors!.Value!)
            {
                system |= flavor.flavor == 1U;
                Nfs41WireAssert.True(flavor.flavor != 6U || flavor.flavor_info is not null, label + ": an RPCSEC_GSS entry carries rpcsec_gss_info.");
            }

            Nfs41WireAssert.True(system, label + ": AUTH_SYS, which the server accepts, must be listed.");
        }

        private static async Task SecInfoAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.WriteHostFile("s.txt", "s");
            byte[] file = await harness.HandleOfAsync("s.txt", cancellationToken).ConfigureAwait(false);
            COMPOUND4res result = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.SecInfo("s.txt")).ConfigureAwait(false);
            Nfs41WireAssert.Final(result, nfsstat4.NFS4_OK, "SECINFO s.txt");
            CheckFlavors(result.resarray![2].opsecinfo!.resok4, "SECINFO");
            COMPOUND4res consumed = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.SecInfo("s.txt"), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(consumed, nfsstat4.NFS4ERR_NOFILEHANDLE, "GETFH after SECINFO (2.6.3.1.1.8: SECINFO consumes the current filehandle)");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.SecInfo("absent")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "SECINFO of a missing name");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file), Nfs41WireOps.SecInfo("x")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "SECINFO in a regular file");
            nfs_argop4 empty = Nfs41WireOps.SecInfo("x");
            empty.opsecinfo!.name = NfsV41ComplianceChecks.RawComponent(Array.Empty<byte>());
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), empty).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "SECINFO of a zero-length name");
        }

        private static async Task SecInfoNoNameAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.MakeHostDirectory("n");
            harness.WriteHostFile("n.txt", "n");
            byte[] directory = await harness.HandleOfAsync("n", cancellationToken).ConfigureAwait(false);
            byte[] file = await harness.HandleOfAsync("n.txt", cancellationToken).ConfigureAwait(false);
            COMPOUND4res current = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(directory), Nfs41WireOps.SecInfoNoName(secinfo_style4.SECINFO_STYLE4_CURRENT_FH)).ConfigureAwait(false);
            Nfs41WireAssert.Final(current, nfsstat4.NFS4_OK, "SECINFO_NO_NAME CURRENT_FH");
            CheckFlavors(current.resarray![2].opsecinfo_no_name!.Value!.resok4, "SECINFO_NO_NAME CURRENT_FH");
            COMPOUND4res parent = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(directory), Nfs41WireOps.SecInfoNoName(secinfo_style4.SECINFO_STYLE4_PARENT)).ConfigureAwait(false);
            Nfs41WireAssert.Final(parent, nfsstat4.NFS4_OK, "SECINFO_NO_NAME PARENT");
            CheckFlavors(parent.resarray![2].opsecinfo_no_name!.Value!.resok4, "SECINFO_NO_NAME PARENT");
            COMPOUND4res consumed = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(directory), Nfs41WireOps.SecInfoNoName(secinfo_style4.SECINFO_STYLE4_CURRENT_FH), Nfs41WireOps.GetFh()).ConfigureAwait(false);
            Nfs41WireAssert.Final(consumed, nfsstat4.NFS4ERR_NOFILEHANDLE, "GETFH after SECINFO_NO_NAME (18.45.3: it consumes the current filehandle)");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.SecInfoNoName(secinfo_style4.SECINFO_STYLE4_PARENT)).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "SECINFO_NO_NAME PARENT at the root");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file), Nfs41WireOps.SecInfoNoName(secinfo_style4.SECINFO_STYLE4_PARENT)).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "SECINFO_NO_NAME PARENT of a regular file");
        }

        private static async Task CreateAsync(CancellationToken cancellationToken)
        {
            await using (NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false))
            {
                harness.WriteHostFile("plain.txt", "p");
                byte[] file = await harness.HandleOfAsync("plain.txt", cancellationToken).ConfigureAwait(false);
                COMPOUND4res created = await harness.SendAsync(
                    cancellationToken,
                    Nfs41WireOps.PutRootFh(),
                    Nfs41WireOps.CreateDirectory("made"),
                    Nfs41WireOps.GetAttr(NfsV41ComplianceHarness.Words(NfsV41ComplianceHarness.TypeAttribute))).ConfigureAwait(false);
                Nfs41WireAssert.Final(created, nfsstat4.NFS4_OK, "CREATE NF4DIR");
                CREATE4resok resok = created.resarray![2].opcreate!.resok4!;
                NfsV41ComplianceChecks.Changed(resok.cinfo, "CREATE");
                Nfs41WireAssert.True(resok.attrset?.Value is not null, "CREATE returns attrset (empty when no attributes were asked for).");
                Nfs41WireAssert.True(NfsV41ComplianceChecks.Decode(created.resarray[3].opgetattr!.resok4!.obj_attributes!)[NfsV41ComplianceHarness.TypeAttribute] == (ulong)nfs_ftype4.NF4DIR, "CREATE makes the new directory current.");
                Nfs41WireAssert.True(System.IO.Directory.Exists(harness.Server.ExportPath("made")), "The directory exists on the host.");

                COMPOUND4res moded = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), ModedDirectory("moded", 0x1C0U)).ConfigureAwait(false);
                Nfs41WireAssert.Final(moded, nfsstat4.NFS4_OK, "CREATE NF4DIR with mode");
                uint[] set = moded.resarray![2].opcreate!.resok4!.attrset!.Value!;
                Nfs41WireAssert.True(set.Length < 2 || (set[1] & ~(1U << 1)) == 0U, "attrset lists only attributes that were asked for.");

                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateDirectory("made")).ConfigureAwait(false), nfsstat4.NFS4ERR_EXIST, "CREATE of an existing name");
                nfs_argop4 regular = Nfs41WireOps.CreateDirectory("regular");
                regular.opcreate!.objtype!.type = nfs_ftype4.NF4REG;
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), regular).ConfigureAwait(false), nfsstat4.NFS4ERR_BADTYPE, "CREATE of NF4REG (18.4.3: OPEN creates regular files)");
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file), Nfs41WireOps.CreateDirectory("x")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "CREATE in a regular file");
                nfs_argop4 empty = Nfs41WireOps.CreateDirectory("x");
                empty.opcreate!.objname = NfsV41ComplianceChecks.RawComponent(Array.Empty<byte>());
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), empty).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "CREATE of a zero-length name");
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateDirectory(NfsV41ComplianceChecks.LongName(300))).ConfigureAwait(false), nfsstat4.NFS4ERR_NAMETOOLONG, "CREATE of a 300-byte name");
            }

            await using (NfsV41ComplianceHarness readOnly = await NfsV41ComplianceHarness.StartAsync(cancellationToken, readOnly: true).ConfigureAwait(false))
            {
                Nfs41WireAssert.Final(await readOnly.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.CreateDirectory("ro")).ConfigureAwait(false), nfsstat4.NFS4ERR_ROFS, "CREATE on a read-only export");
            }
        }

        private static nfs_argop4 ModedDirectory(string name, uint mode)
        {
            nfs_argop4 operation = Nfs41WireOps.CreateDirectory(name);
            operation.opcreate!.createattrs = Nfs41WireOps.ModeAttribute(mode);
            return operation;
        }

        private static async Task RemoveAsync(CancellationToken cancellationToken)
        {
            await using (NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false))
            {
                harness.WriteHostFile("victim.txt", "v");
                harness.WriteHostFile("full/inner.txt", "i");
                byte[] file = await harness.HandleOfAsync("full/inner.txt", cancellationToken).ConfigureAwait(false);
                COMPOUND4res removed = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove("victim.txt")).ConfigureAwait(false);
                Nfs41WireAssert.Final(removed, nfsstat4.NFS4_OK, "REMOVE victim.txt");
                NfsV41ComplianceChecks.Changed(removed.resarray![2].opremove!.resok4!.cinfo, "REMOVE");
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Lookup("victim.txt")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "LOOKUP after REMOVE");
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove("victim.txt")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "REMOVE of a missing name");
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove("full")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTEMPTY, "REMOVE of a non-empty directory");
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file), Nfs41WireOps.Remove("x")).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "REMOVE in a regular file");
                nfs_argop4 empty = Nfs41WireOps.Remove("x");
                empty.opremove!.target = NfsV41ComplianceChecks.RawComponent(Array.Empty<byte>());
                Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), empty).ConfigureAwait(false), nfsstat4.NFS4ERR_INVAL, "REMOVE of a zero-length name");
            }

            await using (NfsV41ComplianceHarness readOnly = await NfsV41ComplianceHarness.StartAsync(cancellationToken, readOnly: true).ConfigureAwait(false))
            {
                readOnly.WriteHostFile("keep.txt", "k");
                Nfs41WireAssert.Final(await readOnly.SendAsync(cancellationToken, Nfs41WireOps.PutRootFh(), Nfs41WireOps.Remove("keep.txt")).ConfigureAwait(false), nfsstat4.NFS4ERR_ROFS, "REMOVE on a read-only export");
            }
        }

        private static async Task RenameAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.WriteHostFile("from/a.txt", "a");
            harness.MakeHostDirectory("to");
            harness.MakeHostDirectory("emptydir");
            harness.WriteHostFile("busy/b.txt", "b");
            harness.WriteHostFile("file.txt", "f");
            byte[] from = await harness.HandleOfAsync("from", cancellationToken).ConfigureAwait(false);
            byte[] to = await harness.HandleOfAsync("to", cancellationToken).ConfigureAwait(false);
            byte[] root = await harness.HandleOfAsync(string.Empty, cancellationToken).ConfigureAwait(false);
            byte[] file = await harness.HandleOfAsync("file.txt", cancellationToken).ConfigureAwait(false);
            COMPOUND4res moved = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(from),
                Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH),
                Nfs41WireOps.PutFh(to),
                Nfs41WireOps.Rename("a.txt", "b.txt")).ConfigureAwait(false);
            Nfs41WireAssert.Final(moved, nfsstat4.NFS4_OK, "RENAME from/a.txt to/b.txt");
            RENAME4resok resok = moved.resarray![4].oprename!.resok4!;
            NfsV41ComplianceChecks.Changed(resok.source_cinfo, "RENAME source");
            NfsV41ComplianceChecks.Changed(resok.target_cinfo, "RENAME target");
            Nfs41WireAssert.True(System.IO.File.Exists(harness.Server.ExportPath("to/b.txt")) && !System.IO.File.Exists(harness.Server.ExportPath("from/a.txt")), "The file moved on the host.");

            Nfs41WireAssert.Final(await Rename(harness, root, root, "absent", "x", cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_NOENT, "RENAME of a missing source");
            Nfs41WireAssert.Final(await Rename(harness, root, root, "emptydir", "file.txt", cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_EXIST, "RENAME of a directory onto a file (18.26.3)");
            COMPOUND4res nonEmpty = await Rename(harness, root, root, "emptydir", "busy", cancellationToken).ConfigureAwait(false);
            Nfs41WireAssert.True(nonEmpty.status == nfsstat4.NFS4ERR_EXIST || nonEmpty.status == nfsstat4.NFS4ERR_NOTEMPTY, "RENAME onto a non-empty directory must be NFS4ERR_EXIST or NFS4ERR_NOTEMPTY (18.26.3), got " + nonEmpty.status + ".");
            Nfs41WireAssert.Final(await Rename(harness, file, root, "x", "y", cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "RENAME with a regular file as the source directory");
            nfs_argop4 empty = Nfs41WireOps.Rename("file.txt", "x");
            empty.oprename!.newname = NfsV41ComplianceChecks.RawComponent(Array.Empty<byte>());
            Nfs41WireAssert.Final(
                await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(root), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.PutFh(root), empty).ConfigureAwait(false),
                nfsstat4.NFS4ERR_INVAL,
                "RENAME to a zero-length name");
        }

        private static Task<COMPOUND4res> Rename(NfsV41ComplianceHarness harness, byte[] source, byte[] target, string oldName, string newName, CancellationToken cancellationToken)
        {
            return harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(source), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.PutFh(target), Nfs41WireOps.Rename(oldName, newName));
        }

        private static async Task LinkAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.WriteHostFile("src.txt", "s");
            harness.MakeHostDirectory("dir");
            byte[] file = await harness.HandleOfAsync("src.txt", cancellationToken).ConfigureAwait(false);
            byte[] directory = await harness.HandleOfAsync("dir", cancellationToken).ConfigureAwait(false);
            byte[] root = await harness.HandleOfAsync(string.Empty, cancellationToken).ConfigureAwait(false);
            COMPOUND4res linked = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutFh(file),
                Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH),
                Nfs41WireOps.PutFh(directory),
                Nfs41WireOps.Link("hard.txt"),
                Nfs41WireOps.Lookup("hard.txt"),
                Nfs41WireOps.GetAttr(NfsV41ComplianceHarness.Words(NumLinksAttribute, NfsV41ComplianceHarness.FileIdAttribute))).ConfigureAwait(false);
            if (linked.status == nfsstat4.NFS4ERR_NOTSUPP)
            {
                throw new InvalidOperationException("LINK is REQUIRED (RFC 8881 Section 17) unless the file system has no hard links; the host file system has them.");
            }

            Nfs41WireAssert.Final(linked, nfsstat4.NFS4_OK, "LINK src.txt dir/hard.txt");
            NfsV41ComplianceChecks.Changed(linked.resarray![4].oplink!.resok4!.cinfo, "LINK");
            Dictionary<uint, ulong> values = NfsV41ComplianceChecks.Decode(linked.resarray[6].opgetattr!.resok4!.obj_attributes!);
            Nfs41WireAssert.True(values[NumLinksAttribute] == 2UL, "numlinks of a file with a second link is 2.");

            Nfs41WireAssert.Final(await LinkFrom(harness, file, directory, "hard.txt", cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_EXIST, "LINK onto an existing name");
            Nfs41WireAssert.Final(await LinkFrom(harness, directory, root, "dirlink", cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_ISDIR, "LINK of a directory");
            Nfs41WireAssert.Final(await LinkFrom(harness, file, file, "x", cancellationToken).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "LINK into a regular file");
            nfs_argop4 empty = Nfs41WireOps.Link("x");
            empty.oplink!.newname = NfsV41ComplianceChecks.RawComponent(Array.Empty<byte>());
            Nfs41WireAssert.Final(
                await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.PutFh(directory), empty).ConfigureAwait(false),
                nfsstat4.NFS4ERR_INVAL,
                "LINK to a zero-length name");
        }

        private static Task<COMPOUND4res> LinkFrom(NfsV41ComplianceHarness harness, byte[] source, byte[] directory, string name, CancellationToken cancellationToken)
        {
            return harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(source), Nfs41WireOps.Simple(nfs_opnum4.OP_SAVEFH), Nfs41WireOps.PutFh(directory), Nfs41WireOps.Link(name));
        }

        private static async Task ReadLinkAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            harness.WriteHostFile("plain.txt", "p");
            byte[] file = await harness.HandleOfAsync("plain.txt", cancellationToken).ConfigureAwait(false);
            COMPOUND4res link = await harness.SendAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.CreateSymbolicLink("sl", "target/path.txt"),
                Nfs41WireOps.Simple(nfs_opnum4.OP_READLINK)).ConfigureAwait(false);
            Nfs41WireAssert.Final(link, nfsstat4.NFS4_OK, "CREATE NF4LNK, READLINK");
            string text = Encoding.UTF8.GetString(link.resarray![3].opreadlink!.resok4!.link!.Value!.Value!.Value!);
            Nfs41WireAssert.True(text == "target/path.txt", "READLINK must return the link text unchanged, got '" + text + "'.");
            COMPOUND4res regular = await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file), Nfs41WireOps.Simple(nfs_opnum4.OP_READLINK)).ConfigureAwait(false);
            Nfs41WireAssert.True(regular.status == nfsstat4.NFS4ERR_INVAL || regular.status == nfsstat4.NFS4ERR_WRONG_TYPE, "READLINK of a regular file must be NFS4ERR_INVAL or NFS4ERR_WRONG_TYPE (18.24.3, 15.1.2.9), got " + regular.status + ".");
        }

        private static async Task ReadDirectoryAsync(CancellationToken cancellationToken)
        {
            await using NfsV41ComplianceHarness harness = await NfsV41ComplianceHarness.StartAsync(cancellationToken).ConfigureAwait(false);
            HashSet<string> expected = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < 40; index++)
            {
                string name = "entry-" + index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
                harness.WriteHostFile("list/" + name, name);
                expected.Add(name);
            }

            byte[] directory = await harness.HandleOfAsync("list", cancellationToken).ConfigureAwait(false);
            byte[] file = await harness.HandleOfAsync("list/entry-00", cancellationToken).ConfigureAwait(false);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            ulong cookie = 0UL;
            byte[] verifier = new byte[8];
            bool eof = false;
            int rounds = 0;
            while (!eof)
            {
                Nfs41WireAssert.True(++rounds < 100, "READDIR must reach eof.");
                COMPOUND4res page = await harness.SendAsync(
                    cancellationToken,
                    Nfs41WireOps.PutFh(directory),
                    Nfs41WireOps.ReadDirectory(cookie, verifier, 1024U, NfsV41ComplianceHarness.Words(NfsV41ComplianceHarness.TypeAttribute, NfsV41ComplianceHarness.FileIdAttribute))).ConfigureAwait(false);
                Nfs41WireAssert.Final(page, nfsstat4.NFS4_OK, "READDIR from cookie " + cookie);
                READDIR4resok resok = page.resarray![2].opreaddir!.resok4!;
                Nfs41WireAssert.True(resok.cookieverf?.Value is { Length: 8 }, "cookieverf is 8 bytes.");
                verifier = resok.cookieverf!.Value!;
                for (entry4? entry = resok.reply!.entries; entry is not null; entry = entry.nextentry)
                {
                    string name = NfsV41ComplianceChecks.Name(entry);
                    Nfs41WireAssert.True(name != "." && name != "..", "READDIR must not return . or .. (18.23.3).");
                    Nfs41WireAssert.True(seen.Add(name), "READDIR returned '" + name + "' twice.");
                    Nfs41WireAssert.True(entry.cookie!.Value > 2UL, "Cookies 0, 1 and 2 are reserved (18.23.3).");
                    Dictionary<uint, ulong> values = NfsV41ComplianceChecks.Decode(entry.attrs!);
                    Nfs41WireAssert.True(values[NfsV41ComplianceHarness.TypeAttribute] == (ulong)nfs_ftype4.NF4REG && values.ContainsKey(NfsV41ComplianceHarness.FileIdAttribute), "Each entry carries the requested type and fileid.");
                    cookie = entry.cookie.Value;
                }

                eof = resok.reply.eof;
            }

            Nfs41WireAssert.True(seen.SetEquals(expected), "READDIR must return every entry of the directory exactly once.");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(file), Nfs41WireOps.ReadDirectory(0UL, new byte[8], 4096U)).ConfigureAwait(false), nfsstat4.NFS4ERR_NOTDIR, "READDIR of a regular file");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(directory), Nfs41WireOps.ReadDirectory(1UL, verifier, 4096U)).ConfigureAwait(false), nfsstat4.NFS4ERR_BAD_COOKIE, "READDIR from reserved cookie 1");
            Nfs41WireAssert.Final(await harness.SendAsync(cancellationToken, Nfs41WireOps.PutFh(directory), Nfs41WireOps.ReadDirectory(0UL, new byte[8], 16U)).ConfigureAwait(false), nfsstat4.NFS4ERR_TOOSMALL, "READDIR with maxcount 16");
        }
    }
}
