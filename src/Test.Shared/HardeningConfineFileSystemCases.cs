namespace Test.Shared
{
    using System;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// <see cref="LocalNfsFileSystem"/> itself, called the way the server calls it, never follows a symbolic link in the
    /// last component of a path or uses one as a directory, so even a handle that reached a link cannot read, write,
    /// create, rename, or remove through it.
    /// </summary>
    internal static class HardeningConfineFileSystemCases
    {
        internal static async Task LocalFileSystemNeverFollowsLinksAsync(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(true, cancellationToken).ConfigureAwait(false);
            HardeningConfineTree tree = HardeningConfineTree.Create(harness);
            LocalNfsFileSystem fileSystem = new LocalNfsFileSystem();
            string export = tree.ExportSource;
            string link = Path.Combine(export, "link");
            string up = Path.Combine(export, "up");
            string canaryLink = Path.Combine(export, "canarylink");

            NfsReadFileResponse read = await fileSystem.ReadFileAsync(new NfsReadFileRequest(canaryLink, 0UL, 4096U, cancellationToken)).ConfigureAwait(false);
            Expect(!read.Found && read.Data.Length == 0, "ReadFileAsync of a symbolic link must not read its target.");
            await fileSystem.WriteFileAsync(new NfsWriteFileRequest(canaryLink, 0UL, Encoding.ASCII.GetBytes("PWNED"), NfsWriteStability.FileSync, cancellationToken)).ConfigureAwait(false);
            await fileSystem.CommitFileAsync(new NfsCommitFileRequest(canaryLink, 0UL, 0U, cancellationToken)).ConfigureAwait(false);
            tree.ExpectCanariesUntouched("WriteFileAsync and CommitFileAsync of a symbolic link");

            NfsLookupPathResponse lookup = await fileSystem.LookupPathAsync(new NfsLookupPathRequest(up, "canary.txt", cancellationToken)).ConfigureAwait(false);
            Expect(!lookup.PathInfo.Exists, "LookupPathAsync under a symbolic link must not find the link target's entries.");
            NfsReadDirectoryResponse listing = await fileSystem.ReadDirectoryAsync(new NfsReadDirectoryRequest(link, cancellationToken)).ConfigureAwait(false);
            Expect(listing.Entries.Count == 0, "ReadDirectoryAsync of a symbolic link to / must list nothing, got " + listing.Entries.Count + " entries.");

            await ExpectRefusedAsync(() => fileSystem.CreatePathAsync(new NfsCreatePathRequest(up, "created.txt", NfsPathKind.File, false, cancellationToken)), "CreatePathAsync of a file under a symbolic link").ConfigureAwait(false);
            await ExpectRefusedAsync(() => fileSystem.CreatePathAsync(new NfsCreatePathRequest(up, "created.txt", NfsPathKind.Directory, false, cancellationToken)), "CreatePathAsync of a directory under a symbolic link").ConfigureAwait(false);
            await ExpectRefusedAsync(() => fileSystem.CreateSymbolicLinkAsync(new NfsCreateSymbolicLinkRequest(up, "created.txt", "/etc/hosts", false, cancellationToken)), "CreateSymbolicLinkAsync under a symbolic link").ConfigureAwait(false);
            await ExpectRefusedAsync(() => fileSystem.DeletePathAsync(new NfsDeletePathRequest(up, "canary.txt", NfsPathKind.File, cancellationToken)), "DeletePathAsync under a symbolic link").ConfigureAwait(false);
            await ExpectRefusedAsync(() => fileSystem.RenamePathAsync(new NfsRenamePathRequest(up, "canary.txt", export, "stolen.txt", NfsPathKind.File, false, cancellationToken)), "RenamePathAsync from under a symbolic link").ConfigureAwait(false);
            await ExpectRefusedAsync(() => fileSystem.RenamePathAsync(new NfsRenamePathRequest(export, "hello.txt", up, "created.txt", NfsPathKind.File, false, cancellationToken)), "RenamePathAsync to under a symbolic link").ConfigureAwait(false);
            // RFC 7530 16.9 and RFC 1813 3.3.15: LINK of a symbolic link gives the link itself a second name, never its
            // target; the new name must be a symbolic link, not a hard link to the canary outside the export.
            NfsCreateHardLinkResponse hardLink = await fileSystem.CreateHardLinkAsync(new NfsCreateHardLinkRequest(canaryLink, export, "hard", cancellationToken)).ConfigureAwait(false);
            FileSystemInfo hardLinkInfo = new FileInfo(Path.Combine(export, "hard"));
            Expect(
                hardLink.LinkPathInfo.Kind == NfsPathKind.SymbolicLink && hardLinkInfo.LinkTarget is not null,
                "CreateHardLinkAsync of a symbolic link must link the symbolic link itself, not its target.");
            File.Delete(Path.Combine(export, "hard"));
            tree.ExpectCanariesUntouched("CreateHardLinkAsync of a symbolic link");
            await ExpectRefusedAsync(() => fileSystem.CreateHardLinkAsync(new NfsCreateHardLinkRequest(Path.Combine(export, "hello.txt"), up, "created.txt", cancellationToken)), "CreateHardLinkAsync to under a symbolic link").ConfigureAwait(false);
            await ExpectRefusedAsync(() => fileSystem.SetAttributesAsync(new NfsSetAttributesRequest(canaryLink, NfsPathKind.SymbolicLink, size: 0UL, cancellationToken: cancellationToken)), "SetAttributesAsync of a size on a symbolic link").ConfigureAwait(false);
            await fileSystem.SetAttributesAsync(new NfsSetAttributesRequest(canaryLink, NfsPathKind.SymbolicLink, mode: 0x1FFU, modificationTimeUtc: DateTimeOffset.UtcNow, accessTimeUtc: DateTimeOffset.UtcNow, cancellationToken: cancellationToken)).ConfigureAwait(false);
            tree.ExpectCanariesUntouched("directory calls under a symbolic link");

            // A name held by a dangling link is an existing entry: creating it never creates the link's target.
            NfsCreatePathResponse create = await fileSystem.CreatePathAsync(new NfsCreatePathRequest(export, "dangling", NfsPathKind.File, false, cancellationToken)).ConfigureAwait(false);
            Expect(!create.CreatedNew, "CreatePathAsync of a name held by a dangling symbolic link must report the existing entry.");
            try
            {
                NfsWriteFileResponse dangling = await fileSystem.WriteFileAsync(new NfsWriteFileRequest(Path.Combine(export, "dangling"), 0UL, Encoding.ASCII.GetBytes("x"), NfsWriteStability.FileSync, cancellationToken)).ConfigureAwait(false);
                Expect(dangling.BytesWritten == 0U, "WriteFileAsync through a dangling symbolic link must write nothing.");
            }
            catch (IOException)
            {
            }

            tree.ExpectCanariesUntouched("calls on a dangling symbolic link");

            // The link itself can be renamed and removed; its target stays.
            await fileSystem.RenamePathAsync(new NfsRenamePathRequest(export, "canarylink", export, "renamed-link", NfsPathKind.SymbolicLink, false, cancellationToken)).ConfigureAwait(false);
            await fileSystem.DeletePathAsync(new NfsDeletePathRequest(export, "renamed-link", NfsPathKind.SymbolicLink, cancellationToken)).ConfigureAwait(false);

            // RFC 8881 18.26: RENAME of a symbolic link to a directory renames the link, not the directory it points to,
            // and is not refused as missing (File.Move follows the link and sees a directory).
            string renamedUp = Path.Combine(export, "renamed-up");
            await ExpectRefusedAsync(() => fileSystem.RenamePathAsync(new NfsRenamePathRequest(export, "up", export, "hello.txt", NfsPathKind.SymbolicLink, false, cancellationToken)), "RenamePathAsync of a symbolic link onto an existing name without replace").ConfigureAwait(false);
            await fileSystem.RenamePathAsync(new NfsRenamePathRequest(export, "up", export, "renamed-up", NfsPathKind.SymbolicLink, false, cancellationToken)).ConfigureAwait(false);
            Expect(
                new DirectoryInfo(renamedUp).LinkTarget is not null && !Directory.Exists(up) && !File.Exists(up),
                "RenamePathAsync of a symbolic link to a directory must rename the link itself.");
            tree.ExpectCanariesUntouched("renaming a symbolic link to a directory");
            await fileSystem.DeletePathAsync(new NfsDeletePathRequest(export, "renamed-up", NfsPathKind.SymbolicLink, cancellationToken)).ConfigureAwait(false);
            Expect(!File.Exists(Path.Combine(export, "renamed-link")) && !Directory.Exists(renamedUp) && !File.Exists(renamedUp), "The symbolic links themselves must be renamed and removed.");
            tree.ExpectCanariesUntouched("renaming and removing symbolic links");
        }

        private static async Task ExpectRefusedAsync<T>(Func<Task<T>> call, string context)
        {
            try
            {
                await call().ConfigureAwait(false);
            }
            catch (IOException)
            {
                return;
            }
            catch (ArgumentException)
            {
                return;
            }
            catch (NotSupportedException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }

            throw new InvalidOperationException(context + " must be refused with an exception.");
        }

        private static void Expect(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
