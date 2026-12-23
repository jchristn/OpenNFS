namespace Test.Shared.Compliance
{
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcBind;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Xdr;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Compliance cases for port mapper version 2 (RFC 1833 Section 3), in the suite <c>ComplianceProtocols.GetSuiteId(ComplianceProtocol.PortmapV2)</c>.
    /// </summary>
    internal static class PortmapV2ComplianceCases
    {
        private const uint Version = 2;

        /// <summary>
        /// Creates the cases.
        /// </summary>
        /// <returns>The cases.</returns>
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            ComplianceProtocol p = ComplianceProtocol.PortmapV2;
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(p, "NullTakesNoArgumentsAndReturnsNothing",
                    "PMAPPROC_NULL returns SUCCESS with no result bytes; NULL with arguments gets GARBAGE_ARGS (RFC 1833 3.2, RFC 5531 9)",
                    new[] { "PMAPPROC_NULL" }, NullAsync),
                ComplianceCases.Server(p, "SetGetportUnsetDumpLifecycle",
                    "SET establishes (prog, vers, prot) once and refuses a second mapping for it, even an identical one; GETPORT ignores the port field and returns 0 when unregistered; DUMP lists exactly the mappings; UNSET ignores prot and port and removes every protocol (RFC 1833 3.2)",
                    new[] { "PMAPPROC_SET", "PMAPPROC_GETPORT", "PMAPPROC_DUMP", "PMAPPROC_UNSET" }, LifecycleAsync),
                ComplianceCases.Server(p, "SetAndUnsetRefuseUnknownProtocolsAndRemoteCallers",
                    "SET with a prot other than IPPROTO_TCP or IPPROTO_UDP returns FALSE, and SET and UNSET from another machine return FALSE without changing the map (RFC 1833 2.2.2, 3.2)",
                    new[] { "PMAPPROC_SET", "PMAPPROC_UNSET" }, RefusalsAsync),
                ComplianceCases.Server(p, "TruncatedArgumentsGetGarbageArgs",
                    "SET, UNSET and GETPORT with a truncated mapping, and DUMP with arguments, get GARBAGE_ARGS (RFC 5531 9)",
                    new[] { "PMAPPROC_SET", "PMAPPROC_UNSET", "PMAPPROC_GETPORT", "PMAPPROC_DUMP" }, GarbageAsync),
                ComplianceCases.Server(p, "CallitIsDeclinedWithProcUnavail",
                    "PMAPPROC_CALLIT is declined with PROC_UNAVAIL and nothing is forwarded (RFC 1833 3.2, RFC 5531 9)",
                    new[] { "PMAPPROC_CALLIT" }, CallitAsync, errors: new[] { "PMAPPROC_CALLIT:PROC_UNAVAIL" }),
                ComplianceCases.Client(p, "ClientDiscoversPortsWithGetport",
                    "OpenNFS.Client with portmapper discovery asks PMAPPROC_GETPORT over TCP for MOUNT v3 and NFSv3 and mounts through the answers (RFC 1833 3.2)",
                    new[] { "PMAPPROC_GETPORT" }, ClientDiscoveryAsync),
                ComplianceCases.Xdr(p, "NullArgumentsAndResultsAreVoid",
                    "PMAPPROC_NULL arguments and results are void: a call and reply carry no procedure bytes after the header (RFC 1833 3.1)",
                    new[] { "PMAPPROC_NULL" }, XdrNullAsync),
                ComplianceCases.Xdr(p, "MappingBoolAndUintRoundTrip",
                    "mapping encodes as four unsigned ints, bool as 0 or 1, unsigned int as one word; truncated mappings and bools other than 0 or 1 do not decode (RFC 1833 3.1, RFC 4506 4.4)",
                    new[] { "PMAPPROC_SET", "PMAPPROC_UNSET", "PMAPPROC_GETPORT" }, XdrMappingAsync),
                ComplianceCases.Xdr(p, "PmaplistRoundTrip",
                    "pmaplist encodes as optional-data: TRUE before each mapping and FALSE after the last; the empty list is a single FALSE (RFC 1833 3.1, RFC 4506 4.19)",
                    new[] { "PMAPPROC_DUMP" }, XdrPmaplistAsync),
                ComplianceCases.Xdr(p, "CallArgsAndCallResultRoundTrip",
                    "call_args and call_result round-trip with padded variable opaque bodies (RFC 1833 3.1, RFC 4506 4.10)",
                    new[] { "PMAPPROC_CALLIT" }, XdrCallitAsync),
            };
        }

        private static Task NullAsync(CancellationToken cancellationToken)
        {
            RpcBindService service = new RpcBindService();
            RpcBindComplianceHarness.Void(RpcBindComplianceHarness.Call(service, Version, 0, System.Array.Empty<byte>()), "PMAPPROC_NULL");
            TransportSuiteSupport.RequireAccepted(RpcBindComplianceHarness.Call(service, Version, 0, new byte[4]), accept_stat.GARBAGE_ARGS, "PMAPPROC_NULL with arguments");
            return Task.CompletedTask;
        }

        private static Task LifecycleAsync(CancellationToken cancellationToken)
        {
            RpcBindService service = new RpcBindService();
            RequireBool(service, 1, RpcBindComplianceHarness.EncodeMapping(100003, 3, RpcBindComplianceHarness.Tcp, 2049), true, "SET (100003, 3, tcp, 2049)");
            RequireBool(service, 1, RpcBindComplianceHarness.EncodeMapping(100003, 3, RpcBindComplianceHarness.Tcp, 2049), false, "SET of the identical mapping again");
            RequireBool(service, 1, RpcBindComplianceHarness.EncodeMapping(100003, 3, RpcBindComplianceHarness.Tcp, 3049), false, "SET (100003, 3, tcp) with another port");
            RequireBool(service, 1, RpcBindComplianceHarness.EncodeMapping(100003, 3, RpcBindComplianceHarness.Udp, 2050), true, "SET (100003, 3, udp, 2050)");
            RequireBool(service, 1, RpcBindComplianceHarness.EncodeMapping(100005, 3, RpcBindComplianceHarness.Tcp, 20048), true, "SET (100005, 3, tcp, 20048)");
            RequirePort(service, 100003, 3, RpcBindComplianceHarness.Tcp, 2049, "GETPORT (100003, 3, tcp)");
            RequirePort(service, 100003, 3, RpcBindComplianceHarness.Udp, 2050, "GETPORT (100003, 3, udp)");
            RequirePort(service, 100003, 4, RpcBindComplianceHarness.Tcp, 0, "GETPORT (100003, 4, tcp), not registered");
            RequirePort(service, 100099, 1, RpcBindComplianceHarness.Tcp, 0, "GETPORT of an unregistered program");

            IReadOnlyList<mapping> dump = Dump(service);
            RpcBindComplianceHarness.Require(dump.Count == 3, "DUMP listed " + dump.Count + " mappings, expected 3");
            RequireListed(dump, 100003, 3, RpcBindComplianceHarness.Tcp, 2049);
            RequireListed(dump, 100003, 3, RpcBindComplianceHarness.Udp, 2050);
            RequireListed(dump, 100005, 3, RpcBindComplianceHarness.Tcp, 20048);

            RequireBool(service, 2, RpcBindComplianceHarness.EncodeMapping(100003, 3, 0, 0), true, "UNSET (100003, 3) with prot 0 and port 0");
            RequirePort(service, 100003, 3, RpcBindComplianceHarness.Tcp, 0, "GETPORT (100003, 3, tcp) after UNSET");
            RequirePort(service, 100003, 3, RpcBindComplianceHarness.Udp, 0, "GETPORT (100003, 3, udp) after UNSET");
            RequireBool(service, 2, RpcBindComplianceHarness.EncodeMapping(100003, 3, RpcBindComplianceHarness.Tcp, 2049), false, "UNSET of a mapping that is gone");
            dump = Dump(service);
            RpcBindComplianceHarness.Require(dump.Count == 1 && dump[0].prog == 100005, "DUMP after UNSET did not list only MOUNT");
            RequireBool(service, 2, RpcBindComplianceHarness.EncodeMapping(100005, 3, RpcBindComplianceHarness.Tcp, 0), true, "UNSET (100005, 3)");
            RpcBindComplianceHarness.Require(Dump(service).Count == 0, "DUMP of an empty map is not empty");
            return Task.CompletedTask;
        }

        private static Task RefusalsAsync(CancellationToken cancellationToken)
        {
            RpcBindService service = new RpcBindService();
            RequireBool(service, 1, RpcBindComplianceHarness.EncodeMapping(100003, 3, 99, 2049), false, "SET with prot 99");
            RequireBool(service, 1, RpcBindComplianceHarness.EncodeMapping(100003, 3, RpcBindComplianceHarness.Tcp, 2049), false, "SET from another machine", RpcBindComplianceHarness.RemoteTcp);
            RpcBindComplianceHarness.Require(Dump(service).Count == 0, "a refused SET changed the map");
            RequireBool(service, 1, RpcBindComplianceHarness.EncodeMapping(100003, 3, RpcBindComplianceHarness.Tcp, 2049), true, "SET from the same machine");
            RequireBool(service, 2, RpcBindComplianceHarness.EncodeMapping(100003, 3, RpcBindComplianceHarness.Tcp, 2049), false, "UNSET from another machine", RpcBindComplianceHarness.RemoteTcp);
            RequirePort(service, 100003, 3, RpcBindComplianceHarness.Tcp, 2049, "GETPORT from another machine after its refused UNSET", RpcBindComplianceHarness.RemoteTcp);
            return Task.CompletedTask;
        }

        private static Task GarbageAsync(CancellationToken cancellationToken)
        {
            RpcBindService service = new RpcBindService();
            byte[] truncated = RpcBindComplianceXdr.Words(100003, 3, 6);
            for (uint procedure = 1; procedure <= 3; procedure++)
            {
                TransportSuiteSupport.RequireAccepted(RpcBindComplianceHarness.Call(service, Version, procedure, truncated), accept_stat.GARBAGE_ARGS, "procedure " + procedure + " with a 12-byte mapping");
            }

            TransportSuiteSupport.RequireAccepted(RpcBindComplianceHarness.Call(service, Version, 4, new byte[4]), accept_stat.GARBAGE_ARGS, "PMAPPROC_DUMP with arguments");
            return Task.CompletedTask;
        }

        private static Task CallitAsync(CancellationToken cancellationToken)
        {
            RpcBindService service = new RpcBindService();
            byte[] arguments = RpcBindComplianceHarness.Encode(new call_args { prog = 100003, vers = 3, proc = 0, args = System.Array.Empty<byte>() }, static (writer, value) => value.WriteTo(writer));
            RpcMessageEnvelope reply = RpcBindComplianceHarness.Call(service, Version, 5, arguments);
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.PROC_UNAVAIL, "PMAPPROC_CALLIT");
            RpcBindComplianceHarness.Require(reply.ProcedurePayload.Length == 0, "PROC_UNAVAIL carries result bytes");
            return Task.CompletedTask;
        }

        private static async Task ClientDiscoveryAsync(CancellationToken cancellationToken)
        {
            await using TransportTestServer server = await TransportTestServer.StartAsync(cancellationToken).ConfigureAwait(false);
            RpcBindService service = new RpcBindService();
            RequireBool(service, 1, RpcBindComplianceHarness.EncodeMapping(100005, 3, RpcBindComplianceHarness.Tcp, (uint)server.Application.MountPort), true, "SET MOUNT");
            RequireBool(service, 1, RpcBindComplianceHarness.EncodeMapping(100003, 3, RpcBindComplianceHarness.Tcp, (uint)server.Application.NfsPort), true, "SET NFS");
            await using RpcBindComplianceTcpListener listener = RpcBindComplianceTcpListener.Start(service);
            await using OpenNfsClient client = new OpenNfsClientBuilder()
                .WithServer("127.0.0.1")
                .WithPortmapperDiscovery()
                .WithPortmapperPort(listener.Port)
                .Build();
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            RpcBindComplianceHarness.Require(client.DiscoveredMountEndpoint?.Port == server.Application.MountPort, "the client did not discover the MOUNT port");
            RpcBindComplianceHarness.Require(client.DiscoveredNfsEndpoint?.Port == server.Application.NfsPort, "the client did not discover the NFS port");
            OpenNfsMountV3Result mount = await client.Exports.MountV3Async("/data", cancellationToken).ConfigureAwait(false);
            RpcBindComplianceHarness.Require(mount.IsSuccess, "MOUNT through the discovered port failed");
            RpcBindComplianceHarness.Require(listener.Calls == 2, "the client made " + listener.Calls + " port mapper calls, expected one GETPORT per program");
        }

        private static Task XdrNullAsync(CancellationToken cancellationToken)
        {
            RpcMessageEnvelope call = RpcMessageFactory.CreateCall(1, RpcBindComplianceHarness.Program, Version, 0);
            byte[] encoded = RpcMessageCodec.Encode(call);
            RpcBindComplianceHarness.Require(encoded.Length == 40, "a NULL call with AUTH_NONE encoded to " + encoded.Length + " bytes, expected the 40-byte header alone");
            RpcMessageEnvelope decoded = RpcMessageCodec.Decode(encoded);
            RpcBindComplianceHarness.Require(decoded.ProcedurePayload.Length == 0 && decoded.Header.body?.cbody?.proc == 0 && decoded.Header.body.cbody.prog == RpcBindComplianceHarness.Program, "the NULL call did not decode back");
            byte[] reply = RpcMessageCodec.Encode(RpcMessageFactory.CreateAcceptedReply(1, accept_stat.SUCCESS));
            RpcBindComplianceHarness.Require(reply.Length == 24, "a void SUCCESS reply encoded to " + reply.Length + " bytes, expected 24");
            return Task.CompletedTask;
        }

        private static Task XdrMappingAsync(CancellationToken cancellationToken)
        {
            mapping value = RpcBindComplianceXdr.RoundTrip(
                "mapping",
                new mapping { prog = 100003, vers = 3, prot = 6, port = 2049 },
                static (writer, item) => item.WriteTo(writer),
                mapping.ReadFrom,
                RpcBindComplianceXdr.Words(100003, 3, 6, 2049));
            RpcBindComplianceHarness.Require(value.prog == 100003 && value.vers == 3 && value.prot == 6 && value.port == 2049, "mapping fields changed");
            RpcBindComplianceXdr.RequireRejected("a 12-byte mapping", RpcBindComplianceXdr.Words(100003, 3, 6), mapping.ReadFrom);
            RpcBindComplianceXdr.RoundTrip("bool TRUE", true, static (writer, item) => writer.WriteBoolean(item), static reader => reader.ReadBoolean(), RpcBindComplianceXdr.Words(1));
            RpcBindComplianceXdr.RoundTrip("bool FALSE", false, static (writer, item) => writer.WriteBoolean(item), static reader => reader.ReadBoolean(), RpcBindComplianceXdr.Words(0));
            RpcBindComplianceXdr.RequireRejected("bool 2", RpcBindComplianceXdr.Words(2), static reader => reader.ReadBoolean());
            RpcBindComplianceXdr.RoundTrip("unsigned int port", 65535u, static (writer, item) => writer.WriteUInt32(item), static reader => reader.ReadUInt32(), RpcBindComplianceXdr.Words(65535));
            RpcBindComplianceHarness.Require(PortmapProtocolCodec.CreateGetPortCall(9, new mapping { prog = 100005, vers = 3, prot = 6, port = 0 }).ProcedurePayload.ToArray().SequenceEqual(RpcBindComplianceXdr.Words(100005, 3, 6, 0)), "PortmapProtocolCodec.CreateGetPortCall did not carry the mapping");
            return Task.CompletedTask;
        }

        private static Task XdrPmaplistAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<mapping> list = new[]
            {
                new mapping { prog = 100000, vers = 2, prot = 6, port = 111 },
                new mapping { prog = 100003, vers = 3, prot = 17, port = 2049 },
            };
            IReadOnlyList<mapping> decoded = RpcBindComplianceXdr.RoundTrip(
                "pmaplist",
                list,
                RpcBindComplianceHarness.WritePortmapList,
                RpcBindComplianceHarness.ReadPortmapList,
                RpcBindComplianceXdr.Words(1, 100000, 2, 6, 111, 1, 100003, 3, 17, 2049, 0));
            RpcBindComplianceHarness.Require(decoded.Count == 2, "pmaplist lost entries");
            RpcBindComplianceXdr.RoundTrip("empty pmaplist", (IReadOnlyList<mapping>)System.Array.Empty<mapping>(), RpcBindComplianceHarness.WritePortmapList, RpcBindComplianceHarness.ReadPortmapList, RpcBindComplianceXdr.Words(0));
            RpcBindComplianceXdr.RequireRejected("a pmaplist without its terminating FALSE", RpcBindComplianceXdr.Words(1, 100000, 2, 6, 111), RpcBindComplianceHarness.ReadPortmapList);
            return Task.CompletedTask;
        }

        private static Task XdrCallitAsync(CancellationToken cancellationToken)
        {
            call_args arguments = RpcBindComplianceXdr.RoundTrip(
                "call_args",
                new call_args { prog = 100003, vers = 3, proc = 0, args = new byte[] { 1, 2, 3, 4, 5 } },
                static (writer, item) => item.WriteTo(writer),
                call_args.ReadFrom,
                RpcBindComplianceXdr.Words(100003, 3, 0, 5, 0x01020304, 0x05000000));
            RpcBindComplianceHarness.Require(arguments.args!.Length == 5, "call_args.args lost bytes");
            call_result result = RpcBindComplianceXdr.RoundTrip(
                "call_result",
                new call_result { port = 2049, res = new byte[] { 9 } },
                static (writer, item) => item.WriteTo(writer),
                call_result.ReadFrom,
                RpcBindComplianceXdr.Words(2049, 1, 0x09000000));
            RpcBindComplianceHarness.Require(result.port == 2049 && result.res!.Length == 1, "call_result fields changed");
            return Task.CompletedTask;
        }

        private static void RequireBool(RpcBindService service, uint procedure, byte[] arguments, bool expected, string subject, OpenNFS.Rpc.Transport.RpcConnectionInfo? connection = null)
        {
            bool actual = RpcBindComplianceHarness.Boolean(RpcBindComplianceHarness.Call(service, Version, procedure, arguments, connection), subject);
            RpcBindComplianceHarness.Require(actual == expected, subject + " returned " + actual + ", expected " + expected);
        }

        private static void RequirePort(RpcBindService service, uint program, uint version, uint protocol, uint expected, string subject, OpenNFS.Rpc.Transport.RpcConnectionInfo? connection = null)
        {
            // The port field is ignored by GETPORT (RFC 1833 Section 3.2), so a nonzero value is sent on purpose.
            uint actual = RpcBindComplianceHarness.UInt32(RpcBindComplianceHarness.Call(service, Version, 3, RpcBindComplianceHarness.EncodeMapping(program, version, protocol, 7777), connection), subject);
            RpcBindComplianceHarness.Require(actual == expected, subject + " returned port " + actual + ", expected " + expected);
        }

        private static IReadOnlyList<mapping> Dump(RpcBindService service)
        {
            return RpcBindComplianceHarness.Result(RpcBindComplianceHarness.Call(service, Version, 4, System.Array.Empty<byte>()), RpcBindComplianceHarness.ReadPortmapList, "PMAPPROC_DUMP");
        }

        private static void RequireListed(IReadOnlyList<mapping> dump, uint program, uint version, uint protocol, uint port)
        {
            RpcBindComplianceHarness.Require(
                dump.Any(item => item.prog == program && item.vers == version && item.prot == protocol && item.port == port),
                "DUMP did not list (" + program + ", " + version + ", " + protocol + ", " + port + ")");
        }
    }
}
