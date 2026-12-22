namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcBind;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using Touchstone.Core;

    /// <summary>
    /// Server and XDR cases shared by rpcbind versions 3 and 4 (RFC 1833 Section 2): the version 3 procedures, which
    /// version 4 keeps with the same numbers and meanings.
    /// </summary>
    internal static class RpcBindVersionComplianceCases
    {
        internal const string NfsTcpAddress = "127.0.0.1.8.1";
        internal const string NfsUdpAddress = "127.0.0.1.8.2";

        internal static List<TestCaseDescriptor> Create(ComplianceProtocol p, uint version)
        {
            string callit = version == 3 ? "RPCBPROC_CALLIT" : "RPCBPROC_BCAST";
            return new List<TestCaseDescriptor>
            {
                ComplianceCases.Server(p, "SetGetaddrUnsetDumpLifecycle",
                    "SET establishes (prog, vers, netid) once and refuses a second, even identical, mapping; GETADDR infers the netid from the transport and returns \"\" when the program is not registered; DUMP lists (prog, vers, netid, addr, owner); UNSET with an empty r_netid removes every transport (RFC 1833 2.2.1)",
                    new[] { "RPCBPROC_SET", "RPCBPROC_GETADDR", "RPCBPROC_DUMP", "RPCBPROC_UNSET" }, cancellationToken => LifecycleAsync(version)),
                ComplianceCases.Server(p, "SetRefusesIncompleteForeignAndRemoteRegistrations",
                    "SET returns FALSE for an empty r_netid or r_addr, an unknown netid, an address that is not an inet universal address, and a caller on another machine; UNSET from another machine returns FALSE (RFC 1833 2.2.1, 2.2.2)",
                    new[] { "RPCBPROC_SET", "RPCBPROC_UNSET" }, cancellationToken => RefusalsAsync(version)),
                ComplianceCases.Server(p, "GettimeReturnsSecondsSinceEpoch",
                    "RPCBPROC_GETTIME returns the seconds since 1970-01-01 within a minute of the test's clock (RFC 1833 2.2.1)",
                    new[] { "RPCBPROC_GETTIME" }, cancellationToken => GettimeAsync(version)),
                ComplianceCases.Server(p, "UniversalAndTransportAddressesConvert",
                    "UADDR2TADDR turns 127.0.0.1.8.1 into a 16-byte sockaddr_in netbuf and TADDR2UADDR turns it back; addresses that do not convert give an empty netbuf or string (RFC 1833 2.2.1)",
                    new[] { "RPCBPROC_UADDR2TADDR", "RPCBPROC_TADDR2UADDR" }, cancellationToken => AddressConversionAsync(version)),
                ComplianceCases.Server(p, "TruncatedArgumentsGetGarbageArgs",
                    "SET, UNSET and GETADDR with a truncated rpcb, DUMP and GETTIME with arguments, and TADDR2UADDR with a truncated netbuf get GARBAGE_ARGS (RFC 5531 9)",
                    new[] { "RPCBPROC_SET", "RPCBPROC_UNSET", "RPCBPROC_GETADDR", "RPCBPROC_DUMP", "RPCBPROC_GETTIME", "RPCBPROC_TADDR2UADDR" }, cancellationToken => GarbageAsync(version)),
                ComplianceCases.Server(p, "CallitIsDeclinedWithProcUnavail",
                    callit + " is declined with PROC_UNAVAIL and nothing is forwarded (RFC 1833 2.2, RFC 5531 9)",
                    new[] { callit }, cancellationToken => DeclinedAsync(version, 5), errors: new[] { callit + ":PROC_UNAVAIL" }),
                ComplianceCases.Xdr(p, "RpcbBoolAndStringRoundTrip",
                    "rpcb encodes as r_prog, r_vers and three strings with padding; bool and string results round-trip; a truncated rpcb does not decode (RFC 1833 2.1, RFC 4506 4.11)",
                    new[] { "RPCBPROC_SET", "RPCBPROC_UNSET", "RPCBPROC_GETADDR" }, XdrRpcbAsync),
                ComplianceCases.Xdr(p, "RpcblistRoundTrip",
                    "rpcblist_ptr encodes as optional-data: TRUE and an rpcb per entry and FALSE after the last (RFC 1833 2.1, RFC 4506 4.19)",
                    new[] { "RPCBPROC_DUMP" }, XdrRpcblistAsync),
                ComplianceCases.Xdr(p, "GettimeResultRoundTrip",
                    "RPCBPROC_GETTIME takes void and returns one unsigned int (RFC 1833 2.1)",
                    new[] { "RPCBPROC_GETTIME" }, XdrGettimeAsync),
                ComplianceCases.Xdr(p, "NetbufRoundTrip",
                    "netbuf encodes as maxlen and a padded variable opaque buf; the string arguments and results of UADDR2TADDR and TADDR2UADDR round-trip (RFC 1833 2.1)",
                    new[] { "RPCBPROC_UADDR2TADDR", "RPCBPROC_TADDR2UADDR" }, XdrNetbufAsync),
                ComplianceCases.Xdr(p, "RmtcallArgsAndResultRoundTrip",
                    "rpcb_rmtcallargs and rpcb_rmtcallres round-trip (RFC 1833 2.1)",
                    new[] { callit }, XdrRmtcallAsync),
            };
        }

        internal static RpcMessageEnvelope Call(uint version, RpcBindService service, uint procedure, byte[] arguments, RpcConnectionInfo? connection = null)
        {
            return RpcBindComplianceHarness.Call(service, version, procedure, arguments, connection);
        }

        internal static void RequireBool(uint version, RpcBindService service, uint procedure, byte[] arguments, bool expected, string subject, RpcConnectionInfo? connection = null)
        {
            bool actual = RpcBindComplianceHarness.Boolean(Call(version, service, procedure, arguments, connection), subject);
            RpcBindComplianceHarness.Require(actual == expected, subject + " returned " + actual + ", expected " + expected);
        }

        internal static void RequireAddress(uint version, RpcBindService service, uint procedure, uint program, uint programVersion, string netId, string expected, string subject, RpcConnectionInfo? connection = null)
        {
            string actual = RpcBindComplianceHarness.String(Call(version, service, procedure, RpcBindComplianceHarness.EncodeRpcb(program, programVersion, netId, string.Empty, string.Empty), connection), subject);
            RpcBindComplianceHarness.Require(string.Equals(actual, expected, StringComparison.Ordinal), subject + " returned \"" + actual + "\", expected \"" + expected + "\"");
        }

        internal static RpcBindService CreateRegisteredService(uint version)
        {
            RpcBindService service = new RpcBindService();
            RequireBool(version, service, 1, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "tcp", NfsTcpAddress, "superuser"), true, "SET (100003, 3, tcp)");
            RequireBool(version, service, 1, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "udp", NfsUdpAddress, "superuser"), true, "SET (100003, 3, udp)");
            return service;
        }

        internal static Task DeclinedAsync(uint version, uint procedure)
        {
            RpcBindService service = new RpcBindService();
            byte[] arguments = RpcBindComplianceHarness.Encode(new rpcb_rmtcallargs { prog = 100003, vers = 3, proc = 0, args = Array.Empty<byte>() }, static (writer, value) => value.WriteTo(writer));
            RpcMessageEnvelope reply = Call(version, service, procedure, arguments);
            TransportSuiteSupport.RequireAccepted(reply, accept_stat.PROC_UNAVAIL, "procedure " + procedure);
            RpcBindComplianceHarness.Require(reply.ProcedurePayload.Length == 0, "PROC_UNAVAIL carries result bytes");
            return Task.CompletedTask;
        }

        private static Task LifecycleAsync(uint version)
        {
            RpcBindService service = CreateRegisteredService(version);
            RequireBool(version, service, 1, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "tcp", NfsTcpAddress, "superuser"), false, "SET of the identical mapping again");
            RequireBool(version, service, 1, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "tcp", "127.0.0.1.9.1", "superuser"), false, "SET (100003, 3, tcp) with another address");
            RequireAddress(version, service, 3, 100003, 3, "udp", NfsTcpAddress, "GETADDR naming udp over a TCP connection", RpcBindComplianceHarness.LocalTcp);
            RequireAddress(version, service, 3, 100003, 3, "tcp", NfsUdpAddress, "GETADDR naming tcp over a UDP connection", RpcBindComplianceHarness.LocalUdp);
            RequireAddress(version, service, 3, 100003, 4, "tcp", NfsTcpAddress, "GETADDR for unregistered version 4 of a registered program");
            RequireAddress(version, service, 3, 100099, 1, "tcp", string.Empty, "GETADDR of an unregistered program");

            IReadOnlyList<rpcb> dump = Dump(version, service);
            RpcBindComplianceHarness.Require(dump.Count == 2, "DUMP listed " + dump.Count + " entries, expected 2");
            RpcBindComplianceHarness.Require(
                dump.Any(item => item.r_prog == 100003 && item.r_vers == 3 && item.r_netid == "tcp" && item.r_addr == NfsTcpAddress && item.r_owner == "superuser")
                && dump.Any(item => item.r_prog == 100003 && item.r_vers == 3 && item.r_netid == "udp" && item.r_addr == NfsUdpAddress && item.r_owner == "superuser"),
                "DUMP did not list both registrations with their netid, address and owner");

            RequireBool(version, service, 2, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "udp", string.Empty, "superuser"), true, "UNSET (100003, 3, udp)");
            RequireAddress(version, service, 3, 100003, 3, "udp", string.Empty, "GETADDR over UDP after its UNSET", RpcBindComplianceHarness.LocalUdp);
            RequireAddress(version, service, 3, 100003, 3, "tcp", NfsTcpAddress, "GETADDR over TCP after the udp UNSET");
            RequireBool(version, service, 1, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "udp", NfsUdpAddress, "superuser"), true, "SET (100003, 3, udp) again");
            RequireBool(version, service, 2, RpcBindComplianceHarness.EncodeRpcb(100003, 3, string.Empty, string.Empty, "superuser"), true, "UNSET (100003, 3) with an empty r_netid");
            RpcBindComplianceHarness.Require(Dump(version, service).Count == 0, "UNSET with an empty r_netid left mappings");
            RequireBool(version, service, 2, RpcBindComplianceHarness.EncodeRpcb(100003, 3, string.Empty, string.Empty, "superuser"), false, "UNSET of mappings that are gone");
            if (version == 3)
            {
                TransportSuiteSupport.RequireAccepted(Call(version, service, 9, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "tcp", string.Empty, string.Empty)), accept_stat.PROC_UNAVAIL, "version 3 procedure 9, which only version 4 defines");
            }

            return Task.CompletedTask;
        }

        private static Task RefusalsAsync(uint version)
        {
            RpcBindService service = new RpcBindService();
            RequireBool(version, service, 1, RpcBindComplianceHarness.EncodeRpcb(100003, 3, string.Empty, NfsTcpAddress, "superuser"), false, "SET with an empty r_netid");
            RequireBool(version, service, 1, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "tcp", string.Empty, "superuser"), false, "SET with an empty r_addr");
            RequireBool(version, service, 1, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "rdma", NfsTcpAddress, "superuser"), false, "SET with netid rdma");
            RequireBool(version, service, 1, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "tcp", "not-an-address", "superuser"), false, "SET with an address that is not h1.h2.h3.h4.p1.p2");
            RequireBool(version, service, 1, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "tcp", NfsTcpAddress, "superuser"), false, "SET from another machine", RpcBindComplianceHarness.RemoteTcp);
            RpcBindComplianceHarness.Require(Dump(version, service).Count == 0, "a refused SET changed the map");
            RequireBool(version, service, 1, RpcBindComplianceHarness.EncodeRpcb(100003, 3, "tcp", NfsTcpAddress, "superuser"), true, "SET from the same machine");
            RequireBool(version, service, 2, RpcBindComplianceHarness.EncodeRpcb(100003, 3, string.Empty, string.Empty, "superuser"), false, "UNSET from another machine", RpcBindComplianceHarness.RemoteTcp);
            RequireAddress(version, service, 3, 100003, 3, "tcp", NfsTcpAddress, "GETADDR from another machine after its refused UNSET", RpcBindComplianceHarness.RemoteTcp);
            return Task.CompletedTask;
        }

        private static Task GettimeAsync(uint version)
        {
            RpcBindService service = new RpcBindService();
            long before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            uint time = RpcBindComplianceHarness.UInt32(Call(version, service, 6, Array.Empty<byte>()), "RPCBPROC_GETTIME");
            long after = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            RpcBindComplianceHarness.Require(time >= before - 60 && time <= after + 60, "RPCBPROC_GETTIME returned " + time + " against a clock between " + before + " and " + after);
            return Task.CompletedTask;
        }

        private static Task AddressConversionAsync(uint version)
        {
            RpcBindService service = new RpcBindService();
            netbuf transport = RpcBindComplianceHarness.Result(Call(version, service, 7, RpcBindComplianceHarness.EncodeString(NfsTcpAddress)), netbuf.ReadFrom, "RPCBPROC_UADDR2TADDR");
            byte[] expected = new byte[] { 2, 0, 8, 1, 127, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 };
            RpcBindComplianceHarness.Require(transport.maxlen == 16 && transport.buf is not null && transport.buf.SequenceEqual(expected), "UADDR2TADDR returned maxlen " + transport.maxlen + " buf " + Convert.ToHexString(transport.buf ?? Array.Empty<byte>()));
            byte[] encodedTransport = RpcBindComplianceHarness.Encode(transport, static (writer, value) => value.WriteTo(writer));
            string universal = RpcBindComplianceHarness.String(Call(version, service, 8, encodedTransport), "RPCBPROC_TADDR2UADDR");
            RpcBindComplianceHarness.Require(universal == NfsTcpAddress, "TADDR2UADDR returned \"" + universal + "\"");

            netbuf none = RpcBindComplianceHarness.Result(Call(version, service, 7, RpcBindComplianceHarness.EncodeString("nonsense")), netbuf.ReadFrom, "UADDR2TADDR of nonsense");
            RpcBindComplianceHarness.Require(none.maxlen == 0 && (none.buf?.Length ?? 0) == 0, "UADDR2TADDR of nonsense was not an empty netbuf");
            byte[] foreign = RpcBindComplianceHarness.Encode(new netbuf { maxlen = 28, buf = new byte[] { 10, 0, 0, 0 } }, static (writer, value) => value.WriteTo(writer));
            RpcBindComplianceHarness.Require(RpcBindComplianceHarness.String(Call(version, service, 8, foreign), "TADDR2UADDR of a non-inet netbuf").Length == 0, "TADDR2UADDR of a non-inet netbuf was not empty");
            return Task.CompletedTask;
        }

        private static Task GarbageAsync(uint version)
        {
            RpcBindService service = new RpcBindService();
            byte[] truncated = RpcBindComplianceXdr.Words(100003, 3, 3);
            for (uint procedure = 1; procedure <= 3; procedure++)
            {
                TransportSuiteSupport.RequireAccepted(Call(version, service, procedure, truncated), accept_stat.GARBAGE_ARGS, "procedure " + procedure + " with a truncated rpcb");
            }

            TransportSuiteSupport.RequireAccepted(Call(version, service, 4, new byte[4]), accept_stat.GARBAGE_ARGS, "RPCBPROC_DUMP with arguments");
            TransportSuiteSupport.RequireAccepted(Call(version, service, 6, new byte[4]), accept_stat.GARBAGE_ARGS, "RPCBPROC_GETTIME with arguments");
            TransportSuiteSupport.RequireAccepted(Call(version, service, 8, RpcBindComplianceXdr.Words(16, 16)), accept_stat.GARBAGE_ARGS, "RPCBPROC_TADDR2UADDR with a truncated netbuf");
            return Task.CompletedTask;
        }

        private static IReadOnlyList<rpcb> Dump(uint version, RpcBindService service)
        {
            return RpcBindComplianceHarness.Result(Call(version, service, 4, Array.Empty<byte>()), RpcBindComplianceHarness.ReadRpcbList, "RPCBPROC_DUMP");
        }

        private static Task XdrRpcbAsync(CancellationToken cancellationToken)
        {
            rpcb value = RpcBindComplianceXdr.RoundTrip(
                "rpcb",
                new rpcb { r_prog = 100003, r_vers = 3, r_netid = "tcp", r_addr = "0.0.0.0.8.1", r_owner = "superuser" },
                static (writer, item) => item.WriteTo(writer),
                rpcb.ReadFrom,
                Concat(RpcBindComplianceXdr.Words(100003, 3, 3, 0x74637000, 11), System.Text.Encoding.ASCII.GetBytes("0.0.0.0.8.1"), new byte[1], RpcBindComplianceXdr.Words(9), System.Text.Encoding.ASCII.GetBytes("superuser"), new byte[3]));
            RpcBindComplianceHarness.Require(value.r_netid == "tcp" && value.r_addr == "0.0.0.0.8.1" && value.r_owner == "superuser", "rpcb strings changed");
            RpcBindComplianceXdr.RoundTrip("empty-string rpcb", new rpcb { r_prog = 1, r_vers = 2, r_netid = string.Empty, r_addr = string.Empty, r_owner = string.Empty }, static (writer, item) => item.WriteTo(writer), rpcb.ReadFrom, RpcBindComplianceXdr.Words(1, 2, 0, 0, 0));
            RpcBindComplianceXdr.RequireRejected("a truncated rpcb", RpcBindComplianceXdr.Words(100003, 3, 3), rpcb.ReadFrom);
            RpcBindComplianceXdr.RoundTrip("bool", true, static (writer, item) => writer.WriteBoolean(item), static reader => reader.ReadBoolean(), RpcBindComplianceXdr.Words(1));
            RpcBindComplianceXdr.RoundTrip("string", "127.0.0.1.8.1", static (writer, item) => writer.WriteString(item), static reader => reader.ReadString(), Concat(RpcBindComplianceXdr.Words(13), System.Text.Encoding.ASCII.GetBytes("127.0.0.1.8.1"), new byte[3]));
            return Task.CompletedTask;
        }

        private static Task XdrRpcblistAsync(CancellationToken cancellationToken)
        {
            rpcblist_ptr list = new rpcblist_ptr
            {
                Value = new rp__list
                {
                    rpcb_map = new rpcb { r_prog = 100000, r_vers = 4, r_netid = "tcp", r_addr = "0.0.0.0.0.111", r_owner = "superuser" },
                    rpcb_next = new rp__list { rpcb_map = new rpcb { r_prog = 100003, r_vers = 3, r_netid = "udp", r_addr = "0.0.0.0.8.1", r_owner = "1000" } },
                },
            };
            rpcblist_ptr decoded = RpcBindComplianceXdr.RoundTrip("rpcblist_ptr", list, static (writer, item) => item.WriteTo(writer), rpcblist_ptr.ReadFrom);
            RpcBindComplianceHarness.Require(decoded.Value?.rpcb_next?.rpcb_map?.r_owner == "1000" && decoded.Value.rpcb_next.rpcb_next is null, "rpcblist_ptr chain changed");
            RpcBindComplianceXdr.RoundTrip("empty rpcblist_ptr", new rpcblist_ptr(), static (writer, item) => item.WriteTo(writer), rpcblist_ptr.ReadFrom, RpcBindComplianceXdr.Words(0));
            return Task.CompletedTask;
        }

        private static Task XdrGettimeAsync(CancellationToken cancellationToken)
        {
            RpcBindComplianceXdr.RoundTrip("unsigned int time", 1798761600u, static (writer, item) => writer.WriteUInt32(item), static reader => reader.ReadUInt32(), RpcBindComplianceXdr.Words(1798761600));
            RpcBindComplianceHarness.Require(RpcMessageCodec.Encode(RpcMessageFactory.CreateCall(1, RpcBindComplianceHarness.Program, 4, 6)).Length == 40, "a void GETTIME call is not the 40-byte header alone");
            return Task.CompletedTask;
        }

        private static Task XdrNetbufAsync(CancellationToken cancellationToken)
        {
            netbuf value = RpcBindComplianceXdr.RoundTrip(
                "netbuf",
                new netbuf { maxlen = 16, buf = new byte[] { 2, 0, 8, 1, 127, 0 } },
                static (writer, item) => item.WriteTo(writer),
                netbuf.ReadFrom,
                RpcBindComplianceXdr.Words(16, 6, 0x02000801, 0x7F000000));
            RpcBindComplianceHarness.Require(value.maxlen == 16 && value.buf!.Length == 6, "netbuf fields changed");
            RpcBindComplianceXdr.RequireRejected("a netbuf whose buf is cut short", RpcBindComplianceXdr.Words(16, 16, 0), netbuf.ReadFrom);
            RpcBindComplianceXdr.RoundTrip("universal address string", "10.1.2.3.0.111", static (writer, item) => writer.WriteString(item), static reader => reader.ReadString());
            return Task.CompletedTask;
        }

        private static Task XdrRmtcallAsync(CancellationToken cancellationToken)
        {
            rpcb_rmtcallargs arguments = RpcBindComplianceXdr.RoundTrip(
                "rpcb_rmtcallargs",
                new rpcb_rmtcallargs { prog = 100003, vers = 3, proc = 0, args = new byte[] { 7, 7 } },
                static (writer, item) => item.WriteTo(writer),
                rpcb_rmtcallargs.ReadFrom,
                RpcBindComplianceXdr.Words(100003, 3, 0, 2, 0x07070000));
            RpcBindComplianceHarness.Require(arguments.args!.Length == 2, "rpcb_rmtcallargs.args changed");
            rpcb_rmtcallres result = RpcBindComplianceXdr.RoundTrip(
                "rpcb_rmtcallres",
                new rpcb_rmtcallres { addr = "127.0.0.1.8.1", results = Array.Empty<byte>() },
                static (writer, item) => item.WriteTo(writer),
                rpcb_rmtcallres.ReadFrom);
            RpcBindComplianceHarness.Require(result.addr == "127.0.0.1.8.1" && result.results!.Length == 0, "rpcb_rmtcallres fields changed");
            return Task.CompletedTask;
        }

        private static byte[] Concat(params byte[][] parts)
        {
            return parts.SelectMany(static part => part).ToArray();
        }
    }
}
