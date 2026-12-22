namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// NetApp nfstest runs (<c>scripts/interop/nfstest/run-nfstest.sh</c>) in a privileged container against OpenNFS:
    /// nfstest_posix for NFSv3, NFSv4.0 and NFSv4.1, and nfstest_lock and the basic group of nfstest_delegation for NFSv4.1
    /// (the recall group runs for over an hour, each test waiting out a recall, and is not run). Each run is
    /// compared per nfstest test with <c>scripts/interop/nfstest/&lt;program&gt;-&lt;version&gt;-expected-failures.txt</c>.
    /// </summary>
    internal static class NfstestRun
    {
        /// <summary>Driver script, relative to the repository root.</summary>
        internal const string ScriptRelativePath = "scripts/interop/nfstest/run-nfstest.sh";

        private static readonly TimeSpan _Timeout = TimeSpan.FromMinutes(60);

        /// <summary>
        /// Creates the nfstest cases for a protocol version.
        /// </summary>
        /// <param name="protocol">Protocol version.</param>
        /// <param name="skipReason">Docker skip reason, or null.</param>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> CreateCases(ComplianceProtocol protocol, string? skipReason)
        {
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>();
            if (protocol == ComplianceProtocol.NfsV3 || protocol == ComplianceProtocol.NfsV40 || protocol == ComplianceProtocol.NfsV41)
            {
                cases.Add(Create(protocol, "nfstest_posix", "NfstestPosixAgainstOpenNfs", skipReason));
            }

            if (protocol == ComplianceProtocol.NfsV41)
            {
                cases.Add(Create(protocol, "nfstest_lock", "NfstestLockAgainstOpenNfs", skipReason));
                cases.Add(Create(protocol, "nfstest_delegation", "NfstestDelegationAgainstOpenNfs", skipReason));
                cases.Add(ComplianceCases.Conformance(
                    protocol,
                    "NfstestPosixAgainstKnfsdHarnessSelfCheck",
                    "Harness self-check: NetApp nfstest_posix over a Linux kernel vers=4.1 mount of the Linux kernel NFS server; failures exactly match scripts/interop/nfstest/nfstest_posix-knfsd-nfsv41-expected-failures.txt",
                    token => RunAgainstKnfsdAsync(protocol, "nfstest_posix", "nfstest_posix-knfsd-nfsv41", token),
                    skipReason));
            }

            return cases;
        }

        /// <summary>
        /// Gets the expected-failures list name of a program and version, for example <c>nfstest_posix-nfsv41</c>.
        /// </summary>
        /// <param name="program">nfstest program.</param>
        /// <param name="protocol">Protocol version.</param>
        /// <returns>The list name.</returns>
        internal static string GetListName(string program, ComplianceProtocol protocol)
        {
            return program + "-" + GetVersionTag(protocol);
        }

        private static TestCaseDescriptor Create(ComplianceProtocol protocol, string program, string caseId, string? skipReason)
        {
            string listName = GetListName(program, protocol);
            return ComplianceCases.Conformance(
                protocol,
                caseId,
                "NetApp " + program + " over a Linux kernel vers=" + GetNfsVersion(protocol) + " mount of OpenNFS; failures exactly match scripts/interop/nfstest/"
                    + listName + "-expected-failures.txt",
                token => RunAsync(protocol, program, listName, token),
                skipReason);
        }

        private static async Task RunAsync(ComplianceProtocol protocol, string program, string listName, CancellationToken cancellationToken)
        {
            await ConformanceImages.EnsureNfstestAsync(cancellationToken).ConfigureAwait(false);
            await using ConformanceOpenNfsServer server = await ConformanceOpenNfsServer.StartAsync(protocol, "nfstest", cancellationToken).ConfigureAwait(false);
            List<string> extra = new List<string>();
            if (string.Equals(program, "nfstest_delegation", StringComparison.Ordinal))
            {
                extra.Add("--runtest=basic");
            }

            if (protocol == ComplianceProtocol.NfsV3)
            {
                extra.Add("--mtopts=soft,timeo=600,retrans=2,rsize=65536,wsize=65536,nolock,mountproto=tcp,mountport=" + ConformanceContainer.FormatPort(server.MountPort));
            }

            await RunAndCompareAsync(
                program + " vers=" + GetNfsVersion(protocol) + " against OpenNFS",
                program,
                "host.docker.internal",
                server.RemotePath,
                GetNfsVersion(protocol),
                server.NfsPort,
                extra,
                null,
                listName,
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task RunAgainstKnfsdAsync(ComplianceProtocol protocol, string program, string listName, CancellationToken cancellationToken)
        {
            await ConformanceImages.EnsureNfstestAsync(cancellationToken).ConfigureAwait(false);
            await using ConformanceKnfsdPeer peer = await ConformanceKnfsdPeer.StartAsync(cancellationToken).ConfigureAwait(false);
            await RunAndCompareAsync(
                program + " vers=" + GetNfsVersion(protocol) + " against knfsd",
                program,
                peer.ContainerName,
                "/",
                GetNfsVersion(protocol),
                2049,
                new List<string>(),
                peer.NetworkName,
                listName,
                cancellationToken).ConfigureAwait(false);
        }

        private static async Task RunAndCompareAsync(
            string label,
            string program,
            string server,
            string export,
            string version,
            int port,
            IReadOnlyList<string> extraOptions,
            string? networkName,
            string listName,
            CancellationToken cancellationToken)
        {
            Dictionary<string, string> expected = NfsV41PynfsComparison.ReadExpectedFailures(
                Path.Combine(RepositoryPaths.GetRepositoryRoot(), "scripts", "interop", "nfstest", listName + "-expected-failures.txt"));
            List<string> arguments = new List<string> { program, server, export, version, ConformanceContainer.FormatPort(port) };
            arguments.AddRange(extraOptions);
            DockerCommandResult result = await ConformanceContainer.RunScriptAsync(
                ConformanceImages.NfstestImage,
                "onfs-comp-conf-nfstest-",
                ScriptRelativePath,
                arguments,
                networkName,
                _Timeout,
                cancellationToken).ConfigureAwait(false);
            string logPath = await ConformanceText.SaveLogAsync(label, result.StandardOutput, cancellationToken).ConfigureAwait(false);
            if (!result.StandardOutput.Contains("NFSTEST DONE", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    label + ": the nfstest driver did not finish (exit code " + result.ExitCode + "). Full output: " + logPath
                    + Environment.NewLine + ConformanceText.Tail(result.StandardOutput) + Environment.NewLine + ConformanceText.Tail(result.StandardError));
            }

            ConformanceOutcome outcome = ConformanceOutcome.Parse(result.StandardOutput, "NFSTEST");
            if (outcome.Results.Count == 0)
            {
                throw new InvalidOperationException(label + ": nfstest reported no tests. Full output: " + logPath + Environment.NewLine + ConformanceText.Tail(result.StandardOutput));
            }

            ConformanceComparison comparison = ConformanceComparison.Compare(label, outcome, expected);
            Console.WriteLine(comparison.Describe());
            Console.WriteLine("Full output: " + logPath);
            if (!comparison.IsSuccess)
            {
                throw new InvalidOperationException(comparison.Describe() + Environment.NewLine + "Full output: " + logPath);
            }
        }

        private static string GetNfsVersion(ComplianceProtocol protocol)
        {
            switch (protocol)
            {
                case ComplianceProtocol.NfsV3: return "3";
                case ComplianceProtocol.NfsV40: return "4.0";
                case ComplianceProtocol.NfsV41: return "4.1";
                default: return "4.2";
            }
        }

        private static string GetVersionTag(ComplianceProtocol protocol)
        {
            switch (protocol)
            {
                case ComplianceProtocol.NfsV3: return "nfsv3";
                case ComplianceProtocol.NfsV40: return "nfsv40";
                case ComplianceProtocol.NfsV41: return "nfsv41";
                default: return "nfsv42";
            }
        }
    }
}
