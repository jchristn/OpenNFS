namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server.Delegations;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// pynfs delegation and callback tests against an OpenNFS server with delegations enabled: nfs4.0 <c>delegations</c>
    /// and <c>writedelegations</c>, and nfs4.1 <c>deleg</c> and <c>callback</c> at minor versions 1 and 2. Failures must
    /// match <c>scripts/interop/pynfs/nfs4x-deleg-expected-failures.txt</c> exactly.
    /// </summary>
    /// <remarks>
    /// An NFSv4.0 server connects to the client's callback address (RFC 7530 3.3.1). pynfs runs in a container whose
    /// address the host cannot reach on Docker Desktop, so the container publishes a block of
    /// <see cref="CallbackPortCount"/> callback ports on host loopback, taken from the range reserved for them
    /// (<see cref="FirstCallbackPort"/> to <see cref="LastCallbackPort"/>), and pynfs is told, through a small patch
    /// applied in the container, to listen on those ports and name 127.0.0.1 in SETCLIENTID. NFSv4.1 and NFSv4.2 callbacks use the client's own connection
    /// as the backchannel and need nothing of the kind.
    /// </remarks>
    internal static class PynfsDelegationRun
    {
        /// <summary>First port of the host range reserved for the pynfs nfs4.0 callback servers.</summary>
        internal const int FirstCallbackPort = 21400;

        /// <summary>Last port of the host range reserved for the pynfs nfs4.0 callback servers (two blocks).</summary>
        internal const int LastCallbackPort = 21431;

        /// <summary>Number of callback ports published, one per pynfs client object.</summary>
        internal const int CallbackPortCount = 16;

        private const string ContainerPrefix = "onfs-comp-conf-pynfs-deleg-";
        private const string ContainerResultsPath = "/tmp/onfs-pynfs-deleg-results.json";
        private static readonly TimeSpan _Timeout = TimeSpan.FromMinutes(60);

        // pynfs revocation tests wait one lease per test (RFC 7530 10.4.6). pynfs retries an operation answered
        // NFS4ERR_DELAY nine times a second apart before the test sees it, and DELEG6 then sleeps half a lease before the
        // holder renews, so the lease must exceed 9 s plus half a lease.
        private static readonly TimeSpan Nfs40Lease = TimeSpan.FromSeconds(45);

        /// <summary>
        /// Creates the delegation conformance case for <paramref name="protocol"/>, or none for protocols without
        /// delegations.
        /// </summary>
        internal static IReadOnlyList<TestCaseDescriptor> CreateCases(ComplianceProtocol protocol, string? dockerSkipReason)
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            switch (protocol)
            {
                case ComplianceProtocol.NfsV40:
                    cases.Add(ComplianceCases.Conformance(
                        protocol,
                        "PynfsNfs40DelegationsAgainstOpenNfs",
                        "pynfs nfs4.0/testserver.py delegations writedelegations against the OpenNFS NFSv4.0 listener with delegations enabled; failures exactly match scripts/interop/pynfs/nfs40-deleg-expected-failures.txt",
                        token => RunAsync(protocol, "nfs4.0", 0, new[] { "delegations", "writedelegations" }, "nfs40-deleg", token),
                        dockerSkipReason));
                    break;
                case ComplianceProtocol.NfsV41:
                    cases.Add(ComplianceCases.Conformance(
                        protocol,
                        "PynfsNfs41DelegationsAgainstOpenNfs",
                        "pynfs nfs4.1/testserver.py --minorversion=1 deleg callback against the OpenNFS NFSv4.1 listener with delegations enabled; failures exactly match scripts/interop/pynfs/nfs41-deleg-expected-failures.txt",
                        token => RunAsync(protocol, "nfs4.1", 1, new[] { "deleg", "callback" }, "nfs41-deleg", token),
                        dockerSkipReason));
                    break;
                case ComplianceProtocol.NfsV42:
                    cases.Add(ComplianceCases.Conformance(
                        protocol,
                        "PynfsMinorVersion2DelegationsAgainstOpenNfs",
                        "pynfs nfs4.1/testserver.py --minorversion=2 deleg callback against the OpenNFS NFSv4.2 listener with delegations enabled; failures exactly match scripts/interop/pynfs/nfs42-deleg-expected-failures.txt",
                        token => RunAsync(protocol, "nfs4.1", 2, new[] { "deleg", "callback" }, "nfs42-deleg", token),
                        dockerSkipReason));
                    break;
            }

            return cases;
        }

        private static async Task RunAsync(
            ComplianceProtocol protocol,
            string suiteDirectory,
            int minorVersion,
            IReadOnlyList<string> selection,
            string listName,
            CancellationToken cancellationToken)
        {
            await using PynfsNfs40DelegationServer? nfs40Server = minorVersion == 0 ? PynfsNfs40DelegationServer.Start(Nfs40Lease, ConformancePorts.Allocate()) : null;
            await using ConformanceOpenNfsServer? server = minorVersion == 0
                ? null
                : await ConformanceOpenNfsServer.StartAsync(protocol, "pynfs-deleg", new NfsDelegationSettings { Enabled = true }, cancellationToken).ConfigureAwait(false);
            NfsV41DockerTarget target = nfs40Server is not null
                ? NfsV41DockerTarget.ForDockerHost(nfs40Server.NfsPort, "/")
                : NfsV41DockerTarget.ForDockerHost(server!.NfsPort, server.RemotePath);
            string label = "pynfs " + suiteDirectory + " --minorversion=" + minorVersion.ToString(CultureInfo.InvariantCulture) + " " + string.Join(" ", selection) + " against OpenNFS with delegations";
            string? selectionOverride = Environment.GetEnvironmentVariable("OPENNFS_PYNFS_SELECTION");
            if (!string.IsNullOrWhiteSpace(selectionOverride))
            {
                selection = selectionOverride.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            }

            NfsV41PynfsRunResult run = minorVersion == 0
                ? await RunNfs40Async(target, selection, nfs40Server!.HelperPort, cancellationToken).ConfigureAwait(false)
                : await NfsV41DockerRunner.RunPynfsAsync(target, suiteDirectory, minorVersion, ContainerPrefix, selection, _Timeout, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(run.ResultsJson))
            {
                throw new InvalidOperationException(
                    label + ": pynfs wrote no results JSON (exit code " + run.Container.ExitCode + ")."
                    + Environment.NewLine + "stdout:" + Environment.NewLine + ConformanceText.Tail(run.Container.StandardOutput)
                    + Environment.NewLine + "stderr:" + Environment.NewLine + ConformanceText.Tail(run.Container.StandardError));
            }

            string? resultsFile = Environment.GetEnvironmentVariable("OPENNFS_PYNFS_RESULTS_FILE");
            if (!string.IsNullOrWhiteSpace(resultsFile))
            {
                await File.WriteAllTextAsync(resultsFile, run.ResultsJson, cancellationToken).ConfigureAwait(false);
            }

            Dictionary<string, string> expected = NfsV41PynfsComparison.ReadExpectedFailures(PynfsRun.GetExpectedFailuresPath(listName));
            NfsV41PynfsComparison comparison = NfsV41PynfsComparison.Compare(run.ResultsJson, expected);
            string description = comparison.Describe(label);
            if (!comparison.IsSuccess || comparison.UnexpectedPasses.Count > 0)
            {
                throw new InvalidOperationException(
                    description + Environment.NewLine + "pynfs output (tail):" + Environment.NewLine + ConformanceText.Tail(run.Container.StandardOutput));
            }
        }

        private static async Task<NfsV41PynfsRunResult> RunNfs40Async(NfsV41DockerTarget target, IReadOnlyList<string> selection, int helperPort, CancellationToken cancellationToken)
        {
            await NfsV41DockerImages.EnsurePynfsAsync(cancellationToken).ConfigureAwait(false);
            string containerName = ContainerPrefix + "v40-" + Guid.NewGuid().ToString("N");
            int callbackBase = AllocateCallbackPorts();
            string callbackRange = callbackBase.ToString(CultureInfo.InvariantCulture) + "-" + (callbackBase + CallbackPortCount - 1).ToString(CultureInfo.InvariantCulture);
            StringBuilder command = new StringBuilder();
            command.Append("echo ").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(CreateCallbackPatch()))).Append(" | base64 -d > /tmp/onfs-cb-patch.py && ");
            command.Append("echo ").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(PynfsNfs40DelegationServer.CreateHelperScript()))).Append(" | base64 -d > /tmp/onfs-serverhelper.py && ");
            command.Append("python3 /tmp/onfs-cb-patch.py && cd nfs4.0 && ONFS_CB_PORT_BASE=").Append(callbackBase.ToString(CultureInfo.InvariantCulture));
            command.Append(" ONFS_CB_ADDRESS=127.0.0.1 ONFS_HELPER_HOST=").Append(target.ServerHost);
            command.Append(" ONFS_HELPER_PORT=").Append(helperPort.ToString(CultureInfo.InvariantCulture));
            command.Append(" python3 -u testserver.py ").Append(Quote(target.ToPynfsUrl()));
            command.Append(" --maketree --minorversion=0 --security=sys --serverhelper=python3 --serverhelperarg=/tmp/onfs-serverhelper.py --jsonout=").Append(ContainerResultsPath);
            for (int index = 0; index < selection.Count; index++)
            {
                command.Append(' ').Append(Quote(selection[index]));
            }

            string ports = "127.0.0.1:" + callbackRange + ":" + callbackRange;
            string localResultsPath = Path.Combine(Path.GetTempPath(), containerName + ".json");
            try
            {
                await DockerCli.RunCheckedAsync(
                    new List<string> { "create", "--name", containerName, "--add-host", "host.docker.internal:host-gateway", "--publish", ports, NfsV41DockerImages.PynfsImage, command.ToString() },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(1)).ConfigureAwait(false);
                DockerCommandResult run = await DockerCli.RunAsync(new List<string> { "start", "--attach", containerName }, cancellationToken, timeout: _Timeout).ConfigureAwait(false);
                string json = string.Empty;
                DockerCommandResult copy = await DockerCli.RunAsync(
                    new List<string> { "cp", containerName + ":" + ContainerResultsPath, localResultsPath },
                    cancellationToken,
                    timeout: TimeSpan.FromMinutes(1)).ConfigureAwait(false);
                if (copy.ExitCode == 0 && File.Exists(localResultsPath))
                {
                    json = await File.ReadAllTextAsync(localResultsPath, cancellationToken).ConfigureAwait(false);
                }

                return new NfsV41PynfsRunResult(run, json);
            }
            finally
            {
                await DockerContainerCleanup.RemoveAsync(containerName).ConfigureAwait(false);
                if (File.Exists(localResultsPath))
                {
                    File.Delete(localResultsPath);
                }
            }
        }

        /// <summary>
        /// Finds <see cref="CallbackPortCount"/> consecutive free host ports, aligned to a block of the reserved callback
        /// range, so two runs on one host (or a port Docker has not released yet) never collide.
        /// </summary>
        private static int AllocateCallbackPorts()
        {
            for (int first = FirstCallbackPort; first + CallbackPortCount - 1 <= LastCallbackPort; first += CallbackPortCount)
            {
                bool free = true;
                for (int port = first; port < first + CallbackPortCount && free; port++)
                {
                    free = IsLoopbackPortFree(port);
                }

                if (free)
                {
                    return first;
                }
            }

            throw new InvalidOperationException("No free block of " + CallbackPortCount + " TCP ports in the pynfs callback range " + FirstCallbackPort + "-" + LastCallbackPort + ".");
        }

        private static bool IsLoopbackPortFree(int port)
        {
            TcpListener? probe = null;
            try
            {
                probe = new TcpListener(IPAddress.Loopback, port);
                probe.Start();
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
            finally
            {
                probe?.Stop();
            }
        }

        private static string CreateCallbackPatch()
        {
            // Each pynfs nfs4.0 client object starts one callback server; number them from ONFS_CB_PORT_BASE and name
            // ONFS_CB_ADDRESS in SETCLIENTID instead of the container's own address.
            StringBuilder patch = new StringBuilder();
            patch.Append("p = '/opt/pynfs/nfs4.0/nfs4lib.py'\n");
            patch.Append("s = open(p).read()\n");
            patch.Append("s = s.replace('import threading\\n', 'import threading\\nimport os\\n_ONFS_CB_NEXT = [int(os.environ[\"ONFS_CB_PORT_BASE\"])]\\n', 1)\n");
            patch.Append("s = s.replace('        self.port = 0\\n        self.client = client\\n', '        self.port = _ONFS_CB_NEXT[0]\\n        _ONFS_CB_NEXT[0] += 1\\n        self.client = client\\n', 1)\n");
            patch.Append("s = s.replace('r_addr = self.ipaddress + self.cb_server.dotport', 'r_addr = os.fsencode(os.environ[\"ONFS_CB_ADDRESS\"]) + self.cb_server.dotport', 1)\n");
            patch.Append("assert '_ONFS_CB_NEXT[0] += 1' in s and 'ONFS_CB_ADDRESS' in s\n");
            patch.Append("open(p, 'w').write(s)\n");

            // DELEG9 builds its second callback address from the container's own address as well.
            patch.Append("p = '/opt/pynfs/nfs4.0/servertests/st_delegation.py'\n");
            patch.Append("s = open(p).read()\n");
            patch.Append("s = s.replace('r_addr = c.ipaddress + server.dotport', 'r_addr = os.fsencode(os.environ[\"ONFS_CB_ADDRESS\"]) + server.dotport', 1)\n");
            patch.Append("assert 'ONFS_CB_ADDRESS' in s\n");
            patch.Append("open(p, 'w').write(s)\n");
            return patch.ToString();
        }

        private static string Quote(string value)
        {
            return "'" + value.Replace("'", "'\"'\"'", StringComparison.Ordinal) + "'";
        }
    }
}
