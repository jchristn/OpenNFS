namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Client.Sessions;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;
    using static Test.Shared.TransportSuiteSupport;

    /// <summary>
    /// Single NFS port mode: NFSv3 and NFSv4.x on one listener, routed on RPC program version (RFC 5531 Section 9) and on the
    /// COMPOUND minorversion (RFC 7530 Section 16.2.3, RFC 8881 Section 2.7).
    /// </summary>
    internal static class SinglePortSuites
    {
        private const string SuiteId = "SinglePortSuites";

        internal static TestSuiteDescriptor Create()
        {
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Single NFS port (v3 and v4.x on one listener)",
                cases: new List<TestCaseDescriptor>
                {
                    Case(
                        "AllVersionsShareOnePort",
                        "With UseSingleNfsPort every enabled NFS version reports the same port and MOUNT keeps its own listener",
                        ExecuteAllVersionsShareOnePortAsync),
                    Case(
                        "V3AndV40AndV41ServeOnOnePort",
                        "NFSv3 READDIR, NFSv4.0 PUTROOTFH, and an NFSv4.1 session all succeed against the single port",
                        ExecuteServeAllVersionsAsync),
                    Case(
                        "UnsupportedProgramVersionGetsProgMismatchWithRange",
                        "An NFS call with version 2 or 5 gets PROG_MISMATCH carrying the lowest and highest enabled versions (RFC 5531 Section 9)",
                        ExecuteProgMismatchAsync),
                    Case(
                        "V3DisabledGetsProgMismatchFourToFour",
                        "With NFSv3 disabled a version 3 call gets PROG_MISMATCH low 4 high 4",
                        ExecuteV3DisabledAsync),
                    Case(
                        "OtherProgramGetsProgUnavail",
                        "A call for a program other than NFS on the single port gets PROG_UNAVAIL (RFC 5531 Section 9)",
                        ExecuteProgUnavailAsync),
                    Case(
                        "DisabledMinorVersionGetsMinorVersMismatchWithEmptyResults",
                        "A COMPOUND for a minor version that is not enabled gets NFS4ERR_MINOR_VERS_MISMATCH, the request tag, and a zero-length result array (RFC 7530 Section 16.2.3, RFC 8881 Section 2.7)",
                        ExecuteMinorVersionMismatchAsync),
                    Case(
                        "MinorVersMismatchTakesPrecedenceOverOperationErrors",
                        "NFS4ERR_MINOR_VERS_MISMATCH is returned even when the operation list holds an illegal opcode, because the server MUST NOT process any operation",
                        ExecuteMinorVersionPrecedenceAsync),
                    Case(
                        "EnabledMinorVersionIsDispatched",
                        "A COMPOUND for an enabled minor version (4.0) is dispatched to its handler and runs its operations",
                        ExecuteEnabledMinorVersionAsync),
                    Case(
                        "NullProcedureAnswersForBothVersions",
                        "NULL succeeds for program version 3 and version 4 on the single port",
                        ExecuteNullAsync),
                    Case(
                        "MalformedCompoundGetsGarbageArgs",
                        "A COMPOUND whose tag cannot be decoded gets GARBAGE_ARGS",
                        ExecuteGarbageArgsAsync),
                    Case(
                        "SinglePortSettingsValidateRange",
                        "OpenNfsServerApplicationOptions.SingleNfsPort defaults to 2049 and rejects values outside 0..65535",
                        ExecuteSettingsValidationAsync),
                });
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Integration, TestCategories.Automated },
                executeAsync: execute);
        }

        private static async Task ExecuteAllVersionsShareOnePortAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, singlePort: true, enable41: true, enable42: true).ConfigureAwait(false);
            OpenNfsServerApplication app = server.Application;
            int port = app.SingleNfsPort;
            if (port < 1 || app.NfsPort != port || app.Nfs40Port != port || app.Nfs41Port != port || app.Nfs42Port != port)
            {
                throw new InvalidOperationException(
                    "Expected every NFS version on port " + port + " but got v3 " + app.NfsPort + ", v4.0 " + app.Nfs40Port
                    + ", v4.1 " + app.Nfs41Port + ", v4.2 " + app.Nfs42Port + ".");
            }

            if (app.MountPort < 1 || app.MountPort == port)
            {
                throw new InvalidOperationException("Expected MOUNT on its own port, got " + app.MountPort + ".");
            }
        }

        private static async Task ExecuteServeAllVersionsAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, singlePort: true, enable41: true).ConfigureAwait(false);
            int port = server.Application.SingleNfsPort;
            IReadOnlyList<string> names = await MountAndListV3Async(server.Application.MountPort, port, null, cancellationToken).ConfigureAwait(false);
            if (!names.Contains("hello.txt"))
            {
                throw new InvalidOperationException("NFSv3 READDIR over the single port did not list hello.txt: " + string.Join(", ", names));
            }

            await using (OpenNfsClient v40 = new OpenNfsClientBuilder().WithServer("127.0.0.1", port).Build())
            {
                await v40.ConnectAsync(cancellationToken).ConfigureAwait(false);
                OpenNfsV40LookupResult root = await v40.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false);
                OpenNfsV40LookupResult data = await v40.Directories.LookupV40Async(root.ObjectFileHandle.ToArray(), "hello.txt", cancellationToken).ConfigureAwait(false);
                if (!root.IsSuccess || !data.IsSuccess)
                {
                    throw new InvalidOperationException("NFSv4.0 PUTROOTFH and LOOKUP over the single port failed.");
                }
            }

            await using OpenNfsV41ClientSession session = await ServerIdentitySuites.EstablishV41Async(port, cancellationToken).ConfigureAwait(false);
            if (session.SessionId.Count != 16)
            {
                throw new InvalidOperationException("NFSv4.1 CREATE_SESSION over the single port did not return a session.");
            }
        }

        private static async Task ExecuteProgMismatchAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, singlePort: true).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.SingleNfsPort, cancellationToken).ConfigureAwait(false);
            RequireProgMismatch(await connection.CallAsync(CreateNullCall(1, NfsProgram, 2), cancellationToken).ConfigureAwait(false), 3, 4, "NFS version 2");
            RequireProgMismatch(await connection.CallAsync(CreateNullCall(2, NfsProgram, 5), cancellationToken).ConfigureAwait(false), 3, 4, "NFS version 5");
            RequireAccepted(await connection.CallAsync(CreateNullCall(3, NfsProgram, 3), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "NFS version 3 after mismatch");
        }

        private static async Task ExecuteV3DisabledAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, singlePort: true, enableV3: false, enable41: true).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.SingleNfsPort, cancellationToken).ConfigureAwait(false);
            RequireProgMismatch(await connection.CallAsync(CreateNullCall(1, NfsProgram, 3), cancellationToken).ConfigureAwait(false), 4, 4, "NFS version 3 with v3 disabled");
            if (server.Application.NfsPort != 0)
            {
                throw new InvalidOperationException("NfsPort must be 0 when NFSv3 is disabled, got " + server.Application.NfsPort + ".");
            }
        }

        private static async Task ExecuteProgUnavailAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, singlePort: true).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.SingleNfsPort, cancellationToken).ConfigureAwait(false);
            RequireAccepted(await connection.CallAsync(CreateNullCall(1, MountProgram, 3), cancellationToken).ConfigureAwait(false), accept_stat.PROG_UNAVAIL, "MOUNT on the NFS port");
        }

        private static async Task ExecuteMinorVersionMismatchAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, singlePort: true, enable41: false, enable42: false).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.SingleNfsPort, cancellationToken).ConfigureAwait(false);
            foreach (uint minor in new uint[] { 1, 2, 3, 99 })
            {
                string tag = "minor-" + minor;
                RpcMessageEnvelope reply = await connection.CallAsync(CreateCompoundCall(10 + minor, EncodeCompound(tag, minor, OpPutRootFh, OpGetFh)), cancellationToken).ConfigureAwait(false);
                CompoundHeader header = ReadCompoundHeader(reply, "COMPOUND minorversion " + minor);
                if (header.Status != Nfs4ErrMinorVersMismatch || header.Tag != tag || header.ResultCount != 0 || header.RemainingBytes != 0)
                {
                    throw new InvalidOperationException(
                        "Minor version " + minor + ": expected status 10021, tag '" + tag + "', zero results; got status " + header.Status
                        + ", tag '" + header.Tag + "', " + header.ResultCount + " results, " + header.RemainingBytes + " trailing bytes.");
                }
            }
        }

        private static async Task ExecuteMinorVersionPrecedenceAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, singlePort: true).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.SingleNfsPort, cancellationToken).ConfigureAwait(false);
            const uint IllegalOperation = 10044;
            RpcMessageEnvelope reply = await connection.CallAsync(CreateCompoundCall(5, EncodeCompound("bad-ops", 1, IllegalOperation, IllegalOperation)), cancellationToken).ConfigureAwait(false);
            CompoundHeader header = ReadCompoundHeader(reply, "COMPOUND with illegal ops for minor 1");
            if (header.Status != Nfs4ErrMinorVersMismatch || header.ResultCount != 0)
            {
                throw new InvalidOperationException("Expected NFS4ERR_MINOR_VERS_MISMATCH with no results, got " + header.Status + " with " + header.ResultCount + " results.");
            }
        }

        private static async Task ExecuteEnabledMinorVersionAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, singlePort: true).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.SingleNfsPort, cancellationToken).ConfigureAwait(false);
            RpcMessageEnvelope reply = await connection.CallAsync(CreateCompoundCall(6, EncodeCompound("v40", 0, OpPutRootFh, OpGetFh)), cancellationToken).ConfigureAwait(false);
            CompoundHeader header = ReadCompoundHeader(reply, "COMPOUND minorversion 0");
            if (header.Status != Nfs4Ok || header.Tag != "v40" || header.ResultCount != 2)
            {
                throw new InvalidOperationException("Expected NFS4_OK with two results for PUTROOTFH+GETFH, got " + header.Status + " with " + header.ResultCount + " results.");
            }
        }

        private static async Task ExecuteNullAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, singlePort: true, enable40: false, enable41: true).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.SingleNfsPort, cancellationToken).ConfigureAwait(false);
            RequireAccepted(await connection.CallAsync(CreateNullCall(1, NfsProgram, 3), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "NULL v3");
            RequireAccepted(await connection.CallAsync(CreateNullCall(2, NfsProgram, 4), cancellationToken).ConfigureAwait(false), accept_stat.SUCCESS, "NULL v4 (only 4.1 enabled)");
        }

        private static async Task ExecuteGarbageArgsAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken, singlePort: true).ConfigureAwait(false);
            await using RawRpcTestConnection connection = await RawRpcTestConnection.ConnectAsync(server.Application.SingleNfsPort, cancellationToken).ConfigureAwait(false);
            byte[] truncated = new byte[] { 0, 0, 0, 40, 1, 2 };
            RequireAccepted(await connection.CallAsync(CreateCompoundCall(7, truncated), cancellationToken).ConfigureAwait(false), accept_stat.GARBAGE_ARGS, "truncated COMPOUND");
        }

        private static async Task ExecuteSettingsValidationAsync(CancellationToken cancellationToken)
        {
            OpenNfsServerApplicationOptions defaults = new OpenNfsServerApplicationOptions();
            if (defaults.UseSingleNfsPort || defaults.SingleNfsPort != 2049)
            {
                throw new InvalidOperationException("Expected UseSingleNfsPort false and SingleNfsPort 2049 by default.");
            }

            foreach (int invalid in new[] { -1, 65536 })
            {
                bool threw = false;
                try
                {
                    OpenNfsServerApplication application = new OpenNfsServerBuilder()
                        .UseLocalFileSystem()
                        .AddExport("/data", System.IO.Path.GetTempPath())
                        .BuildApplication(new OpenNfsServerApplicationOptions { UseSingleNfsPort = true, SingleNfsPort = invalid, ListenerAddress = "127.0.0.1" });
                    await application.DisposeAsync().ConfigureAwait(false);
                }
                catch (ArgumentOutOfRangeException)
                {
                    threw = true;
                }

                if (!threw)
                {
                    throw new InvalidOperationException("SingleNfsPort " + invalid + " was accepted.");
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
    }
}
