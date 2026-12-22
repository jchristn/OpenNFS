namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V3.Hosting;
    using OpenNFS.Protocol.V40.Hosting;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.NfsSeamSupport;

    /// <summary>
    /// Linux kernel client cases against the opaque-identity reference host: a uid 1000 WRITE is refused by the host while
    /// uid 0 succeeds, a 5,000-entry paged directory lists completely with <c>ls</c> and <c>find</c>, and a file kept open
    /// across renames of itself and its parent stays writable. Containers are named <c>onfs-seam-*</c>.
    /// </summary>
    internal static class NfsSeamLinuxCases
    {
        private const string ContainerPrefix = "onfs-seam-";
        private static readonly TimeSpan ContainerTimeout = TimeSpan.FromMinutes(4);

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases(DockerInteropEnvironmentProbe probe)
        {
            return new TestCaseDescriptor[]
            {
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "LinuxKernelClientV3CallerPagingRename",
                    displayName: "Linux kernel NFSv3 client: uid 1000 WRITE denied and uid 0 allowed by the host, 5,000-entry ls/find, writes after renames",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skip: !probe.IsAvailable,
                    skipReason: probe.SkipReason,
                    executeAsync: ExecuteV3Async),
                new TestCaseDescriptor(
                    suiteId: SuiteId,
                    caseId: "LinuxKernelClientV40CallerPagingRename",
                    displayName: "Linux kernel NFSv4.0 client: uid 1000 WRITE denied and uid 0 allowed by the host, 5,000-entry ls/find, open file survives renames",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skip: !probe.IsAvailable,
                    skipReason: probe.SkipReason,
                    executeAsync: ExecuteV40Async),
            };
        }

        private static async Task ExecuteV3Async(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = CreateFileSystem(out string targetId);
            int mountPort = ReservePort();
            int nfsPort = ReservePort();
            await using OpenNfsTcpServerHost host = OpenNfsTcpServerHost.Start(
                CreateServer(fileSystem, OpaqueIdentityReferenceFileSystem.RootId), "0.0.0.0", mountPort, nfsPort, nlmPort: 0, nsmPort: 0);
            string mount = "mount -t nfs -o vers=3,proto=tcp,mountproto=tcp,port=" + nfsPort + ",mountport=" + mountPort
                + ",nolock,soft,timeo=30,retrans=2 host.docker.internal:/ /mnt/s";
            DockerCommandResult result = await RunScriptAsync(CreateScript(mount), cancellationToken).ConfigureAwait(false);
            Verify(result, fileSystem, targetId);
        }

        private static async Task ExecuteV40Async(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = CreateFileSystem(out string targetId);
            int nfsPort = ReservePort();
            await using OpenNfsTcpNfs40ServerHost host = OpenNfsTcpNfs40ServerHost.Start(
                CreateServer(fileSystem, OpaqueIdentityReferenceFileSystem.RootId), "0.0.0.0", nfsPort);
            string mount = "mount -t nfs4 -o vers=4.0,minorversion=0,port=" + nfsPort + ",soft,timeo=30,retrans=2 host.docker.internal:/ /mnt/s";
            DockerCommandResult result = await RunScriptAsync(CreateScript(mount), cancellationToken).ConfigureAwait(false);
            Verify(result, fileSystem, targetId);
        }

        private static OpaqueIdentityReferenceFileSystem CreateFileSystem(out string targetId)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            targetId = fileSystem.Seed(OpaqueIdentityReferenceFileSystem.RootId, "target.txt", NfsPathKind.File, Encoding.ASCII.GetBytes("--------"));
            NfsSeamPagingCases.SeedLargeDirectory(fileSystem, "big");
            return fileSystem;
        }

        private static string CreateScript(string mountCommand)
        {
            return string.Join(
                "\n",
                "set -u",
                "mkdir -p /mnt/s",
                mountCommand + " || { echo MOUNT_FAILED; exit 2; }",
                "adduser -D -u 1000 u1000 >/dev/null 2>&1",
                "if printf root-ok | dd of=/mnt/s/target.txt conv=notrunc,fsync 2>/tmp/root.err; then echo ROOT_WRITE_OK; else echo ROOT_WRITE_FAILED; cat /tmp/root.err; fi",
                "if su -s /bin/sh u1000 -c 'printf denied | dd of=/mnt/s/target.txt conv=notrunc,fsync' 2>/tmp/user.err; then echo UID1000_WRITE_OK; else echo UID1000_WRITE_DENIED; cat /tmp/user.err; fi",
                "echo LS_COUNT=$(ls /mnt/s/big | wc -l)",
                "echo FIND_COUNT=$(find /mnt/s/big -type f | wc -l)",
                "mkdir /mnt/s/d && printf one > /mnt/s/d/f",
                "exec 3>>/mnt/s/d/f",
                "mv /mnt/s/d/f /mnt/s/d/g && mv /mnt/s/d /mnt/s/e && echo RENAMES_OK",
                "printf two >&3",
                "exec 3>&-",
                "echo RENAMED_CONTENT=$(cat /mnt/s/e/g)",
                "umount /mnt/s || umount -l /mnt/s",
                "echo SCRIPT_DONE");
        }

        private static async Task<DockerCommandResult> RunScriptAsync(string script, CancellationToken cancellationToken)
        {
            await DockerInteropImages.EnsureBuiltAsync(cancellationToken).ConfigureAwait(false);
            string containerName = ContainerPrefix + Guid.NewGuid().ToString("N");
            try
            {
                return await DockerCli.RunAsync(
                    new List<string>
                    {
                        "run",
                        "--name",
                        containerName,
                        "--privileged",
                        "--add-host",
                        "host.docker.internal:host-gateway",
                        DockerInteropImages.LinuxNfsClientImage,
                        script,
                    },
                    cancellationToken,
                    ContainerTimeout).ConfigureAwait(false);
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(containerName).ConfigureAwait(false);
            }
        }

        private static void Verify(DockerCommandResult result, OpaqueIdentityReferenceFileSystem fileSystem, string targetId)
        {
            string output = result.StandardOutput;
            string details = Environment.NewLine + "stdout:" + Environment.NewLine + output + Environment.NewLine + "stderr:" + Environment.NewLine + result.StandardError;
            Require(output.Contains("SCRIPT_DONE", StringComparison.Ordinal), "The Linux client script did not complete." + details);
            Require(output.Contains("ROOT_WRITE_OK", StringComparison.Ordinal), "Expected the uid 0 write to succeed." + details);
            Require(output.Contains("UID1000_WRITE_DENIED", StringComparison.Ordinal), "Expected the uid 1000 write to fail." + details);
            Require(output.Contains("LS_COUNT=" + NfsSeamPagingCases.LargeDirectoryEntryCount, StringComparison.Ordinal), "Expected ls to list every entry of the paged directory." + details);
            Require(output.Contains("FIND_COUNT=" + NfsSeamPagingCases.LargeDirectoryEntryCount, StringComparison.Ordinal), "Expected find to count every entry of the paged directory." + details);
            Require(output.Contains("RENAMES_OK", StringComparison.Ordinal) && output.Contains("RENAMED_CONTENT=onetwo", StringComparison.Ordinal), "Expected a write through a descriptor held across renames to land in the renamed file." + details);

            string targetText = Encoding.ASCII.GetString(fileSystem.GetData(targetId)!);
            Require(targetText.StartsWith("root-ok", StringComparison.Ordinal) && !targetText.Contains("denied", StringComparison.Ordinal), "Expected only the uid 0 write to reach the host, found '" + targetText + "'." + details);
            IReadOnlyList<NfsCallerContext?> callers = fileSystem.WriteCallers;
            Require(callers.Any(static caller => caller?.Uid == 1000U) && callers.Any(static caller => caller?.Uid == 0U), "Expected the host to see WRITE requests from both uid 0 and uid 1000." + details);
            RequireNoPathParsing(fileSystem);
        }
    }
}
