namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// External conformance runs in Docker (pynfs, Connectathon, nfstest), each compared with a checked-in
    /// expected-failures list. The runs for a protocol version join that version's compliance suite.
    /// A run passes only when its failures are exactly the listed ones. The cases skip with the Docker probe's
    /// reason when Docker or privileged containers are unavailable.
    /// </summary>
    internal static class ConformanceComplianceCases
    {
        /// <summary>
        /// Why the NFSv4.2 pynfs case does not run: see <c>scripts/interop/pynfs/nfs42-expected-failures.txt</c>.
        /// </summary>
        internal const string Nfs42PynfsSkipReason =
            "pynfs --maketree cannot build its tree on the NFSv4.2 listener: CREATE and OPEN are NFS4ERR_NOTSUPP there (see scripts/interop/pynfs/nfs42-expected-failures.txt)";

        /// <summary>
        /// Creates the conformance cases for one protocol version.
        /// </summary>
        /// <param name="protocol">Protocol version.</param>
        /// <returns>The cases; empty when no external suite covers the version.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create(ComplianceProtocol protocol)
        {
            string? dockerSkipReason = NfsV41DockerEnvironment.IsAvailable ? null : NfsV41DockerEnvironment.SkipReason;
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            switch (protocol)
            {
                case ComplianceProtocol.NfsV3:
                    cases.Add(Cthon(protocol, "cthon04-nfsv3", dockerSkipReason));
                    cases.Add(CthonKnfsd(protocol, "cthon04-knfsd-nfsv3", dockerSkipReason));
                    cases.AddRange(NfstestRun.CreateCases(protocol, dockerSkipReason));
                    break;
                case ComplianceProtocol.NfsV40:
                    cases.Add(ComplianceCases.Conformance(
                        protocol,
                        "PynfsNfs40AllAgainstOpenNfs",
                        "pynfs nfs4.0/testserver.py all noCOMP6 against the OpenNFS NFSv4.0 listener; failures exactly match scripts/interop/pynfs/nfs40-expected-failures.txt",
                        token => RunPynfsAsync(protocol, "pynfs nfs4.0 all", "nfs4.0", 0, new[] { "all", "noCOMP6" }, "nfs40", token),
                        dockerSkipReason));
                    cases.Add(Cthon(protocol, "cthon04-nfsv40", dockerSkipReason));
                    cases.AddRange(NfstestRun.CreateCases(protocol, dockerSkipReason));
                    break;
                case ComplianceProtocol.NfsV41:
                    cases.Add(ComplianceCases.Conformance(
                        protocol,
                        "PynfsNfs41AllAgainstOpenNfs",
                        "pynfs nfs4.1/testserver.py --minorversion=1 all against the OpenNFS NFSv4.1 listener; failures exactly match scripts/interop/pynfs/nfs41-expected-failures.txt",
                        token => RunPynfsAsync(protocol, "pynfs nfs4.1 all", "nfs4.1", 1, new[] { "all" }, "nfs41", token),
                        dockerSkipReason));
                    cases.Add(Cthon(protocol, "cthon04-nfsv41", dockerSkipReason));
                    cases.Add(CthonKnfsd(protocol, "cthon04-knfsd-nfsv41", dockerSkipReason));
                    cases.AddRange(NfstestRun.CreateCases(protocol, dockerSkipReason));
                    break;
                case ComplianceProtocol.NfsV42:
                    cases.Add(ComplianceCases.Conformance(
                        protocol,
                        "PynfsMinorVersion2AgainstOpenNfs",
                        "pynfs nfs4.1/testserver.py --minorversion=2 all sparse copy xattr against the OpenNFS NFSv4.2 listener; failures exactly match scripts/interop/pynfs/nfs42-expected-failures.txt",
                        token => RunPynfsAsync(protocol, "pynfs nfs4.1 --minorversion=2", "nfs4.1", 2, new[] { "all", "sparse", "copy", "xattr" }, "nfs42", token),
                        dockerSkipReason ?? Nfs42PynfsSkipReason));
                    cases.Add(Cthon(protocol, "cthon04-nfsv42", dockerSkipReason));
                    break;
            }

            return cases;
        }

        private static TestCaseDescriptor Cthon(ComplianceProtocol protocol, string listName, string? dockerSkipReason)
        {
            return ComplianceCases.Conformance(
                protocol,
                "Cthon04AgainstOpenNfs",
                "Connectathon cthon04 basic, general, special and lock over a Linux kernel " + ConformanceMountOptions.Build(protocol, 0, 0).Split(',')[0]
                    + " mount of OpenNFS; failures exactly match scripts/interop/connectathon/" + listName + "-expected-failures.txt",
                token => RunCthonAgainstOpenNfsAsync(protocol, listName, token),
                dockerSkipReason);
        }

        private static TestCaseDescriptor CthonKnfsd(ComplianceProtocol protocol, string listName, string? dockerSkipReason)
        {
            return ComplianceCases.Conformance(
                protocol,
                "Cthon04AgainstKnfsdHarnessSelfCheck",
                "Harness self-check: cthon04 over a Linux kernel " + ConformanceMountOptions.Build(protocol, 0, 0).Split(',')[0]
                    + " mount of the Linux kernel NFS server; failures exactly match scripts/interop/connectathon/" + listName + "-expected-failures.txt",
                token => RunCthonAgainstKnfsdAsync(protocol, listName, token),
                dockerSkipReason);
        }

        private static async Task RunPynfsAsync(
            ComplianceProtocol protocol,
            string label,
            string suiteDirectory,
            int minorVersion,
            IReadOnlyList<string> selection,
            string listName,
            CancellationToken cancellationToken)
        {
            await using ConformanceOpenNfsServer server = await ConformanceOpenNfsServer.StartAsync(protocol, "pynfs", cancellationToken).ConfigureAwait(false);
            NfsV41DockerTarget target = NfsV41DockerTarget.ForDockerHost(server.NfsPort, server.RemotePath);
            string? selectionOverride = Environment.GetEnvironmentVariable("OPENNFS_PYNFS_SELECTION");
            if (!string.IsNullOrWhiteSpace(selectionOverride))
            {
                // Targeted reruns while fixing: the comparison then reports listed tests that were not run as passes.
                selection = selectionOverride.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            }

            _ = await PynfsRun.RunAsync(label + " against OpenNFS", target, suiteDirectory, minorVersion, selection, listName, cancellationToken).ConfigureAwait(false);
        }

        private static async Task RunCthonAgainstOpenNfsAsync(ComplianceProtocol protocol, string listName, CancellationToken cancellationToken)
        {
            await using ConformanceOpenNfsServer server = await ConformanceOpenNfsServer.StartAsync(protocol, "cthon04", cancellationToken).ConfigureAwait(false);
            string options = server.GetMountOptions();
            _ = await ConnectathonRun.RunAsync(
                "cthon04 " + options.Split(',')[0] + " against OpenNFS",
                "host.docker.internal",
                server.RemotePath,
                options,
                null,
                listName,
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task RunCthonAgainstKnfsdAsync(ComplianceProtocol protocol, string listName, CancellationToken cancellationToken)
        {
            await using ConformanceKnfsdPeer peer = await ConformanceKnfsdPeer.StartAsync(cancellationToken).ConfigureAwait(false);
            string options = ConformanceMountOptions.Build(protocol, 0, 0);
            _ = await ConnectathonRun.RunAsync(
                "cthon04 " + options.Split(',')[0] + " against knfsd",
                peer.ContainerName,
                protocol == ComplianceProtocol.NfsV3 ? peer.V3ExportPath : "/",
                options,
                peer.NetworkName,
                listName,
                cancellationToken).ConfigureAwait(false);
        }
    }
}
