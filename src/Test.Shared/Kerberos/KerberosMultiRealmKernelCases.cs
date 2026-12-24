namespace Test.Shared.Kerberos
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// The Linux kernel NFS client with rpc.gssd mounts one OpenNFS server, which runs the managed Kerberos acceptor with
    /// a keytab per realm, from two MIT KDC realms with sec=krb5, krb5i and krb5p for NFSv3, NFSv4.0 and NFSv4.1, and
    /// moves data both ways (RFC 2203, RFC 2623, RFC 4121, RFC 7530 Section 3.2.1, RFC 8881 Section 2.2.1.1.1).
    /// </summary>
    internal static class KerberosMultiRealmKernelCases
    {
        private static readonly string[] _Flavors = new[] { "krb5", "krb5i", "krb5p" };

        internal static string? SkipReason
        {
            get
            {
                string? reason = KerberosMultiRealmLab.SkipReason;
                if (reason is not null)
                {
                    return reason;
                }

                return FindSampleServerDirectory() is null
                    ? "No net10.0 build of Sample.OpenNfsServer was found under src/Sample.OpenNfsServer/bin; build src/OpenNFS.sln first."
                    : null;
            }
        }

        /// <summary>
        /// For each realm, version and flavor: mount, check /proc/mounts names the flavor, read the seeded file, write 1 MiB,
        /// remount, compare checksums on the client and the server; then check the server accepted both realms' clients,
        /// each for its own realm's service principal.
        /// </summary>
        internal static async Task KernelClientsOfTwoRealmsMountOneServerAsync(CancellationToken cancellationToken)
        {
            string sampleDirectory = FindSampleServerDirectory() ?? throw new InvalidOperationException("No net10.0 build of Sample.OpenNfsServer was found.");
            await using KerberosMultiRealmLab lab = await KerberosMultiRealmLab.StartAsync(sampleDirectory, cancellationToken).ConfigureAwait(false);
            List<KeyValuePair<string, string>> versions = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("3", "vers=3,proto=tcp,port=" + KerberosMultiRealmLab.NfsV3Port + ",mountport=" + KerberosMultiRealmLab.MountPort + ",mountproto=tcp,nolock|/export"),
                new KeyValuePair<string, string>("4.0", "vers=4.0,proto=tcp,port=" + KerberosMultiRealmLab.NfsV40Port + "|/"),
                new KeyValuePair<string, string>("4.1", "vers=4.1,proto=tcp,port=" + KerberosMultiRealmLab.NfsV41Port + "|/"),
            };

            foreach (string realm in new[] { KerberosMultiRealmLab.RealmA, KerberosMultiRealmLab.RealmB })
            {
                string tag = realm == KerberosMultiRealmLab.RealmA ? "a" : "b";
                foreach (KeyValuePair<string, string> version in versions)
                {
                    string options = version.Value.Split('|')[0];
                    string path = version.Value.Split('|')[1];
                    foreach (string flavor in _Flavors)
                    {
                        string name = "realm-" + tag + "-v" + version.Key.Replace(".", string.Empty, StringComparison.Ordinal) + "-" + flavor + ".bin";
                        string mount = "timeout 90 mount -t nfs -o " + options + ",soft,timeo=100,retrans=3,sec=" + flavor + " " + KerberosMultiRealmLab.ServerHost + ":" + path + " /mnt/gss";
                        string script =
                            "set -e; umount -f /mnt/gss 2>/dev/null || true; "
                            + mount + "; "
                            + "grep ' /mnt/gss ' /proc/mounts; "
                            + "test \"$(cat /mnt/gss/hello.txt)\" = hello; "
                            + "dd if=/dev/urandom of=/tmp/" + name + " bs=64k count=16 status=none; "
                            + "dd if=/tmp/" + name + " of=/mnt/gss/" + name + " bs=64k conv=fsync status=none; umount /mnt/gss; "
                            + mount + "; "
                            + "a=$(sha256sum < /tmp/" + name + "); b=$(sha256sum < /mnt/gss/" + name + "); test \"$a\" = \"$b\"; "
                            + "ls /mnt/gss | grep -q " + name + "; umount /mnt/gss; echo \"sha=$a\"";
                        string output;
                        try
                        {
                            output = await lab.ClientAsync(realm, script, cancellationToken).ConfigureAwait(false);
                        }
                        catch (InvalidOperationException exception)
                        {
                            throw new InvalidOperationException(
                                realm + " NFSv" + version.Key + " sec=" + flavor + " failed: " + exception.Message + Environment.NewLine + await lab.DiagnosticsAsync(realm).ConfigureAwait(false),
                                exception);
                        }

                        string mountLine = output.Split('\n').FirstOrDefault(line => line.Contains(" /mnt/gss ", StringComparison.Ordinal)) ?? string.Empty;
                        Require(
                            mountLine.Contains("sec=" + flavor + ",", StringComparison.Ordinal) || mountLine.Contains("sec=" + flavor + " ", StringComparison.Ordinal),
                            realm + " NFSv" + version.Key + ": /proc/mounts does not show sec=" + flavor + ": " + mountLine);
                        Require(
                            mountLine.Contains("vers=" + version.Key, StringComparison.Ordinal),
                            realm + " NFSv" + version.Key + ": /proc/mounts does not show vers=" + version.Key + ": " + mountLine);
                        string clientHash = output.Split('\n').First(line => line.StartsWith("sha=", StringComparison.Ordinal)).Substring(4).Trim();
                        string serverHash = (await lab.ServerAsync("sha256sum < /export/" + name, cancellationToken).ConfigureAwait(false)).Trim();
                        Require(serverHash == clientHash, realm + " NFSv" + version.Key + " sec=" + flavor + ": the server holds different bytes than the client wrote (" + serverHash + " vs " + clientHash + ").");
                    }
                }

                string gssd = await lab.ClientAsync(realm, "grep -c 'init_res decode success.*maj 0,' /tmp/gssd.log || true", cancellationToken).ConfigureAwait(false);
                Require(int.TryParse(gssd.Trim(), out int established) && established > 0, realm + ": rpc.gssd logged no completed RPCSEC_GSS context creation.");
            }

            // One server, two realms: each client authenticated to its own realm's service principal with that realm's key.
            string log = await lab.ServerLogAsync().ConfigureAwait(false);
            foreach (string realm in new[] { KerberosMultiRealmLab.RealmA, KerberosMultiRealmLab.RealmB })
            {
                string expected = "KERBEROS accepted client=nfs/" + KerberosMultiRealmLab.ClientHost(realm) + "@" + realm + " realm=" + realm + " service=nfs/" + KerberosMultiRealmLab.ServerHost + "@" + realm;
                Require(log.Contains(expected, StringComparison.Ordinal), "The server log does not show '" + expected + "':" + Environment.NewLine + log);
            }

            Require(!log.Contains("context refused", StringComparison.Ordinal), "The server refused a Kerberos context during the run:" + Environment.NewLine + log);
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

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
