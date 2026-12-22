namespace Test.Shared.Infrastructure
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// A Docker network holding an MIT Kerberos KDC (scripts/interop/kerberos), the OpenNFS sample server with the Kerberos
    /// V5 mechanism, and a privileged Linux kernel NFS client running rpc.gssd, for mounting OpenNFS with sec=krb5, krb5i and
    /// krb5p. Every container, the network and the images are named with the <c>onfs-hard-gss-</c> prefix; nothing is
    /// published on the host. Disposing removes the containers, the network and the keytab directory.
    /// </summary>
    internal sealed class HardeningGssKerberosLab : IAsyncDisposable
    {
        internal const string Prefix = "onfs-hard-gss-";
        internal const string KdcImage = Prefix + "kdc:local";
        internal const string ClientImage = Prefix + "client:local";
        internal const string ServerImage = "mcr.microsoft.com/dotnet/sdk:10.0";
        internal const string Realm = "EXAMPLE.TEST";
        internal const string ServerHost = "server.example.test";
        internal const string ClientHost = "client.example.test";
        internal const int MountPort = 20048;
        internal const int NfsV3Port = 2049;
        internal const int NfsV40Port = 3049;
        internal const int NfsV41Port = 4049;

        private static readonly TimeSpan _CommandTimeout = TimeSpan.FromMinutes(5);
        private readonly string _WorkDirectory;

        private HardeningGssKerberosLab(string workDirectory, string runId)
        {
            _WorkDirectory = workDirectory;
            NetworkName = Prefix + "net-" + runId;
            KdcContainer = Prefix + "kdc-" + runId;
            ServerContainer = Prefix + "server-" + runId;
            ClientContainer = Prefix + "client-" + runId;
        }

        /// <summary>
        /// Gets the Docker network of this run; every name carries a run identifier so a run never meets another's
        /// containers.
        /// </summary>
        internal string NetworkName { get; }

        internal string KdcContainer { get; }

        internal string ServerContainer { get; }

        internal string ClientContainer { get; }

        /// <summary>
        /// Gets the reason the lab cannot run here, or null: Docker must run Linux containers with privileged mounts, and a
        /// net10.0 build of Sample.OpenNfsServer must exist (the Kerberos mechanism needs .NET 10).
        /// </summary>
        internal static string? SkipReason
        {
            get
            {
                DockerInteropEnvironmentProbe probe = DockerInteropEnvironmentProbe.Current;
                if (!probe.IsAvailable)
                {
                    return probe.SkipReason;
                }

                try
                {
                    DockerCommandResult info = DockerCli.RunAsync(
                        new List<string> { "info", "--format", "{{json .SecurityOptions}}" },
                        CancellationToken.None,
                        timeout: TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                    if (info.ExitCode != 0)
                    {
                        return "docker info failed, so privileged containers cannot be confirmed for the Linux kernel krb5 client.";
                    }

                    if (info.StandardOutput.Contains("rootless", StringComparison.OrdinalIgnoreCase))
                    {
                        return "Docker runs rootless; the Linux kernel NFS client and rpc.gssd need a privileged container.";
                    }
                }
                catch (Exception exception)
                {
                    return "Docker is unavailable to the RPCSEC_GSS kernel case: " + exception.Message;
                }

                return FindSampleServerDirectory() is null
                    ? "No net10.0 build of Sample.OpenNfsServer was found under src/Sample.OpenNfsServer/bin; build src/OpenNFS.sln first."
                    : null;
            }
        }

        /// <summary>
        /// Builds the images, starts the KDC, adds the server and client service principals and their keytabs, starts the
        /// OpenNFS sample server with the Kerberos mechanism, and starts the client with rpc_pipefs and rpc.gssd.
        /// </summary>
        internal static async Task<HardeningGssKerberosLab> StartAsync(CancellationToken cancellationToken)
        {
            string serverDirectory = FindSampleServerDirectory()
                ?? throw new InvalidOperationException("No net10.0 build of Sample.OpenNfsServer was found.");
            string repositoryRoot = RepositoryPaths.GetRepositoryRoot();
            string kerberosDirectory = Path.Combine(repositoryRoot, "scripts", "interop", "kerberos");
            string workDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.HardeningGssKerberos", Guid.NewGuid().ToString("N"));
            string keytabDirectory = Path.Combine(workDirectory, "keytabs");
            Directory.CreateDirectory(keytabDirectory);
            HardeningGssKerberosLab lab = new HardeningGssKerberosLab(workDirectory, Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                await DockerAsync(cancellationToken, "build", "--quiet", "--tag", KdcImage, kerberosDirectory).ConfigureAwait(false);
                await DockerAsync(cancellationToken, "build", "--quiet", "--tag", ClientImage, Path.Combine(kerberosDirectory, "kernel-client")).ConfigureAwait(false);
                await DockerAsync(cancellationToken, "network", "create", lab.NetworkName).ConfigureAwait(false);

                await DockerAsync(
                    cancellationToken,
                    "run", "--detach", "--name", lab.KdcContainer, "--network", lab.NetworkName,
                    "--hostname", "kdc.example.test", "--network-alias", "kdc.example.test",
                    "--volume", keytabDirectory + ":/keytabs",
                    KdcImage).ConfigureAwait(false);
                await WaitForAsync(lab.KdcContainer, "krb5kdc: starting", cancellationToken).ConfigureAwait(false);
                await ExecCheckedAsync(
                    lab.KdcContainer,
                    "kadmin.local -q 'addprinc -randkey nfs/" + ServerHost + "@" + Realm + "'"
                    + " && kadmin.local -q 'addprinc -randkey nfs/" + ClientHost + "@" + Realm + "'"
                    + " && kadmin.local -q 'ktadd -k /keytabs/server.keytab nfs/" + ServerHost + "@" + Realm + "'"
                    + " && kadmin.local -q 'ktadd -k /keytabs/client.keytab nfs/" + ClientHost + "@" + Realm + "'"
                    + " && chmod 644 /keytabs/server.keytab /keytabs/client.keytab",
                    cancellationToken).ConfigureAwait(false);

                string krb5Conf = Path.Combine(kerberosDirectory, "krb5.conf");

                // .NET does not pass Environment.SetEnvironmentVariable to native code on Unix, so the keytab is given to
                // libgssapi through the container environment rather than through the sample's --kerberos-keytab.
                await DockerAsync(
                    cancellationToken,
                    "run", "--detach", "--name", lab.ServerContainer, "--network", lab.NetworkName,
                    "--hostname", ServerHost, "--network-alias", ServerHost,
                    "--volume", serverDirectory + ":/app:ro",
                    "--volume", keytabDirectory + ":/keytabs:ro",
                    "--volume", krb5Conf + ":/etc/krb5.conf:ro",
                    "--env", "KRB5_KTNAME=FILE:/keytabs/server.keytab",
                    ServerImage,
                    "sh", "-c",
                    "mkdir -p /export && printf hello > /export/hello.txt && exec dotnet /app/Sample.OpenNfsServer.dll"
                    + " --source-path /export --export-path /export --mapping-path /tmp/handles.json --enable-nfs41 --no-telemetry"
                    + " --mount-port " + MountPort + " --nfs-port " + NfsV3Port + " --nfs40-port " + NfsV40Port + " --nfs41-port " + NfsV41Port
                    + " --kerberos-spn nfs/" + ServerHost + "@" + Realm).ConfigureAwait(false);
                await WaitForAsync(lab.ServerContainer, "READY ", cancellationToken).ConfigureAwait(false);

                await DockerAsync(
                    cancellationToken,
                    "run", "--detach", "--privileged", "--name", lab.ClientContainer, "--network", lab.NetworkName,
                    "--hostname", ClientHost, "--network-alias", ClientHost,
                    "--volume", krb5Conf + ":/etc/krb5.conf:ro",
                    "--volume", Path.Combine(keytabDirectory, "client.keytab") + ":/etc/krb5.keytab:ro",
                    ClientImage,
                    "sleep infinity").ConfigureAwait(false);
                await ExecCheckedAsync(
                    lab.ClientContainer,
                    "mkdir -p /var/lib/nfs/rpc_pipefs /mnt/gss"
                    + " && (mountpoint -q /var/lib/nfs/rpc_pipefs || mount -t rpc_pipefs sunrpc /var/lib/nfs/rpc_pipefs)"
                    + " && (rpc.gssd -f -vvv -rrr > /tmp/gssd.log 2>&1 &) && sleep 1 && pidof rpc.gssd > /dev/null",
                    cancellationToken).ConfigureAwait(false);
                return lab;
            }
            catch
            {
                await lab.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>
        /// Runs a shell script in the client container and returns its standard output; throws with both outputs and the
        /// rpc.gssd log when it fails.
        /// </summary>
        internal Task<string> ClientAsync(string script, CancellationToken cancellationToken)
        {
            return ExecCheckedAsync(ClientContainer, script, cancellationToken);
        }

        /// <summary>
        /// Runs a shell script in the server container and returns its standard output.
        /// </summary>
        internal Task<string> ServerAsync(string script, CancellationToken cancellationToken)
        {
            return ExecCheckedAsync(ServerContainer, script, cancellationToken);
        }

        /// <summary>
        /// Gets the rpc.gssd log and the last lines of the server log, for failure messages.
        /// </summary>
        internal async Task<string> DiagnosticsAsync()
        {
            DockerCommandResult gssd = await DockerCli.RunAsync(new List<string> { "exec", ClientContainer, "sh", "-c", "tail -n 40 /tmp/gssd.log" }, CancellationToken.None, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            DockerCommandResult server = await DockerCli.RunAsync(new List<string> { "logs", "--tail", "40", ServerContainer }, CancellationToken.None, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            return "rpc.gssd:" + Environment.NewLine + gssd.StandardOutput + gssd.StandardError + Environment.NewLine
                + "server:" + Environment.NewLine + server.StandardOutput + server.StandardError;
        }

        public async ValueTask DisposeAsync()
        {
            // The client goes first, while the server can still answer, so no kernel mount is left without its server.
            await DockerCli.RunAsync(new List<string> { "exec", ClientContainer, "sh", "-c", "umount -f -l /mnt/gss 2>/dev/null; true" }, CancellationToken.None, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
            foreach (string container in new[] { ClientContainer, ServerContainer, KdcContainer })
            {
                await DockerCli.RunAsync(new List<string> { "rm", "--force", container }, CancellationToken.None, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
            }

            await DockerCli.RunAsync(new List<string> { "network", "rm", NetworkName }, CancellationToken.None, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            try
            {
                if (Directory.Exists(_WorkDirectory))
                {
                    Directory.Delete(_WorkDirectory, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static string? FindSampleServerDirectory()
        {
            string root;
            try
            {
                root = RepositoryPaths.GetRepositoryRoot();
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }

            string bin = Path.Combine(root, "src", "Sample.OpenNfsServer", "bin");
            if (!Directory.Exists(bin))
            {
                return null;
            }

            return Directory.GetDirectories(bin)
                .Select(configuration => Path.Combine(configuration, "net10.0"))
                .Where(directory => File.Exists(Path.Combine(directory, "Sample.OpenNfsServer.dll")))
                .OrderByDescending(directory => File.GetLastWriteTimeUtc(Path.Combine(directory, "Sample.OpenNfsServer.dll")))
                .FirstOrDefault();
        }

        private static Task<DockerCommandResult> DockerAsync(CancellationToken cancellationToken, params string[] arguments)
        {
            return DockerCli.RunCheckedAsync(arguments, cancellationToken, _CommandTimeout);
        }

        private static async Task<string> ExecCheckedAsync(string container, string script, CancellationToken cancellationToken)
        {
            DockerCommandResult result = await DockerCli.RunAsync(new List<string> { "exec", container, "sh", "-c", script }, cancellationToken, _CommandTimeout).ConfigureAwait(false);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    "In " + container + ", '" + script + "' exited " + result.ExitCode + "." + Environment.NewLine
                    + "stdout: " + result.StandardOutput + Environment.NewLine + "stderr: " + result.StandardError);
            }

            return result.StandardOutput;
        }

        private static async Task WaitForAsync(string container, string marker, CancellationToken cancellationToken)
        {
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(90);
            string logs = string.Empty;
            while (DateTime.UtcNow < deadline)
            {
                DockerCommandResult result = await DockerCli.RunAsync(new List<string> { "logs", container }, cancellationToken, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                logs = result.StandardOutput + result.StandardError;
                if (logs.Contains(marker, StringComparison.Ordinal))
                {
                    return;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
            }

            throw new TimeoutException(container + " did not log '" + marker + "' within 90 seconds:" + Environment.NewLine + logs);
        }
    }
}
