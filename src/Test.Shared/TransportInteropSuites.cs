namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Transport.Tls;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Linux kernel NFS client interop for the transport work: mounts with vers=3, 4.0, 4.1, and 4.2 against one port of one
    /// server, minor version negotiation down to an enabled version, and RPC-with-TLS mounts (xprtsec=tls and xprtsec=mtls)
    /// through tlshd. Containers are named <c>onfs-tls-*</c> and the server listens on host ports 21200 to 21299.
    /// </summary>
    internal static class TransportInteropSuites
    {
        private const string SuiteId = "TransportInteropSuites";
        private const int FirstPort = 21200;

        internal static TestSuiteDescriptor Create()
        {
            DockerInteropEnvironmentProbe docker = DockerInteropEnvironmentProbe.Current;
            string? dockerSkip = docker.IsAvailable ? null : docker.SkipReason;
            string? kernelTlsSkip = dockerSkip ?? (TlsTestCertificates.PlatformSkipReason ?? DockerKernelTlsProbe.Current.SkipReason);

            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Linux kernel client: single NFS port and RPC-with-TLS",
                cases: new List<TestCaseDescriptor>
                {
                    Case("LinuxKernelClientMountsV3OnSinglePort", "The Linux kernel client mounts vers=3 through the single NFS port and reads a file", token => ExecuteSinglePortMountAsync("3", "3", 0, token), dockerSkip),
                    Case("LinuxKernelClientMountsV40OnSinglePort", "The Linux kernel client mounts vers=4.0 through the same single NFS port and reads a file", token => ExecuteSinglePortMountAsync("4.0", "4.0", 2, token), dockerSkip),
                    Case("LinuxKernelClientV41ReachesV41HandlerOnSinglePort", "The Linux kernel client mounts vers=4.1 through the same single NFS port and reads a file; only the NFSv4.1 handler served its COMPOUNDs (EXCHANGE_ID, CREATE_SESSION and RECLAIM_COMPLETE succeed there)", token => ExecuteSinglePortMountAsync("4.1", "4.1", 4, token), dockerSkip),
                    Case("LinuxKernelClientV42ReachesV42HandlerOnSinglePort", "The Linux kernel client's vers=4.2 mount reaches the NFSv4.2 handler on the same single port (EXCHANGE_ID and CREATE_SESSION succeed there); it also reads a file once the NFSv4.2 server completes the kernel's mount sequence", token => ExecuteSinglePortMountAsync("4.2", "4.2", 6, token), dockerSkip),
                    Case("LinuxKernelClientNegotiatesDownToV40", "With NFSv4.1 and 4.2 disabled, mount -o vers=4 negotiates down through NFS4ERR_MINOR_VERS_MISMATCH and lands on 4.0", token => ExecuteNegotiateDownAsync(enable41: false, expectedVersion: "4.0", portOffset: 8, token), dockerSkip),
                    Case("LinuxKernelClientNegotiatesDownToV41", "With NFSv4.2 disabled, mount -o vers=4 is refused at minor version 2, continues at 4.1 and completes the mount there", token => ExecuteNegotiateDownAsync(enable41: true, expectedVersion: "4.1", portOffset: 10, token), dockerSkip),
                    Case("LinuxKernelClientMountsWithXprtsecTls", "The Linux kernel client with tlshd mounts with -o xprtsec=tls and the server sees TLS 1.3 calls (RFC 9289)", token => ExecuteKernelTlsAsync(mutual: false, portOffset: 12, token), kernelTlsSkip),
                    Case("LinuxKernelClientMountsWithXprtsecMtls", "The Linux kernel client with tlshd mounts with -o xprtsec=mtls against a server that requires a client certificate", token => ExecuteKernelTlsAsync(mutual: true, portOffset: 14, token), kernelTlsSkip),
                });
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute, string? skipReason)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Interop, TestCategories.Privileged, TestCategories.Automated },
                skipReason: skipReason,
                executeAsync: execute);
        }

        private static async Task ExecuteSinglePortMountAsync(string version, string expectedVersion, int portOffset, CancellationToken cancellationToken)
        {
            int nfsPort = FirstPort + portOffset;
            int mountPort = nfsPort + 1;
            await using TransportTestServer server = await TransportTestServer.StartAsync(
                cancellationToken,
                singlePort: true,
                singlePortNumber: nfsPort,
                enable41: true,
                enable42: true,
                listenerAddress: "0.0.0.0",
                mountPort: mountPort).ConfigureAwait(false);
            string options = version == "3"
                ? "vers=3,proto=tcp,mountproto=tcp,port=" + nfsPort.ToString(CultureInfo.InvariantCulture) + ",mountport=" + mountPort.ToString(CultureInfo.InvariantCulture) + ",nolock"
                : "vers=" + version + ",proto=tcp,port=" + nfsPort.ToString(CultureInfo.InvariantCulture);
            using CompoundOperationRecorder recorder = new CompoundOperationRecorder();
            if (version == "4.1")
            {
                await MountAndRequireMinorVersionAsync(options, 1, expectedVersion, recorder, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (version == "4.2")
            {
                await MountOrRequireRoutingAsync(options, int.Parse(version.Substring(2), CultureInfo.InvariantCulture), expectedVersion, recorder, cancellationToken).ConfigureAwait(false);
                return;
            }

            await MountAndVerifyAsync(options, version == "3" ? "/data" : "/", expectedVersion, null, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Mounts and reads when the server's NFSv4.1 implementation lets the kernel finish; otherwise requires that the
        /// kernel's COMPOUNDs reached the handler for <paramref name="minorVersion"/> on the single port (EXCHANGE_ID and
        /// CREATE_SESSION succeed there, and no other minor version handled anything).
        /// </summary>
        private static async Task MountOrRequireRoutingAsync(string options, int minorVersion, string expectedVersion, CompoundOperationRecorder recorder, CancellationToken cancellationToken)
        {
            try
            {
                await MountAndVerifyAsync(options, "/", expectedVersion, null, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (InvalidOperationException exception)
            {
                bool routed = recorder.Saw(minorVersion, "EXCHANGE_ID", "NFS4_OK") && recorder.Saw(minorVersion, "CREATE_SESSION", "NFS4_OK");
                bool leaked = recorder.Operations.Any(entry => !entry.StartsWith(minorVersion.ToString(CultureInfo.InvariantCulture) + ":", StringComparison.Ordinal));
                if (!routed || leaked)
                {
                    throw new InvalidOperationException(
                        "The single port did not route the kernel's minor version " + minorVersion + " COMPOUNDs to that handler only. Operations (minor:op:status): "
                        + recorder.Describe() + Environment.NewLine + exception.Message,
                        exception);
                }
            }
        }

        /// <summary>
        /// Mounts and reads a file, then requires that the mount sequence ran on the handler for <paramref name="minorVersion"/>
        /// only: EXCHANGE_ID, CREATE_SESSION and RECLAIM_COMPLETE (RFC 8881 18.51) succeeded there and no other minor version
        /// handled anything.
        /// </summary>
        private static async Task MountAndRequireMinorVersionAsync(string options, int minorVersion, string expectedVersion, CompoundOperationRecorder recorder, CancellationToken cancellationToken)
        {
            await MountAndVerifyAsync(options, "/", expectedVersion, null, cancellationToken).ConfigureAwait(false);
            bool completed = recorder.Saw(minorVersion, "EXCHANGE_ID", "NFS4_OK")
                && recorder.Saw(minorVersion, "CREATE_SESSION", "NFS4_OK")
                && recorder.Saw(minorVersion, "RECLAIM_COMPLETE", "NFS4_OK");
            bool leaked = recorder.Operations.Any(entry => !entry.StartsWith(minorVersion.ToString(CultureInfo.InvariantCulture) + ":", StringComparison.Ordinal));
            if (!completed || leaked)
            {
                throw new InvalidOperationException(
                    "The mount completed, but not through the minor version " + minorVersion + " handler alone. Operations (minor:op:status): "
                    + recorder.Describe());
            }
        }

        private static async Task ExecuteNegotiateDownAsync(bool enable41, string expectedVersion, int portOffset, CancellationToken cancellationToken)
        {
            int nfsPort = FirstPort + portOffset;
            await using TransportTestServer server = await TransportTestServer.StartAsync(
                cancellationToken,
                singlePort: true,
                singlePortNumber: nfsPort,
                enable41: enable41,
                enable42: false,
                listenerAddress: "0.0.0.0",
                mountPort: nfsPort + 1).ConfigureAwait(false);
            string options = "vers=4,proto=tcp,port=" + nfsPort.ToString(CultureInfo.InvariantCulture);
            if (!enable41)
            {
                await MountAndVerifyAsync(options, "/", expectedVersion, null, cancellationToken).ConfigureAwait(false);
                return;
            }

            // The kernel starts at 4.2; the refused minor version 2 must leave no trace in any handler.
            using CompoundOperationRecorder recorder = new CompoundOperationRecorder();
            await MountAndRequireMinorVersionAsync(options, 1, expectedVersion, recorder, cancellationToken).ConfigureAwait(false);
        }

        private static async Task ExecuteKernelTlsAsync(bool mutual, int portOffset, CancellationToken cancellationToken)
        {
            int nfsPort = FirstPort + portOffset;
            await using TransportTestServer server = await TransportTestServer.StartAsync(
                cancellationToken,
                singlePort: true,
                singlePortNumber: nfsPort,
                enable41: true,
                enable42: true,
                tls: TlsTestCertificates.CreateServerOptions(mutual ? RpcTlsClientCertificateMode.Required : RpcTlsClientCertificateMode.Optional),
                requireTlsOn: OpenNfsListeners.SingleNfsPort,
                listenerAddress: "0.0.0.0",
                mountPort: nfsPort + 1).ConfigureAwait(false);
            string options = "vers=4.2,proto=tcp,port=" + nfsPort.ToString(CultureInfo.InvariantCulture) + ",xprtsec=" + (mutual ? "mtls" : "tls");
            List<string> environment = new List<string>
            {
                "-e", "ONFS_CA=" + ToPem(TlsTestCertificates.Authority, includeKey: false),
                "-e", "ONFS_CLIENT_CERT=" + ToPem(TlsTestCertificates.Client, includeKey: false),
                "-e", "ONFS_CLIENT_KEY=" + ToPem(TlsTestCertificates.Client, includeKey: true),
            };
            await MountAndVerifyAsync(options, "/", "4.2", environment, cancellationToken).ConfigureAwait(false);
            RpcTransportSecurity observed = server.FileSystem.LastObserved ?? throw new InvalidOperationException("The server saw no file system call.");
            if (!observed.IsTlsProtected || (mutual && observed.ClientCertificate is null))
            {
                throw new InvalidOperationException("The kernel client calls were not seen as TLS protected: " + observed + ".");
            }
        }

        private static async Task MountAndVerifyAsync(string options, string exportPath, string expectedVersion, IReadOnlyList<string>? tlsEnvironment, CancellationToken cancellationToken)
        {
            StringBuilder script = new StringBuilder();
            script.Append("set -u; mkdir -p /mnt/onfs; ");
            if (tlsEnvironment is not null)
            {
                script.Append("mkdir -p /etc/onfs; printf '%s' \"$ONFS_CA\" > /etc/onfs/ca.pem; printf '%s' \"$ONFS_CLIENT_CERT\" > /etc/onfs/client.pem; ");
                script.Append("printf '%s' \"$ONFS_CLIENT_KEY\" > /etc/onfs/client.key; chmod 600 /etc/onfs/client.key; ");
                script.Append("printf '[debug]\\nloglevel=1\\ntls=1\\nnl=0\\n[authenticate.client]\\nx509.truststore=/etc/onfs/ca.pem\\nx509.certificate=/etc/onfs/client.pem\\nx509.private_key=/etc/onfs/client.key\\n' > /etc/tlshd.conf; ");
                script.Append("(tlshd -s -c /etc/tlshd.conf > /tmp/tlshd.log 2>&1 &); sleep 1; ");
            }

            script.Append("if mount -t nfs -o ").Append(options).Append(",soft,timeo=50,retrans=2 host.docker.internal:").Append(exportPath).Append(" /mnt/onfs; then ");
            script.Append("cat /mnt/onfs/hello.txt; echo; grep ' /mnt/onfs ' /proc/mounts; rc=$?; umount /mnt/onfs; ");
            script.Append("else rc=$?; echo MOUNT_FAILED; dmesg 2>/dev/null | grep -iE 'nfs|rpc|tls|handshake' | tail -20; fi; ");
            if (tlsEnvironment is not null)
            {
                script.Append("echo '--- tlshd'; cat /tmp/tlshd.log; ");
            }

            script.Append("exit $rc");
            DockerCommandResult result = await DockerTransportClient.RunAsync(script.ToString(), cancellationToken, tlsEnvironment).ConfigureAwait(false);
            string output = (result.StandardOutput + Environment.NewLine + result.StandardError).Trim();
            if (result.ExitCode != 0 || !output.Contains(TransportTestServer.HelloContents, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The Linux kernel client could not mount with -o " + options + " (exit " + result.ExitCode + "). Output:" + Environment.NewLine + output);
            }

            string? mountLine = output.Split('\n').Select(static line => line.Trim()).FirstOrDefault(static line => line.Contains(" /mnt/onfs ", StringComparison.Ordinal));
            if (mountLine is null || !mountLine.Contains("vers=" + expectedVersion + ",", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Expected the mount to use vers=" + expectedVersion + " but /proc/mounts shows: " + (mountLine ?? "(none)"));
            }
        }

        private static string ToPem(X509Certificate2 certificate, bool includeKey)
        {
            if (!includeKey)
            {
                return certificate.ExportCertificatePem();
            }

            using System.Security.Cryptography.RSA? key = certificate.GetRSAPrivateKey();
            if (key is null)
            {
                throw new InvalidOperationException("The test certificate has no RSA private key.");
            }

            return key.ExportPkcs8PrivateKeyPem();
        }
    }
}
