namespace Test.Shared.Kerberos
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Two MIT Kerberos KDCs of different realms (scripts/interop/kerberos, one image started twice), one OpenNFS sample
    /// server with the managed Kerberos acceptor holding one keytab per realm, and one privileged Linux kernel NFS client
    /// with rpc.gssd per realm. Both clients mount the same server host name; each client's krb5.conf maps it to its own
    /// realm, so the server sees tickets for <c>nfs/nfs.example.test</c> from two realms and must choose the key by the
    /// ticket's realm. Names carry <see cref="Prefix"/> (override with <c>OPENNFS_KERBEROS_REALMS_PREFIX</c>) and a run
    /// identifier; nothing is published on the host. Disposing removes the containers, the network and the work directory.
    /// </summary>
    internal sealed class KerberosMultiRealmLab : IAsyncDisposable
    {
        internal const string ServerHost = "nfs.example.test";
        internal const string RealmA = "ALPHA.TEST";
        internal const string RealmB = "BETA.TEST";
        internal const string ServerImage = "mcr.microsoft.com/dotnet/sdk:10.0";
        internal const int MountPort = 20048;
        internal const int NfsV3Port = 2049;
        internal const int NfsV40Port = 3049;
        internal const int NfsV41Port = 4049;

        /// <summary>
        /// The encryption type of realm B's KDC: aes128-cts-hmac-sha1-96 only, so the two realms' keys differ in type as
        /// well as in value; realm A issues aes256-cts-hmac-sha1-96. The RFC 8009 types are not used here because the
        /// kernel's RPCSEC_GSS code in the Docker Desktop VM advertises only enctypes 18 and 17 to rpc.gssd.
        /// </summary>
        internal const string RealmBEnctypes = "aes128-cts-hmac-sha1-96:normal";

        private static readonly TimeSpan _CommandTimeout = TimeSpan.FromMinutes(5);
        private readonly string _WorkDirectory;
        private readonly List<string> _Containers = new List<string>();

        private KerberosMultiRealmLab(string workDirectory, string runId)
        {
            _WorkDirectory = workDirectory;
            NetworkName = Prefix + "net-" + runId;
            ServerContainer = Prefix + "server-" + runId;
            KdcContainers = new Dictionary<string, string>
            {
                [RealmA] = Prefix + "kdc-a-" + runId,
                [RealmB] = Prefix + "kdc-b-" + runId,
            };
            ClientContainers = new Dictionary<string, string>
            {
                [RealmA] = Prefix + "client-a-" + runId,
                [RealmB] = Prefix + "client-b-" + runId,
            };
        }

        internal static string Prefix
        {
            get
            {
                string? configured = Environment.GetEnvironmentVariable("OPENNFS_KERBEROS_REALMS_PREFIX");
                return string.IsNullOrWhiteSpace(configured) ? "onfs-krb-realms-" : configured;
            }
        }

        internal static string KdcImage => Prefix + "kdc:local";

        internal static string ClientImage => Prefix + "client:local";

        internal string NetworkName { get; }

        internal string ServerContainer { get; }

        internal Dictionary<string, string> KdcContainers { get; }

        internal Dictionary<string, string> ClientContainers { get; }

        /// <summary>
        /// Gets the reason the lab cannot run here, or null (the same requirements as the single-realm kernel case).
        /// </summary>
        internal static string? SkipReason => HardeningGssKerberosLab.SkipReason;

        internal static string ClientHost(string realm)
        {
            return realm == RealmA ? "client-a.example.test" : "client-b.example.test";
        }

        internal static string KdcHost(string realm)
        {
            return "kdc." + realm.ToLowerInvariant();
        }

        /// <summary>
        /// Builds the images, starts both KDCs, creates each realm's server and client principals and keytabs, starts the
        /// server with both server keytabs, and starts one client per realm with rpc_pipefs and rpc.gssd.
        /// </summary>
        internal static async Task<KerberosMultiRealmLab> StartAsync(string sampleServerDirectory, CancellationToken cancellationToken)
        {
            string repositoryRoot = RepositoryPaths.GetRepositoryRoot();
            string kerberosDirectory = Path.Combine(repositoryRoot, "scripts", "interop", "kerberos");
            string workDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.KerberosRealms", Guid.NewGuid().ToString("N"));
            string keytabDirectory = Path.Combine(workDirectory, "keytabs");
            Directory.CreateDirectory(keytabDirectory);
            KerberosMultiRealmLab lab = new KerberosMultiRealmLab(workDirectory, Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                await DockerAsync(cancellationToken, "build", "--quiet", "--tag", KdcImage, kerberosDirectory).ConfigureAwait(false);
                await DockerAsync(cancellationToken, "build", "--quiet", "--tag", ClientImage, Path.Combine(kerberosDirectory, "kernel-client")).ConfigureAwait(false);
                await DockerAsync(cancellationToken, "network", "create", lab.NetworkName).ConfigureAwait(false);

                foreach (string realm in new[] { RealmA, RealmB })
                {
                    string kdc = lab.KdcContainers[realm];
                    List<string> run = new List<string>
                    {
                        "run", "--detach", "--name", kdc, "--network", lab.NetworkName,
                        "--hostname", KdcHost(realm), "--network-alias", KdcHost(realm),
                        "--env", "KRB5_REALM=" + realm, "--env", "KRB5_KDC_HOST=" + KdcHost(realm),
                        "--volume", keytabDirectory + ":/keytabs",
                    };
                    if (realm == RealmB)
                    {
                        run.Add("--env");
                        run.Add("KRB5_SUPPORTED_ENCTYPES=" + RealmBEnctypes);
                    }

                    run.Add(KdcImage);
                    lab._Containers.Add(kdc);
                    await DockerAsync(cancellationToken, run.ToArray()).ConfigureAwait(false);
                }

                foreach (string realm in new[] { RealmA, RealmB })
                {
                    string kdc = lab.KdcContainers[realm];
                    string tag = realm == RealmA ? "a" : "b";
                    await WaitForAsync(kdc, "krb5kdc: starting", cancellationToken).ConfigureAwait(false);
                    await ExecCheckedAsync(
                        kdc,
                        "kadmin.local -q 'addprinc -randkey nfs/" + ServerHost + "@" + realm + "'"
                        + " && kadmin.local -q 'addprinc -randkey nfs/" + ClientHost(realm) + "@" + realm + "'"
                        + " && kadmin.local -q 'ktadd -k /keytabs/server-" + tag + ".keytab nfs/" + ServerHost + "@" + realm + "'"
                        + " && kadmin.local -q 'ktadd -k /keytabs/client-" + tag + ".keytab nfs/" + ClientHost(realm) + "@" + realm + "'"
                        + " && chmod 644 /keytabs/server-" + tag + ".keytab /keytabs/client-" + tag + ".keytab",
                        cancellationToken).ConfigureAwait(false);
                    File.WriteAllText(Path.Combine(workDirectory, "krb5-" + tag + ".conf"), CreateClientKrb5Conf(realm));
                }

                // The server gets no krb5.conf and no KRB5_KTNAME: the managed acceptor reads the two keytabs itself.
                lab._Containers.Add(lab.ServerContainer);
                await DockerAsync(
                    cancellationToken,
                    "run", "--detach", "--name", lab.ServerContainer, "--network", lab.NetworkName,
                    "--hostname", ServerHost, "--network-alias", ServerHost,
                    "--volume", sampleServerDirectory + ":/app:ro",
                    "--volume", keytabDirectory + ":/keytabs:ro",
                    ServerImage,
                    "sh", "-c",
                    "mkdir -p /export && printf hello > /export/hello.txt && exec dotnet /app/Sample.OpenNfsServer.dll"
                    + " --source-path /export --export-path /export --mapping-path /tmp/handles.json --enable-nfs41 --no-telemetry"
                    + " --mount-port " + MountPort + " --nfs-port " + NfsV3Port + " --nfs40-port " + NfsV40Port + " --nfs41-port " + NfsV41Port
                    + " --kerberos-managed-keytab /keytabs/server-a.keytab --kerberos-managed-keytab /keytabs/server-b.keytab").ConfigureAwait(false);
                await WaitForAsync(lab.ServerContainer, "READY ", cancellationToken).ConfigureAwait(false);

                foreach (string realm in new[] { RealmA, RealmB })
                {
                    string tag = realm == RealmA ? "a" : "b";
                    string client = lab.ClientContainers[realm];
                    lab._Containers.Add(client);
                    await DockerAsync(
                        cancellationToken,
                        "run", "--detach", "--privileged", "--name", client, "--network", lab.NetworkName,
                        "--hostname", ClientHost(realm), "--network-alias", ClientHost(realm),
                        "--volume", Path.Combine(workDirectory, "krb5-" + tag + ".conf") + ":/etc/krb5.conf:ro",
                        "--volume", Path.Combine(keytabDirectory, "client-" + tag + ".keytab") + ":/etc/krb5.keytab:ro",
                        ClientImage,
                        "sleep infinity").ConfigureAwait(false);
                    await ExecCheckedAsync(
                        client,
                        "mkdir -p /var/lib/nfs/rpc_pipefs /mnt/gss"
                        + " && (mountpoint -q /var/lib/nfs/rpc_pipefs || mount -t rpc_pipefs sunrpc /var/lib/nfs/rpc_pipefs)"
                        + " && (rpc.gssd -f -vvv -rrr > /tmp/gssd.log 2>&1 &) && sleep 1 && pidof rpc.gssd > /dev/null",
                        cancellationToken).ConfigureAwait(false);
                }

                return lab;
            }
            catch
            {
                await lab.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        internal Task<string> ClientAsync(string realm, string script, CancellationToken cancellationToken)
        {
            return ExecCheckedAsync(ClientContainers[realm], script, cancellationToken);
        }

        internal Task<string> ServerAsync(string script, CancellationToken cancellationToken)
        {
            return ExecCheckedAsync(ServerContainer, script, cancellationToken);
        }

        internal async Task<string> ServerLogAsync()
        {
            DockerCommandResult server = await DockerCli.RunAsync(new List<string> { "logs", ServerContainer }, CancellationToken.None, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            return server.StandardOutput + server.StandardError;
        }

        internal async Task<string> DiagnosticsAsync(string realm)
        {
            DockerCommandResult gssd = await DockerCli.RunAsync(new List<string> { "exec", ClientContainers[realm], "sh", "-c", "tail -n 40 /tmp/gssd.log" }, CancellationToken.None, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            DockerCommandResult server = await DockerCli.RunAsync(new List<string> { "logs", "--tail", "40", ServerContainer }, CancellationToken.None, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            return "rpc.gssd (" + realm + "):" + Environment.NewLine + gssd.StandardOutput + gssd.StandardError + Environment.NewLine
                + "server:" + Environment.NewLine + server.StandardOutput + server.StandardError;
        }

        public async ValueTask DisposeAsync()
        {
            // Clients first, while the server can still answer, so no kernel mount is left without its server.
            foreach (string client in ClientContainers.Values)
            {
                await DockerCli.RunAsync(new List<string> { "exec", client, "sh", "-c", "umount -f -l /mnt/gss 2>/dev/null; true" }, CancellationToken.None, TimeSpan.FromSeconds(60)).ConfigureAwait(false);
            }

            List<string> order = new List<string>(ClientContainers.Values) { ServerContainer };
            order.AddRange(KdcContainers.Values);
            foreach (string container in order)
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

        private static string CreateClientKrb5Conf(string realm)
        {
            return string.Join(
                "\n",
                "[libdefaults]",
                "    default_realm = " + realm,
                "    dns_lookup_realm = false",
                "    dns_lookup_kdc = false",
                "    rdns = false",
                "    udp_preference_limit = 1",
                string.Empty,
                "[realms]",
                "    " + realm + " = {",
                "        kdc = " + KdcHost(realm) + ":88",
                "    }",
                string.Empty,
                "[domain_realm]",
                "    .example.test = " + realm,
                "    example.test = " + realm,
                string.Empty);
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
