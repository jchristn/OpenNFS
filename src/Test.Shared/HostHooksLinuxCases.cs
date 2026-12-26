namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// What a Linux kernel client does with the statuses, rights and owners a host chooses. Containers are named
    /// <c>onfs-hooks-*</c>.
    /// </summary>
    internal static class HostHooksLinuxCases
    {
        private const string ContainerPrefix = "onfs-hooks-";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases(string suiteId, DockerInteropEnvironmentProbe probe)
        {
            return new[] { "3", "4.0", "4.1" }
                .Select(version => new TestCaseDescriptor(
                    suiteId: suiteId,
                    caseId: "LinuxKernelClientV" + version.Replace(".", string.Empty, StringComparison.Ordinal),
                    displayName: "Linux kernel NFSv" + version + " client: waits and repeats on try again later, EPERM and EACCES apart, access checks, owner",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skipReason: probe.SkipReason,
                    executeAsync: token => ExecuteAsync(version, token)))
                .ToArray();
        }

        private static async Task ExecuteAsync(string version, CancellationToken cancellationToken)
        {
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(cancellationToken).ConfigureAwait(false);
            HookedLocalFileSystem host = fixture.FileSystem;
            host.Uid = 1000U;
            host.Gid = 1001U;
            int writes = 0;
            int creates = 0;
            host.Fail = name => name switch
            {
                // Two refusals each, then the call works.
                "write_file" => Interlocked.Increment(ref writes) <= 2 ? new NfsTryAgainLaterException() : null,
                "create_path" => Interlocked.Increment(ref creates) <= 2 ? new NfsTryAgainLaterException() : null,
                "delete_path" => new NfsNotPermittedException(),
                "rename_path" => new UnauthorizedAccessException(),
                _ => null,
            };
            host.RightsOf = request => request.SourcePath.EndsWith("other.txt", StringComparison.Ordinal)
                ? NfsAccessRights.None
                : (NfsAccessRights)0x3F;

            OpenNfsServerApplicationOptions options = new OpenNfsServerApplicationOptions
            {
                ListenerAddress = "0.0.0.0",
                EnableNfsV3 = version == "3",
                EnableNfs40 = version == "4.0",
                EnableNfs41 = version == "4.1",
                MountPort = NfsSeamSupport.ReservePort(),
                NfsPort = NfsSeamSupport.ReservePort(),
                Nfs40Port = NfsSeamSupport.ReservePort(),
                Nfs41Port = NfsSeamSupport.ReservePort(),
                Nfs41GracePeriodSeconds = 0,
            };
            await using OpenNfsServerApplication application = new OpenNfsServerApplication(fixture.Server, options);
            await application.StartAsync(cancellationToken).ConfigureAwait(false);
            string mountOptions = version switch
            {
                "3" => "vers=3,proto=tcp,mountproto=tcp,nolock,port=" + options.NfsPort + ",mountport=" + options.MountPort,
                "4.0" => "vers=4.0,port=" + options.Nfs40Port,
                _ => "vers=4.1,port=" + options.Nfs41Port,
            };
            string script = string.Join(
                "\n",
                "set -u",
                "mkdir -p /mnt/s",
                "mount -t nfs -o " + mountOptions + " host.docker.internal:/ /mnt/s || { echo MOUNT_FAILED; exit 2; }",
                "echo OWNER=$(stat -c %u:%g /mnt/s/file.txt)",
                "S=$(date +%s); mkdir /mnt/s/made && echo MKDIR_OK after $(($(date +%s) - S)) s",
                "S=$(date +%s); printf hello | dd of=/mnt/s/file.txt conv=notrunc,fsync 2>/dev/null && echo WRITE_OK after $(($(date +%s) - S)) s",
                "rm -f /mnt/s/file.txt 2>&1 | sed 's/^/RM: /'",
                "mv /mnt/s/file.txt /mnt/s/moved.txt 2>&1 | sed 's/^/MV: /'",
                "adduser -D -u 1000 u1000 >/dev/null 2>&1",
                "su -s /bin/sh u1000 -c 'cat /mnt/s/other.txt' 2>&1 | sed 's/^/CAT: /'",
                "su -s /bin/sh u1000 -c 'cat /mnt/s/file.txt' 2>&1 | sed 's/^/CAT2: /'",
                "echo",
                "umount /mnt/s || umount -l /mnt/s",
                "echo SCRIPT_DONE");
            DockerCommandResult result = await RunScriptAsync(script, cancellationToken).ConfigureAwait(false);
            string output = result.StandardOutput;
            string details = Environment.NewLine + output + Environment.NewLine + result.StandardError
                + Environment.NewLine + "host calls: write " + writes.ToString(CultureInfo.InvariantCulture) + ", create " + creates.ToString(CultureInfo.InvariantCulture);
            Expect(output.Contains("SCRIPT_DONE", StringComparison.Ordinal), "The script did not complete." + details);
            Expect(output.Contains("MKDIR_OK", StringComparison.Ordinal) && creates == 3, "mkdir must succeed at the third call." + details);
            Expect(output.Contains("WRITE_OK", StringComparison.Ordinal) && writes == 3, "The write must succeed at the third call." + details);
            Expect(output.Contains("RM: ", StringComparison.Ordinal) && output.Contains("Operation not permitted", StringComparison.Ordinal), "rm must fail with EPERM." + details);
            Expect(output.Contains("MV: ", StringComparison.Ordinal) && output.Contains("Permission denied", StringComparison.Ordinal), "mv must fail with EACCES." + details);
            Expect(output.Contains("CAT: ", StringComparison.Ordinal) && !output.Contains("CAT: other", StringComparison.Ordinal) && output.Contains("other.txt: Permission denied", StringComparison.Ordinal), "The unreadable file must not be read." + details);
            Expect(output.Contains("CAT2: hello", StringComparison.Ordinal), "The readable file must be read." + details);
            if (version == "3")
            {
                Expect(output.Contains("OWNER=1000:1001", StringComparison.Ordinal), "stat must show the host's owner." + details);
            }
            else
            {
                Expect(host.AccessChecks.Any(static check => check.Reason == NfsAccessCheckReason.Open && check.Caller?.Uid is not null), "OPEN must ask the host." + details);
            }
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
                    TimeSpan.FromMinutes(3)).ConfigureAwait(false);
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(containerName).ConfigureAwait(false);
            }
        }
    }
}
