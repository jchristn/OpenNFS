namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using static Test.Shared.HardeningGssSupport;

    /// <summary>
    /// The Linux kernel NFS client with rpc.gssd mounts OpenNFS with sec=krb5, krb5i and krb5p (RFC 2623, RFC 7530 Section
    /// 3.2.1, RFC 8881 Section 2.2.1.1.1) for NFSv3, NFSv4.0 and NFSv4.1, against a real MIT KDC, and moves data both ways.
    /// </summary>
    internal static class HardeningGssKernelCases
    {
        private static readonly string[] _Flavors = new[] { "krb5", "krb5i", "krb5p" };

        /// <summary>
        /// For each version and flavor: mount, check /proc/mounts names the flavor, read a file the server seeded, write
        /// 2 MiB, remount, compare checksums on the client and on the server, and check rpc.gssd established its contexts.
        /// </summary>
        internal static async Task LinuxKernelMountsWithEachKerberosFlavorAsync(CancellationToken cancellationToken)
        {
            await using HardeningGssKerberosLab lab = await HardeningGssKerberosLab.StartAsync(cancellationToken).ConfigureAwait(false);
            List<KeyValuePair<string, string>> versions = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("3", "vers=3,proto=tcp,port=" + HardeningGssKerberosLab.NfsV3Port + ",mountport=" + HardeningGssKerberosLab.MountPort + ",mountproto=tcp,nolock|/export"),
                new KeyValuePair<string, string>("4.0", "vers=4.0,proto=tcp,port=" + HardeningGssKerberosLab.NfsV40Port + "|/"),
                new KeyValuePair<string, string>("4.1", "vers=4.1,proto=tcp,port=" + HardeningGssKerberosLab.NfsV41Port + "|/"),
            };

            foreach (KeyValuePair<string, string> version in versions)
            {
                string options = version.Value.Split('|')[0];
                string path = version.Value.Split('|')[1];
                foreach (string flavor in _Flavors)
                {
                    string name = "gss-v" + version.Key.Replace(".", string.Empty, StringComparison.Ordinal) + "-" + flavor + ".bin";
                    // soft: a server that stops answering fails the call instead of leaving the kernel waiting. No global
                    // sync: it waits on every mount in the Docker VM, including other containers' stale ones.
                    string mount = "timeout 90 mount -t nfs -o " + options + ",soft,timeo=100,retrans=3,sec=" + flavor + " " + HardeningGssKerberosLab.ServerHost + ":" + path + " /mnt/gss";
                    string script =
                        "set -e; umount -f /mnt/gss 2>/dev/null || true; "
                        + mount + "; "
                        + "grep ' /mnt/gss ' /proc/mounts; "
                        + "test \"$(cat /mnt/gss/hello.txt)\" = hello; "
                        + "dd if=/dev/urandom of=/tmp/" + name + " bs=64k count=32 status=none; "
                        + "dd if=/tmp/" + name + " of=/mnt/gss/" + name + " bs=64k conv=fsync status=none; umount /mnt/gss; "
                        + mount + "; "
                        + "a=$(sha256sum < /tmp/" + name + "); b=$(sha256sum < /mnt/gss/" + name + "); test \"$a\" = \"$b\"; "
                        + "ls /mnt/gss | grep -q " + name + "; umount /mnt/gss; echo \"sha=$a\"";
                    string output;
                    try
                    {
                        output = await lab.ClientAsync(script, cancellationToken).ConfigureAwait(false);
                    }
                    catch (InvalidOperationException exception)
                    {
                        throw new InvalidOperationException(
                            "NFSv" + version.Key + " sec=" + flavor + " failed: " + exception.Message + Environment.NewLine + await lab.DiagnosticsAsync().ConfigureAwait(false),
                            exception);
                    }

                    string mountLine = output.Split('\n').FirstOrDefault(line => line.Contains(" /mnt/gss ", StringComparison.Ordinal)) ?? string.Empty;
                    Require(
                        mountLine.Contains("sec=" + flavor + ",", StringComparison.Ordinal) || mountLine.Contains("sec=" + flavor + " ", StringComparison.Ordinal),
                        "NFSv" + version.Key + ": /proc/mounts does not show sec=" + flavor + ": " + mountLine);
                    Require(
                        mountLine.Contains("vers=" + version.Key, StringComparison.Ordinal),
                        "NFSv" + version.Key + ": /proc/mounts does not show vers=" + version.Key + ": " + mountLine);
                    string clientHash = output.Split('\n').First(line => line.StartsWith("sha=", StringComparison.Ordinal)).Substring(4).Trim();
                    string serverHash = (await lab.ServerAsync("sha256sum < /export/" + name, cancellationToken).ConfigureAwait(false)).Trim();
                    Require(serverHash == clientHash, "NFSv" + version.Key + " sec=" + flavor + ": the server holds different bytes than the client wrote (" + serverHash + " vs " + clientHash + ").");
                }
            }

            string gssd = await lab.ClientAsync("grep -c 'init_res decode success.*maj 0,' /tmp/gssd.log || true", cancellationToken).ConfigureAwait(false);
            Require(int.TryParse(gssd.Trim(), out int established) && established > 0, "rpc.gssd logged no completed RPCSEC_GSS context creation.");
        }
    }
}
