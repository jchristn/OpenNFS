namespace Test.Shared
{
    using System;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Xdr;
    using OpenNFS.Server;

    /// <summary>
    /// Symbolic links that point out of a <see cref="OpenNFS.Server.FileSystems.LocalNfsFileSystem"/> export: no procedure
    /// or operation through them reads, writes, creates, renames, or removes anything outside the export. LOOKUP does not
    /// follow a symbolic link (RFC 1813 Section 3.3.3, RFC 7530 Section 16.13.5, RFC 8881 Section 18.13.4); a symbolic link
    /// used as a directory is NFS3ERR_NOTDIR or NFS4ERR_SYMLINK / NFS4ERR_NOTDIR; READLINK returns the link text.
    /// </summary>
    internal static class HardeningConfineSymlinkCases
    {
        private static readonly byte[] _Payload = Encoding.ASCII.GetBytes("PWNED");

        internal static async Task V3SymlinksNeverLeaveTheExportAsync(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(true, cancellationToken).ConfigureAwait(false);
            HardeningConfineTree tree = HardeningConfineTree.Create(harness);
            HardeningConfineStatus status = new HardeningConfineStatus();
            byte[] root = harness.RootHandle;

            byte[] link = await LookupAsync(harness, root, "link", cancellationToken).ConfigureAwait(false);
            byte[] up = await LookupAsync(harness, root, "up", cancellationToken).ConfigureAwait(false);
            byte[] canaryLink = await LookupAsync(harness, root, "canarylink", cancellationToken).ConfigureAwait(false);
            byte[] directory = await LookupAsync(harness, root, "dir", cancellationToken).ConfigureAwait(false);
            byte[] hello = await LookupAsync(harness, root, "hello.txt", cancellationToken).ConfigureAwait(false);

            // LOOKUP does not follow a symbolic link: one used as a directory is not a directory (RFC 1813 3.3.3, 2.6).
            byte[]? escaped = await HardeningConfineWire.V3LookupAsync(harness, link, "etc", status, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(escaped is null && status.Value == HardeningConfineWire.Nfs3ErrNotDir, "NFSv3 LOOKUP \"etc\" in a symbolic link to / must be NFS3ERR_NOTDIR, got " + status.Value + ".");
            escaped = await HardeningConfineWire.V3LookupAsync(harness, up, "canary.txt", status, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(escaped is null && status.Value == HardeningConfineWire.Nfs3ErrNotDir, "NFSv3 LOOKUP \"canary.txt\" in a symbolic link to ../outside must be NFS3ERR_NOTDIR, got " + status.Value + ".");

            // ".." is the parent (RFC 1813 3.3.3); at the export root it stays at the root, below it it is the parent.
            ulong? rootId = await HardeningConfineWire.V3FileIdAsync(harness, root, status, cancellationToken).ConfigureAwait(false);
            byte[]? rootParent = await HardeningConfineWire.V3LookupAsync(harness, root, "..", status, cancellationToken).ConfigureAwait(false);
            if (rootParent is not null)
            {
                ulong? rootParentId = await HardeningConfineWire.V3FileIdAsync(harness, rootParent, status, cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.Expect(rootParentId.HasValue && rootParentId == rootId, "NFSv3 LOOKUP \"..\" at the export root must name the export root (fileid " + rootId + "), got fileid " + rootParentId + " (status " + status.Value + ").");
            }
            else
            {
                HardeningConfineWire.ExpectStatus(status.Value, "NFSv3 LOOKUP \"..\" at the export root", HardeningConfineWire.Nfs3ErrNoEnt, 13);
            }

            byte[]? directoryParent = await HardeningConfineWire.V3LookupAsync(harness, directory, "..", status, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(directoryParent is not null, "NFSv3 LOOKUP \"..\" below the export root must succeed, got " + status.Value + ".");
            ulong? directoryParentId = await HardeningConfineWire.V3FileIdAsync(harness, directoryParent!, status, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(directoryParentId == rootId, "NFSv3 LOOKUP \"..\" of dir must name the export root.");
            byte[]? self = await HardeningConfineWire.V3LookupAsync(harness, root, ".", status, cancellationToken).ConfigureAwait(false);
            if (self is not null)
            {
                ulong? selfId = await HardeningConfineWire.V3FileIdAsync(harness, self, status, cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.Expect(selfId == rootId, "NFSv3 LOOKUP \".\" at the export root must name the export root.");
            }

            // READLINK returns the link text; it is the client's to interpret (RFC 1813 3.3.5).
            string? text = await HardeningConfineWire.V3ReadLinkAsync(harness, link, status, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(string.Equals(text, "/", StringComparison.Ordinal), "NFSv3 READLINK of link must return \"/\", got \"" + text + "\" (status " + status.Value + ").");
            text = await HardeningConfineWire.V3ReadLinkAsync(harness, canaryLink, status, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(string.Equals(text, Path.Combine("..", "outside", "canary.txt"), StringComparison.Ordinal), "NFSv3 READLINK of canarylink must return its text, got \"" + text + "\".");

            // READ, WRITE, and SETATTR through a symbolic link's handle never reach the link's target.
            byte[]? data = await HardeningConfineWire.V3ReadAsync(harness, canaryLink, status, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(data is null || Encoding.ASCII.GetString(data).IndexOf("CANARY", StringComparison.Ordinal) < 0, "NFSv3 READ of a symbolic link's handle returned the canary's content.");
            HardeningConfineWire.Expect(status.Value != HardeningConfineWire.Nfs3Ok, "NFSv3 READ of a symbolic link's handle must fail, got NFS3_OK.");
            int write = await HardeningConfineWire.V3StatusAsync(
                harness,
                HardeningConfineWire.Nfs3Write,
                writer =>
                {
                    writer.WriteVariableOpaque(canaryLink);
                    writer.WriteUInt64(0UL);
                    writer.WriteUInt32((uint)_Payload.Length);
                    writer.WriteUInt32(2U);
                    writer.WriteVariableOpaque(_Payload);
                },
                "NFSv3 WRITE of a symbolic link's handle",
                cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(write != HardeningConfineWire.Nfs3Ok, "NFSv3 WRITE of a symbolic link's handle must fail, got NFS3_OK.");
            foreach (string change in new[] { "size", "mode", "mtime" })
            {
                await HardeningConfineWire.V3StatusAsync(
                    harness,
                    HardeningConfineWire.Nfs3Setattr,
                    writer =>
                    {
                        writer.WriteVariableOpaque(canaryLink);
                        HardeningConfineWire.WriteSetAttributes(
                            writer,
                            change == "mode" ? 0x1FFU : null,
                            change == "size" ? 0UL : null,
                            change == "mtime");
                        writer.WriteBoolean(false);
                    },
                    "NFSv3 SETATTR " + change + " of a symbolic link's handle",
                    cancellationToken).ConfigureAwait(false);
                tree.ExpectCanariesUntouched("NFSv3 SETATTR " + change + " of a symbolic link's handle");
            }

            // Directory procedures with a symbolic link as the directory are NFS3ERR_NOTDIR and touch nothing.
            foreach (byte[] linkDirectory in new[] { link, up })
            {
                int create = await HardeningConfineWire.V3StatusAsync(
                    harness,
                    HardeningConfineWire.Nfs3Create,
                    writer =>
                    {
                        writer.WriteVariableOpaque(linkDirectory);
                        writer.WriteString("created.txt");
                        writer.WriteUInt32(0U);
                        HardeningConfineWire.WriteSetAttributes(writer, null, null, false);
                    },
                    "NFSv3 CREATE in a symbolic link",
                    cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(create, "NFSv3 CREATE in a symbolic link", HardeningConfineWire.Nfs3ErrNotDir);

                int mkdir = await HardeningConfineWire.V3StatusAsync(
                    harness,
                    HardeningConfineWire.Nfs3Mkdir,
                    writer =>
                    {
                        writer.WriteVariableOpaque(linkDirectory);
                        writer.WriteString("created.txt");
                        HardeningConfineWire.WriteSetAttributes(writer, null, null, false);
                    },
                    "NFSv3 MKDIR in a symbolic link",
                    cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(mkdir, "NFSv3 MKDIR in a symbolic link", HardeningConfineWire.Nfs3ErrNotDir);

                int symlink = await HardeningConfineWire.V3StatusAsync(
                    harness,
                    HardeningConfineWire.Nfs3Symlink,
                    writer =>
                    {
                        writer.WriteVariableOpaque(linkDirectory);
                        writer.WriteString("created.txt");
                        HardeningConfineWire.WriteSetAttributes(writer, null, null, false);
                        writer.WriteString("/etc/hosts");
                    },
                    "NFSv3 SYMLINK in a symbolic link",
                    cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(symlink, "NFSv3 SYMLINK in a symbolic link", HardeningConfineWire.Nfs3ErrNotDir);

                int remove = await HardeningConfineWire.V3StatusAsync(
                    harness,
                    HardeningConfineWire.Nfs3Remove,
                    writer =>
                    {
                        writer.WriteVariableOpaque(linkDirectory);
                        writer.WriteString("canary.txt");
                    },
                    "NFSv3 REMOVE in a symbolic link",
                    cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(remove, "NFSv3 REMOVE in a symbolic link", HardeningConfineWire.Nfs3ErrNotDir);

                int renameOut = await HardeningConfineWire.V3StatusAsync(
                    harness,
                    HardeningConfineWire.Nfs3Rename,
                    writer =>
                    {
                        writer.WriteVariableOpaque(linkDirectory);
                        writer.WriteString("canary.txt");
                        writer.WriteVariableOpaque(root);
                        writer.WriteString("stolen.txt");
                    },
                    "NFSv3 RENAME from a symbolic link",
                    cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(renameOut, "NFSv3 RENAME from a symbolic link", HardeningConfineWire.Nfs3ErrNotDir);

                int renameIn = await HardeningConfineWire.V3StatusAsync(
                    harness,
                    HardeningConfineWire.Nfs3Rename,
                    writer =>
                    {
                        writer.WriteVariableOpaque(root);
                        writer.WriteString("hello.txt");
                        writer.WriteVariableOpaque(linkDirectory);
                        writer.WriteString("created.txt");
                    },
                    "NFSv3 RENAME into a symbolic link",
                    cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(renameIn, "NFSv3 RENAME into a symbolic link", HardeningConfineWire.Nfs3ErrNotDir);

                int linkInto = await HardeningConfineWire.V3StatusAsync(
                    harness,
                    HardeningConfineWire.Nfs3Link,
                    writer =>
                    {
                        writer.WriteVariableOpaque(hello);
                        writer.WriteVariableOpaque(linkDirectory);
                        writer.WriteString("created.txt");
                    },
                    "NFSv3 LINK into a symbolic link",
                    cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(linkInto, "NFSv3 LINK into a symbolic link", HardeningConfineWire.Nfs3ErrNotDir);

                int readdir = await HardeningConfineWire.V3StatusAsync(
                    harness,
                    HardeningConfineWire.Nfs3Readdir,
                    writer =>
                    {
                        writer.WriteVariableOpaque(linkDirectory);
                        writer.WriteUInt64(0UL);
                        writer.WriteFixedOpaque(new byte[8]);
                        writer.WriteUInt32(8192U);
                    },
                    "NFSv3 READDIR of a symbolic link",
                    cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(readdir, "NFSv3 READDIR of a symbolic link", HardeningConfineWire.Nfs3ErrNotDir);
                tree.ExpectCanariesUntouched("NFSv3 directory procedures in a symbolic link");
            }

            // A hard link of a symbolic link never gives the link's target a second name (link(2) follows on macOS).
            await HardeningConfineWire.V3StatusAsync(
                harness,
                HardeningConfineWire.Nfs3Link,
                writer =>
                {
                    writer.WriteVariableOpaque(canaryLink);
                    writer.WriteVariableOpaque(root);
                    writer.WriteString("hard");
                },
                "NFSv3 LINK of a symbolic link",
                cancellationToken).ConfigureAwait(false);
            tree.ExpectCanariesUntouched("NFSv3 LINK of a symbolic link");

            // CREATE of a name held by a dangling symbolic link never creates the link's target.
            foreach (uint mode in new[] { 0U, 1U })
            {
                int create = await HardeningConfineWire.V3StatusAsync(
                    harness,
                    HardeningConfineWire.Nfs3Create,
                    writer =>
                    {
                        writer.WriteVariableOpaque(root);
                        writer.WriteString("dangling");
                        writer.WriteUInt32(mode);
                        HardeningConfineWire.WriteSetAttributes(writer, null, mode == 0U ? 0UL : null, false);
                    },
                    "NFSv3 CREATE over a dangling symbolic link",
                    cancellationToken).ConfigureAwait(false);
                if (mode == 1U)
                {
                    HardeningConfineWire.ExpectStatus(create, "NFSv3 GUARDED CREATE over a dangling symbolic link", HardeningConfineWire.Nfs3ErrExist);
                }

                tree.ExpectCanariesUntouched("NFSv3 CREATE over a dangling symbolic link (mode " + mode + ")");
            }

            // REMOVE and RENAME of the link itself act on the link, never on its target.
            int renameLink = await HardeningConfineWire.V3StatusAsync(
                harness,
                HardeningConfineWire.Nfs3Rename,
                writer =>
                {
                    writer.WriteVariableOpaque(root);
                    writer.WriteString("canarylink");
                    writer.WriteVariableOpaque(directory);
                    writer.WriteString("moved-link");
                },
                "NFSv3 RENAME of a symbolic link",
                cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.ExpectStatus(renameLink, "NFSv3 RENAME of a symbolic link", HardeningConfineWire.Nfs3Ok);
            HardeningConfineWire.Expect(new FileInfo(Path.Combine(tree.ExportSource, "dir", "moved-link")).LinkTarget is not null, "RENAME must move the symbolic link itself.");
            int removeLink = await HardeningConfineWire.V3StatusAsync(
                harness,
                HardeningConfineWire.Nfs3Remove,
                writer =>
                {
                    writer.WriteVariableOpaque(directory);
                    writer.WriteString("moved-link");
                },
                "NFSv3 REMOVE of a symbolic link",
                cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.ExpectStatus(removeLink, "NFSv3 REMOVE of a symbolic link", HardeningConfineWire.Nfs3Ok);
            tree.ExpectCanariesUntouched("NFSv3 symbolic-link cases");
        }

        internal static Task V40SymlinksNeverLeaveTheExportAsync(CancellationToken cancellationToken)
        {
            return V4SymlinksNeverLeaveTheExportAsync(0U, cancellationToken);
        }

        internal static Task V41SymlinksNeverLeaveTheExportAsync(CancellationToken cancellationToken)
        {
            return V4SymlinksNeverLeaveTheExportAsync(1U, cancellationToken);
        }

        internal static async Task V42SymlinksNeverLeaveTheExportAsync(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(true, cancellationToken).ConfigureAwait(false);
            HardeningConfineTree tree = HardeningConfineTree.Create(harness);
            HardeningDecodeCompoundSession session = await HardeningDecodeCompoundSession.CreateAsync(harness, 2U, cancellationToken).ConfigureAwait(false);
            byte[] link = await LookupAsync(harness, harness.RootHandle, "link", cancellationToken).ConfigureAwait(false);
            byte[] up = await LookupAsync(harness, harness.RootHandle, "up", cancellationToken).ConfigureAwait(false);
            byte[] canaryLink = await LookupAsync(harness, harness.RootHandle, "canarylink", cancellationToken).ConfigureAwait(false);

            foreach (byte[] linkDirectory in new[] { link, up })
            {
                HardeningDecodeCompoundReply reply = await HardeningConfineWire.V4Async(session, "NFSv4.2 LOOKUP in a symbolic link", cancellationToken, HardeningConfineWire.PutFh(linkDirectory), HardeningConfineWire.Lookup("canary.txt")).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, reply, 1), "NFSv4.2 LOOKUP in a symbolic link (RFC 8881 18.13.4)", HardeningConfineWire.Nfs4ErrSymlink, HardeningConfineWire.Nfs4ErrNotDir);
            }

            HardeningDecodeCompoundReply dots = await HardeningConfineWire.V4Async(session, "NFSv4.2 LOOKUP \"..\"", cancellationToken, HardeningConfineWire.PutFh(harness.RootHandle), HardeningConfineWire.Lookup("..")).ConfigureAwait(false);
            HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, dots, 1), "NFSv4.2 LOOKUP \"..\" (RFC 8881 14.5)", HardeningConfineWire.Nfs4ErrBadName, HardeningConfineWire.Nfs4ErrNoEnt);
            HardeningDecodeCompoundReply read = await HardeningConfineWire.V4Async(session, "NFSv4.2 READ_PLUS of a symbolic link", cancellationToken, HardeningConfineWire.PutFh(canaryLink), HardeningConfineWire.ReadPlusAnonymous()).ConfigureAwait(false);
            HardeningConfineWire.Expect(HardeningConfineWire.StatusOf(session, read, 1) != HardeningConfineWire.Nfs4Ok, "NFSv4.2 READ_PLUS of a symbolic link's handle must fail.");
            tree.ExpectCanariesUntouched("NFSv4.2 symbolic-link cases");
        }

        private static async Task V4SymlinksNeverLeaveTheExportAsync(uint minorVersion, CancellationToken cancellationToken)
        {
            string name = "NFSv4." + minorVersion;
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(true, cancellationToken).ConfigureAwait(false);
            HardeningConfineTree tree = HardeningConfineTree.Create(harness);
            HardeningDecodeCompoundSession session = await HardeningDecodeCompoundSession.CreateAsync(harness, minorVersion, cancellationToken).ConfigureAwait(false);
            if (minorVersion > 0U)
            {
                // A client that reclaims nothing ends its grace period before its first OPEN (RFC 8881 18.51.3).
                HardeningDecodeCompoundReply reclaimed = await HardeningConfineWire.V4Async(session, "RECLAIM_COMPLETE", cancellationToken, HardeningConfineWire.ReclaimComplete()).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, reclaimed, 0), "RECLAIM_COMPLETE", HardeningConfineWire.Nfs4Ok);
            }

            byte[] root = harness.RootHandle;
            byte[] link = await V4LookupAsync(session, root, "link", cancellationToken).ConfigureAwait(false);
            byte[] up = await V4LookupAsync(session, root, "up", cancellationToken).ConfigureAwait(false);
            byte[] canaryLink = await V4LookupAsync(session, root, "canarylink", cancellationToken).ConfigureAwait(false);

            // LOOKUP does not follow symbolic links; one as the current filehandle is NFS4ERR_SYMLINK (RFC 7530 16.13.5,
            // RFC 8881 18.13.4).
            foreach (byte[] linkDirectory in new[] { link, up })
            {
                HardeningDecodeCompoundReply lookup = await HardeningConfineWire.V4Async(session, name + " LOOKUP in a symbolic link", cancellationToken, HardeningConfineWire.PutFh(linkDirectory), HardeningConfineWire.Lookup("etc")).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, lookup, 1), name + " LOOKUP in a symbolic link", HardeningConfineWire.Nfs4ErrSymlink, HardeningConfineWire.Nfs4ErrNotDir);

                HardeningDecodeCompoundReply create = await HardeningConfineWire.V4Async(session, name + " CREATE in a symbolic link", cancellationToken, HardeningConfineWire.PutFh(linkDirectory), HardeningConfineWire.CreateDirectory("created.txt")).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, create, 1), name + " CREATE in a symbolic link", HardeningConfineWire.Nfs4ErrSymlink, HardeningConfineWire.Nfs4ErrNotDir);

                HardeningDecodeCompoundReply remove = await HardeningConfineWire.V4Async(session, name + " REMOVE in a symbolic link", cancellationToken, HardeningConfineWire.PutFh(linkDirectory), HardeningConfineWire.Remove("canary.txt")).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, remove, 1), name + " REMOVE in a symbolic link", HardeningConfineWire.Nfs4ErrSymlink, HardeningConfineWire.Nfs4ErrNotDir);

                HardeningDecodeCompoundReply renameOut = await HardeningConfineWire.V4Async(session, name + " RENAME from a symbolic link", cancellationToken, HardeningConfineWire.PutFh(linkDirectory), HardeningConfineWire.SaveFh(), HardeningConfineWire.PutFh(root), HardeningConfineWire.Rename("canary.txt", "stolen.txt")).ConfigureAwait(false);
                HardeningConfineWire.Expect(HardeningConfineWire.StatusOf(session, renameOut, 3) is int renameOutStatus && renameOutStatus != HardeningConfineWire.Nfs4Ok, name + " RENAME from a symbolic link must fail.");

                HardeningDecodeCompoundReply renameIn = await HardeningConfineWire.V4Async(session, name + " RENAME into a symbolic link", cancellationToken, HardeningConfineWire.PutFh(root), HardeningConfineWire.SaveFh(), HardeningConfineWire.PutFh(linkDirectory), HardeningConfineWire.Rename("hello.txt", "created.txt")).ConfigureAwait(false);
                HardeningConfineWire.Expect(HardeningConfineWire.StatusOf(session, renameIn, 3) is int renameInStatus && renameInStatus != HardeningConfineWire.Nfs4Ok, name + " RENAME into a symbolic link must fail.");

                byte[] hello = await V4LookupAsync(session, root, "hello.txt", cancellationToken).ConfigureAwait(false);
                HardeningDecodeCompoundReply linkInto = await HardeningConfineWire.V4Async(session, name + " LINK into a symbolic link", cancellationToken, HardeningConfineWire.PutFh(hello), HardeningConfineWire.SaveFh(), HardeningConfineWire.PutFh(linkDirectory), HardeningConfineWire.Link("created.txt")).ConfigureAwait(false);
                HardeningConfineWire.Expect(HardeningConfineWire.StatusOf(session, linkInto, 3) is int linkStatus && linkStatus != HardeningConfineWire.Nfs4Ok, name + " LINK into a symbolic link must fail.");

                HardeningDecodeCompoundReply readdir = await HardeningConfineWire.V4Async(session, name + " READDIR of a symbolic link", cancellationToken, HardeningConfineWire.PutFh(linkDirectory), HardeningConfineWire.ReadDir()).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, readdir, 1), name + " READDIR of a symbolic link", HardeningConfineWire.Nfs4ErrSymlink, HardeningConfineWire.Nfs4ErrNotDir);

                HardeningDecodeCompoundReply open = await HardeningConfineWire.V4Async(session, name + " OPEN in a symbolic link", cancellationToken, HardeningConfineWire.PutFh(linkDirectory), HardeningConfineWire.Open("canary.txt", create: true, clientId: 1UL)).ConfigureAwait(false);
                HardeningConfineWire.Expect(HardeningConfineWire.StatusOf(session, open, 1) is int openStatus && openStatus != HardeningConfineWire.Nfs4Ok, name + " OPEN in a symbolic link must fail.");
                tree.ExpectCanariesUntouched(name + " directory operations in a symbolic link");
            }

            // "." and ".." have no special meaning in NFSv4 LOOKUP; the server may refuse them with NFS4ERR_BADNAME
            // (RFC 7530 12.7, RFC 8881 14.5), and must never step out of the export with them.
            foreach (string dots in new[] { "..", "." })
            {
                HardeningDecodeCompoundReply lookup = await HardeningConfineWire.V4Async(session, name + " LOOKUP \"" + dots + "\"", cancellationToken, HardeningConfineWire.PutFh(root), HardeningConfineWire.Lookup(dots)).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, lookup, 1), name + " LOOKUP \"" + dots + "\"", HardeningConfineWire.Nfs4ErrBadName, HardeningConfineWire.Nfs4ErrNoEnt);
            }

            // READLINK returns the link text.
            HardeningDecodeCompoundReply readLink = await HardeningConfineWire.V4Async(session, name + " READLINK", cancellationToken, HardeningConfineWire.PutFh(canaryLink), HardeningConfineWire.ReadLink()).ConfigureAwait(false);
            HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, readLink, 1), name + " READLINK", HardeningConfineWire.Nfs4Ok);
            string text = Encoding.UTF8.GetString(HardeningConfineWire.BodyOf(session, readLink, 1).ReadVariableOpaque());
            HardeningConfineWire.Expect(string.Equals(text, Path.Combine("..", "outside", "canary.txt"), StringComparison.Ordinal), name + " READLINK must return the link text, got \"" + text + "\".");

            // READ, WRITE, and SETATTR through a symbolic link's handle never reach its target (NFS4ERR_SYMLINK or
            // another error, RFC 8881 Table 14).
            HardeningDecodeCompoundReply read = await HardeningConfineWire.V4Async(session, name + " READ of a symbolic link", cancellationToken, HardeningConfineWire.PutFh(canaryLink), HardeningConfineWire.ReadAnonymous()).ConfigureAwait(false);
            HardeningConfineWire.Expect(HardeningConfineWire.StatusOf(session, read, 1) is int readStatus && readStatus != HardeningConfineWire.Nfs4Ok, name + " READ of a symbolic link's handle must fail.");
            HardeningDecodeCompoundReply write = await HardeningConfineWire.V4Async(session, name + " WRITE of a symbolic link", cancellationToken, HardeningConfineWire.PutFh(canaryLink), HardeningConfineWire.WriteAnonymous(_Payload)).ConfigureAwait(false);
            HardeningConfineWire.Expect(HardeningConfineWire.StatusOf(session, write, 1) is int writeStatus && writeStatus != HardeningConfineWire.Nfs4Ok, name + " WRITE of a symbolic link's handle must fail.");
            await HardeningConfineWire.V4Async(session, name + " SETATTR size of a symbolic link", cancellationToken, HardeningConfineWire.PutFh(canaryLink), HardeningConfineWire.SetAttrSizeZero()).ConfigureAwait(false);

            // OPEN of a symbolic link is NFS4ERR_SYMLINK (RFC 7530 16.16.5, RFC 8881 18.16.4); OPEN with create of a name
            // held by a dangling link never creates the link's target.
            HardeningDecodeCompoundReply openLink = await HardeningConfineWire.V4Async(session, name + " OPEN of a symbolic link", cancellationToken, HardeningConfineWire.PutFh(root), HardeningConfineWire.Open("canarylink", create: false, clientId: 1UL)).ConfigureAwait(false);
            HardeningConfineWire.Expect(HardeningConfineWire.StatusOf(session, openLink, 1) is int openLinkStatus && openLinkStatus != HardeningConfineWire.Nfs4Ok, name + " OPEN of a symbolic link must fail.");
            if (minorVersion > 0U)
            {
                HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, openLink, 1), name + " OPEN of a symbolic link (RFC 8881 18.16.4)", HardeningConfineWire.Nfs4ErrSymlink);
            }

            HardeningDecodeCompoundReply openDangling = await HardeningConfineWire.V4Async(session, name + " OPEN create over a dangling symbolic link", cancellationToken, HardeningConfineWire.PutFh(root), HardeningConfineWire.Open("dangling", create: true, clientId: 1UL)).ConfigureAwait(false);
            HardeningConfineWire.Expect(HardeningConfineWire.StatusOf(session, openDangling, 1) is int danglingStatus && danglingStatus != HardeningConfineWire.Nfs4Ok, name + " OPEN create over a dangling symbolic link must fail.");
            tree.ExpectCanariesUntouched(name + " symbolic-link cases");
        }

        private static async Task<byte[]> LookupAsync(HardeningDecodeHarness harness, byte[] directory, string name, CancellationToken cancellationToken)
        {
            HardeningConfineStatus status = new HardeningConfineStatus();
            byte[]? handle = await HardeningConfineWire.V3LookupAsync(harness, directory, name, status, cancellationToken).ConfigureAwait(false);
            return handle ?? throw new InvalidOperationException("NFSv3 LOOKUP \"" + name + "\" must succeed, got " + status.Value + ".");
        }

        private static async Task<byte[]> V4LookupAsync(HardeningDecodeCompoundSession session, byte[] directory, string name, CancellationToken cancellationToken)
        {
            HardeningDecodeCompoundReply reply = await HardeningConfineWire.V4Async(session, "LOOKUP " + name, cancellationToken, HardeningConfineWire.PutFh(directory), HardeningConfineWire.Lookup(name), HardeningConfineWire.GetFh()).ConfigureAwait(false);
            HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, reply, 2), session.Name + " LOOKUP \"" + name + "\" then GETFH", HardeningConfineWire.Nfs4Ok);
            return HardeningConfineWire.ReadHandle(HardeningConfineWire.BodyOf(session, reply, 2));
        }
    }
}
