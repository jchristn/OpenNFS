namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Internal.V41;
    using OpenNFS.Server.State;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.ClusterStateSupport;

    /// <summary>
    /// What a Linux kernel client does when an administrator takes its locks, an open, or everything away. Containers are named
    /// <c>onfs-revoke-*</c>.
    /// </summary>
    internal static class StateRevocationLinuxCases
    {
        private const string ContainerPrefix = "onfs-revoke-";

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases(string suiteId, DockerInteropEnvironmentProbe probe)
        {
            return new[] { "4.0", "4.1", "4.2" }
                .Select(version => new TestCaseDescriptor(
                    suiteId: suiteId,
                    caseId: "LinuxKernelClientV" + version.Replace(".", string.Empty, StringComparison.Ordinal),
                    displayName: "Linux kernel NFSv" + version + " client: goes on after its locks, an open, or all its state were revoked, and keeps the locks it takes afterwards",
                    tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                    skipReason: probe.SkipReason,
                    executeAsync: token => ExecuteAsync(version, token)))
                .ToArray();
        }

        private static async Task ExecuteAsync(string version, CancellationToken cancellationToken)
        {
            FaultInjectingNfsStateStore store = new FaultInjectingNfsStateStore(new InMemoryNfsStateStore());
            await using HostHooksFixture fixture = await HostHooksFixture.CreateAsync(
                cancellationToken,
                builder => builder.UseStateSettings(new NfsStateSettings { Store = store, InstanceId = "this-node", ReportRevokedState = false }).UseStateStoreLocking()).ConfigureAwait(false);
            int port = NfsSeamSupport.ReservePort();
            await using OpenNfsServerApplication application = new OpenNfsServerApplication(
                fixture.Server,
                new OpenNfsServerApplicationOptions
                {
                    ListenerAddress = "0.0.0.0",
                    EnableNfsV3 = false,
                    EnableNfs40 = true,
                    EnableNfs41 = true,
                    EnableNfs42 = true,
                    UseSingleNfsPort = true,
                    SingleNfsPort = port,
                    MountPort = NfsSeamSupport.ReservePort(),
                    Nfs41GracePeriodSeconds = 0,
                    Nfs40LeaseTimeSeconds = 10,
                });
            await application.StartAsync(cancellationToken).ConfigureAwait(false);
            string script = string.Join(
                "\n",
                "mkdir -p /mnt/s",
                "mount -t nfs -o vers=" + version + ",port=" + port + ",noac host.docker.internal:/ /mnt/s || { echo MOUNT_FAILED; exit 2; }",
                "step() { touch /mnt/s/ask-$1; n=0; while [ ! -e /mnt/s/done-$1 ]; do sleep 1; n=$((n+1)); [ $n -lt 60 ] || { echo TIMEOUT $1; exit 3; }; done; }",
                "exec 8<>/mnt/s/other.txt; flock -n 8; echo OTHER_LOCK=$?",
                "for what in locks open client; do",
                "exec 9<>/mnt/s/file.txt",
                "flock -n 9; echo \"$what LOCK=$?\"",
                "step $what",
                "printf x >&9; echo \"$what WRITE=$?\"",
                "printf x >&8; echo \"$what OTHER_WRITE=$?\"",
                "exec 9>&-",
                "exec 9<>/mnt/s/file.txt",
                "flock -n 9; echo \"$what RELOCK=$?\"",
                "printf again >&9; echo \"$what REWRITE=$?\"",
                "sleep 25",
                "step $what-held",
                "exec 9>&-; echo \"$what CLOSE=$?\"",
                "done",
                "umount /mnt/s || umount -l /mnt/s",
                "echo SCRIPT_DONE");
            using CancellationTokenSource finished = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            List<string> observed = new List<string>();
            Task administrator = AdministerAsync(version, fixture, store, observed, finished.Token);
            DockerCommandResult result = await RunScriptAsync(script, cancellationToken).ConfigureAwait(false);
            await finished.CancelAsync().ConfigureAwait(false);
            await administrator.ConfigureAwait(false);
            string output = result.StandardOutput;
            string details = Environment.NewLine + output + result.StandardError + Environment.NewLine + string.Join(Environment.NewLine, observed);
            Expect(output.Contains("SCRIPT_DONE", StringComparison.Ordinal), "The script did not complete." + details);
            foreach (string what in new[] { "locks", "open", "client" })
            {
                // Its lock on another file is lost only when all its state is revoked.
                Expect(output.Contains(what + " OTHER_WRITE=" + (what == "client" ? "1" : "0"), StringComparison.Ordinal), "Unexpected outcome for the lock on another file." + details);
                foreach (string line in new[] { "LOCK=0", "WRITE=1", "RELOCK=0", "REWRITE=0", "CLOSE=0" })
                {
                    Expect(output.Contains(what + " " + line + "\n", StringComparison.Ordinal), "Expected " + what + " " + line + "." + details);
                }

                Expect(observed.Contains(what + ": revoked, free"), "The state must be revoked and the lock free." + details);
                Expect(observed.Contains(what + ": held, to free 0"), "The later lock must stay, with nothing left to free." + details);
            }
        }

        private static async Task AdministerAsync(string version, HostHooksFixture fixture, FaultInjectingNfsStateStore store, List<string> observed, CancellationToken cancellationToken)
        {
            try
            {
                foreach (string what in new[] { "locks", "open", "client" })
                {
                    await AwaitMarkerAsync(fixture, what, cancellationToken).ConfigureAwait(false);
                    NfsStateLock held = store.LastLock!;
                    NfsStateRevocationResult result = what switch
                    {
                        "locks" => await fixture.Server.RevokeLocksAsync(held.ClientKey, held.Owner, held.FileKey, cancellationToken).ConfigureAwait(false),
                        "open" => await fixture.Server.RevokeOpenAsync(store.LastOpenOf(held.FileKey)!.OpenKey, cancellationToken).ConfigureAwait(false),
                        _ => await fixture.Server.RevokeClientAsync(held.ClientKey, cancellationToken).ConfigureAwait(false),
                    };
                    observed.Add(what + ": " + (result.Locks == (what == "client" ? 2 : 1) && result.Opens >= (what == "locks" ? 0 : 1) ? "revoked" : "not revoked") + ", " + (await IsHeldAsync(store, held, cancellationToken).ConfigureAwait(false) ? "held" : "free"));
                    Answer(fixture, what);

                    await AwaitMarkerAsync(fixture, what + "-held", cancellationToken).ConfigureAwait(false);
                    observed.Add(what + ": " + (await IsHeldAsync(store, held, cancellationToken).ConfigureAwait(false) ? "held" : "free") + ", to free " + CountRevoked(fixture.Server));
                    Answer(fixture, what + "-held");
                }
            }
            catch (OperationCanceledException)
            {
                observed.Add("The client did not get as far as every step over NFSv" + version + ".");
            }
        }

        private static int CountRevoked(OpenNfsServer server)
        {
            int count = 0;
            foreach (Nfs41CompoundService service in server.RevocableStates.Snapshot().OfType<Nfs41CompoundService>())
            {
                count += service.Services.State.GetRevokedStateCount();
            }

            return count;
        }

        private static async Task AwaitMarkerAsync(HostHooksFixture fixture, string step, CancellationToken cancellationToken)
        {
            while (!File.Exists(Path.Combine(fixture.Root, "ask-" + step)))
            {
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
        }

        private static void Answer(HostHooksFixture fixture, string step)
        {
            File.WriteAllText(Path.Combine(fixture.Root, "done-" + step), string.Empty);
        }

        private static async Task<bool> IsHeldAsync(INfsStateStore store, NfsStateLock held, CancellationToken cancellationToken)
        {
            NfsStateLockResult probe = await store.TestLockAsync(
                new NfsStateLock(held.FileKey, "probe|client", "probe", new NfsLockOwner("probe", new byte[] { 1 }, 0), held.Range, exclusive: true),
                NfsStateConflictScope.AllInstances,
                DateTimeOffset.UtcNow,
                cancellationToken).ConfigureAwait(false);
            return !probe.Granted;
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
                    TimeSpan.FromMinutes(6)).ConfigureAwait(false);
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(containerName).ConfigureAwait(false);
            }
        }
    }
}
