namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V40.Hosting;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Docker regression case: the Linux kernel NFSv4.0 client against an export served by the built-in
    /// <c>LocalNfsFileSystem</c>, the host most users start from, with paths long enough that a filehandle that
    /// embedded them would exceed NFS4_FHSIZE (128 bytes, RFC 7530 section 4.2.1).
    /// </summary>
    internal static class LocalFileSystemInteropCases
    {
        private const int NfsPort = 21311;
        private const string ContainerPrefix = "onfs-state-";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            DockerInteropEnvironmentProbe probe = DockerInteropEnvironmentProbe.Current;
            return new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(
                    suiteId: LocalFileSystemSuites.SuiteId,
                    caseId: "LinuxV40ClientOnLocalFileSystemDeepPaths",
                    displayName: "Linux kernel NFSv4.0 client on a LocalNfsFileSystem export: open, create, write, read, rename, and unlink at long paths",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skipReason: probe.SkipReason,
                    executeAsync: LinuxV40ClientOnLocalFileSystemDeepPathsAsync),
            };
        }

        private static async Task LinuxV40ClientOnLocalFileSystemDeepPathsAsync(CancellationToken cancellationToken)
        {
            string runId = Guid.NewGuid().ToString("N");
            string scratchRoot = Path.Combine(Path.GetTempPath(), "OpenNFS.Tests", ContainerPrefix + runId);
            string exportRoot = Path.Combine(scratchRoot, "export-with-a-long-enough-name");
            string deepDirectory = Path.Combine(exportRoot, "first-level-directory", "second-level-directory");
            string containerName = ContainerPrefix + "local-" + runId.Substring(0, 12);
            Directory.CreateDirectory(deepDirectory);
            await File.WriteAllTextAsync(Path.Combine(deepDirectory, "existing-file-with-a-long-name.txt"), "existing-content", cancellationToken).ConfigureAwait(false);

            try
            {
                OpenNfsServer server = new OpenNfsServerBuilder()
                    .UseLocalFileSystem()
                    .WithListenerAddress("0.0.0.0")
                    .AddExport("/", exportRoot)
                    .Build();
                await using OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(server, "0.0.0.0", NfsPort);
                await DockerInteropImages.EnsureBuiltAsync(cancellationToken).ConfigureAwait(false);

                string directory = "/mnt/o/first-level-directory/second-level-directory";
                string script = string.Concat(
                    "set -eu; mkdir -p /mnt/o; ",
                    "mount -t nfs4 -o vers=4.0,minorversion=0,port=", NfsPort.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ",soft,timeo=30,retrans=3 host.docker.internal:/ /mnt/o; ",
                    "cat ", directory, "/existing-file-with-a-long-name.txt; echo; ",
                    "python3 -c \"f=open('", directory, "/existing-file-with-a-long-name.txt','r+b'); f.seek(0,2); f.write(b'-appended'); f.close()\"; ",
                    "printf 'created-by-linux' > ", directory, "/created-by-the-linux-kernel-client.txt; ",
                    "mkdir ", directory, "/third-level-directory-created-by-linux; ",
                    "printf 'nested' > ", directory, "/third-level-directory-created-by-linux/nested-file.txt; ",
                    "sync; ",
                    "cat ", directory, "/created-by-the-linux-kernel-client.txt; echo; ",
                    "mv ", directory, "/created-by-the-linux-kernel-client.txt ", directory, "/renamed-by-the-linux-kernel-client.txt; ",
                    "cat ", directory, "/renamed-by-the-linux-kernel-client.txt; echo; ",
                    "rm ", directory, "/third-level-directory-created-by-linux/nested-file.txt; ",
                    "rmdir ", directory, "/third-level-directory-created-by-linux; ",
                    "ls -1 ", directory, "; ",
                    "echo LOCAL-FS-DONE; umount /mnt/o");
                DockerCommandResult result = await DockerCli.RunAsync(
                    new List<string>
                    {
                        "run", "--rm", "--name", containerName, "--privileged",
                        "--add-host", "host.docker.internal:host-gateway",
                        DockerInteropImages.LinuxNfsClientImage, script,
                    },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(3)).ConfigureAwait(false);
                string transcript = " stdout: " + result.StandardOutput.Replace(Environment.NewLine, " | ", StringComparison.Ordinal)
                    + " stderr: " + result.StandardError.Replace(Environment.NewLine, " | ", StringComparison.Ordinal);
                if (result.ExitCode != 0 || !result.StandardOutput.Contains("LOCAL-FS-DONE", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The Linux NFSv4.0 client failed against the LocalNfsFileSystem export." + transcript);
                }

                string existing = await File.ReadAllTextAsync(Path.Combine(deepDirectory, "existing-file-with-a-long-name.txt"), cancellationToken).ConfigureAwait(false);
                string renamed = await File.ReadAllTextAsync(Path.Combine(deepDirectory, "renamed-by-the-linux-kernel-client.txt"), cancellationToken).ConfigureAwait(false);
                if (existing != "existing-content-appended"
                    || renamed != "created-by-linux"
                    || File.Exists(Path.Combine(deepDirectory, "created-by-the-linux-kernel-client.txt"))
                    || Directory.Exists(Path.Combine(deepDirectory, "third-level-directory-created-by-linux")))
                {
                    throw new InvalidOperationException("The host directory does not show the client's writes, rename, and removals." + transcript);
                }

                string longestSource = Path.Combine(deepDirectory, "third-level-directory-created-by-linux", "nested-file.txt");
                if (Encoding.UTF8.GetByteCount(longestSource) <= 128)
                {
                    throw new InvalidOperationException("The case must use a source path longer than NFS4_FHSIZE; the temporary directory is too short: " + longestSource);
                }
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(containerName).ConfigureAwait(false);
                try
                {
                    Directory.Delete(scratchRoot, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
