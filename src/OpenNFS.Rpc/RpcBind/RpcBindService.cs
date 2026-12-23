namespace OpenNFS.Rpc.RpcBind
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Net;
    using OpenNFS.Rpc.Generated;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Rpc.Xdr;

    /// <summary>
    /// Provides in-memory portmap and rpcbind registration handling over RPC envelopes.
    /// </summary>
    public sealed class RpcBindService
    {
        private readonly object gate = new object();
        private readonly List<RpcBindingRegistration> registrations;
        private readonly string universalAddressHost;
        private readonly int[][] procedureCounts = CreateProcedureCounts();
        private readonly int[] setCounts = new int[StatisticsVersionCount];
        private readonly int[] unsetCounts = new int[StatisticsVersionCount];
        private readonly List<RpcBindAddressStatistic>[] addressStatistics = CreateAddressStatistics();

        /// <summary>
        /// Initializes a new instance of the <see cref="RpcBindService"/> class.
        /// </summary>
        /// <param name="universalAddressHost">
        /// The host portion used when deriving rpcbind universal addresses from portmap registrations.
        /// </param>
        public RpcBindService(string universalAddressHost = "127.0.0.1")
        {
            if (string.IsNullOrWhiteSpace(universalAddressHost))
            {
                throw new ArgumentException("The universal address host must contain a non-empty value.", nameof(universalAddressHost));
            }

            this.universalAddressHost = universalAddressHost;
            registrations = new List<RpcBindingRegistration>();
        }

        /// <summary>
        /// Dispatches a portmap or rpcbind request carried inside an RPC call envelope.
        /// </summary>
        /// <param name="request">The incoming RPC request envelope.</param>
        /// <returns>The standards-compliant RPC reply envelope.</returns>
        public RpcMessageEnvelope Dispatch(RpcMessageEnvelope request)
        {
            ArgumentNullException.ThrowIfNull(request);

            rpc_msg_body? body = request.Header.body;
            call_body? callBody = body?.cbody;
            if (body?.mtype != msg_type.CALL || callBody is null)
            {
                return RpcMessageFactory.CreateAcceptedReply(request.Header.xid, accept_stat.GARBAGE_ARGS);
            }

            if (callBody.rpcvers != RpcProtocolConstants.RpcVersion)
            {
                return RpcMessageFactory.CreateRejectedReply(
                    request.Header.xid,
                    reject_stat.RPC_MISMATCH,
                    mismatchLowVersion: RpcProtocolConstants.RpcVersion,
                    mismatchHighVersion: RpcProtocolConstants.RpcVersion);
            }

            if (callBody.prog != (uint)PMAP_PROG_Program.Program)
            {
                return RpcMessageFactory.CreateAcceptedReply(request.Header.xid, accept_stat.PROG_UNAVAIL);
            }

            if (callBody.vers == (uint)PMAP_PROG_Program.Version_PMAP_VERS)
            {
                return DispatchPortmapCall(request, callBody.proc);
            }

            if (callBody.vers == (uint)RPCBPROG_Program.Version_RPCBVERS
                || callBody.vers == (uint)RPCBPROG_Program.Version_RPCBVERS4)
            {
                return DispatchRpcbindCall(request, callBody.vers, callBody.proc);
            }

            return RpcMessageFactory.CreateAcceptedReply(
                request.Header.xid,
                accept_stat.PROG_MISMATCH,
                mismatchLowVersion: (uint)PMAP_PROG_Program.Version_PMAP_VERS,
                mismatchHighVersion: (uint)RPCBPROG_Program.Version_RPCBVERS4);
        }

        /// <summary>
        /// Gets a snapshot of the currently registered bindings.
        /// </summary>
        /// <returns>A stable snapshot of the normalized bindings.</returns>
        public IReadOnlyList<RpcBindingRegistration> GetBindings()
        {
            lock (gate)
            {
                return registrations
                .Select(static registration => new RpcBindingRegistration(
                    registration.ProgramNumber,
                    registration.VersionNumber,
                    registration.Protocol,
                    registration.Port,
                    registration.NetId,
                    registration.UniversalAddress,
                    registration.Owner))
                .ToArray();
            }
        }

        /// <summary>
        /// Looks up a registered port using a portmap v2 query payload.
        /// </summary>
        /// <param name="request">The portmap request payload.</param>
        /// <returns>The registered port, or zero when no matching registration exists.</returns>
        public uint GetPort(mapping request)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (!RpcBindNetId.TryGetProtocol(request.prot, out RpcBindingProtocol protocol))
            {
                return 0;
            }

            lock (gate)
            {
                RpcBindingRegistration? registration = FindRegistration(request.prog, request.vers, protocol);
                return registration?.Port ?? 0;
            }
        }

        /// <summary>
        /// Looks up a registered rpcbind universal address using an rpcbind query payload.
        /// </summary>
        /// <param name="request">The rpcbind request payload.</param>
        /// <returns>The registered universal address, or an empty string when no matching registration exists.</returns>
        public string GetUniversalAddress(rpcb request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return GetUniversalAddress(request.r_prog, request.r_vers, request.r_netid ?? string.Empty, exactVersion: true);
        }

        /// <summary>
        /// Registers a portmap mapping payload.
        /// </summary>
        /// <param name="request">The portmap registration payload.</param>
        /// <returns><c>true</c> when the registration succeeds; otherwise <c>false</c>.</returns>
        public bool Register(mapping request)
        {
            ArgumentNullException.ThrowIfNull(request);

            if (!RpcBindNetId.TryGetProtocol(request.prot, out RpcBindingProtocol protocol))
            {
                return false;
            }

            if (request.port > ushort.MaxValue)
            {
                return false;
            }

            string netId = RpcBindNetId.GetNetId(protocol);
            string universalAddress = RpcBindUniversalAddress.Create(universalAddressHost, request.port);

            return RegisterInternal(new RpcBindingRegistration(
                request.prog,
                request.vers,
                protocol,
                request.port,
                netId,
                universalAddress,
                string.Empty));
        }

        /// <summary>
        /// Registers an rpcbind payload.
        /// </summary>
        /// <param name="request">The rpcbind registration payload.</param>
        /// <returns><c>true</c> when the registration succeeds; otherwise <c>false</c>.</returns>
        public bool Register(rpcb request)
        {
            ArgumentNullException.ThrowIfNull(request);

            // RFC 1833 Section 2.2.1: neither r_netid nor r_addr can be NULL (an empty string on the wire).
            if (string.IsNullOrEmpty(request.r_netid) || !RpcBindNetId.TryGetProtocol(request.r_netid, out RpcBindingProtocol protocol))
            {
                return false;
            }

            if (string.IsNullOrEmpty(request.r_addr) || !RpcBindUniversalAddress.TryGetPort(request.r_addr, out uint port))
            {
                return false;
            }

            return RegisterInternal(new RpcBindingRegistration(
                request.r_prog,
                request.r_vers,
                protocol,
                port,
                request.r_netid,
                request.r_addr,
                request.r_owner ?? string.Empty));
        }

        /// <summary>
        /// Unregisters a portmap mapping payload.
        /// </summary>
        /// <param name="request">The portmap unregistration payload.</param>
        /// <returns><c>true</c> when a registration was removed; otherwise <c>false</c>.</returns>
        public bool Unregister(mapping request)
        {
            ArgumentNullException.ThrowIfNull(request);

            // RFC 1833 Section 3.2: the protocol and port fields of a PMAPPROC_UNSET argument are ignored, so every
            // mapping of (prog, vers) goes.
            return RemoveRegistrations(request.prog, request.vers, null);
        }

        /// <summary>
        /// Unregisters an rpcbind payload.
        /// </summary>
        /// <param name="request">The rpcbind unregistration payload.</param>
        /// <returns><c>true</c> when a registration was removed; otherwise <c>false</c>.</returns>
        public bool Unregister(rpcb request)
        {
            ArgumentNullException.ThrowIfNull(request);

            // RFC 1833 Section 2.2.1: a NULL r_netid deletes the mappings of (prog, vers) on every transport.
            if (string.IsNullOrEmpty(request.r_netid))
            {
                return RemoveRegistrations(request.r_prog, request.r_vers, null);
            }

            if (!RpcBindNetId.TryGetProtocol(request.r_netid, out RpcBindingProtocol protocol))
            {
                return false;
            }

            return RemoveRegistrations(request.r_prog, request.r_vers, protocol);
        }

        private const int StatisticsProcedureCount = 13;
        private const int StatisticsVersionCount = 3;
        private const uint NetConfigClts = 1;
        private const uint NetConfigCotsOrd = 3;

        private static int[][] CreateProcedureCounts()
        {
            int[][] counts = new int[StatisticsVersionCount][];
            for (int index = 0; index < counts.Length; index++)
            {
                counts[index] = new int[StatisticsProcedureCount];
            }

            return counts;
        }

        private static List<RpcBindAddressStatistic>[] CreateAddressStatistics()
        {
            List<RpcBindAddressStatistic>[] lists = new List<RpcBindAddressStatistic>[StatisticsVersionCount];
            for (int index = 0; index < lists.Length; index++)
            {
                lists[index] = new List<RpcBindAddressStatistic>();
            }

            return lists;
        }

        private static byte[] EncodeBoolean(bool value)
        {
            return RpcBindPayloadCodec.WritePayload(value, static (writer, payload) => writer.WriteBoolean(payload));
        }

        private static byte[] EncodeString(string value)
        {
            return RpcBindPayloadCodec.WritePayload(value, static (writer, payload) => writer.WriteString(payload));
        }

        private static byte[] EncodeUInt32(uint value)
        {
            return RpcBindPayloadCodec.WritePayload(value, static (writer, payload) => writer.WriteUInt32(payload));
        }

        private static RpcMessageEnvelope CreateGarbageArgsReply(uint xid)
        {
            return RpcMessageFactory.CreateAcceptedReply(xid, accept_stat.GARBAGE_ARGS);
        }

        private static RpcMessageEnvelope CreateNullReply(RpcMessageEnvelope request)
        {
            // The NULL procedure takes void (RFC 1833 Sections 2.2.1 and 3.2): argument bytes are GARBAGE_ARGS (RFC 5531 Section 9).
            return request.ProcedurePayload.Length == 0
                ? RpcMessageFactory.CreateAcceptedReply(request.Header.xid, accept_stat.SUCCESS)
                : CreateGarbageArgsReply(request.Header.xid);
        }

                private static RpcMessageEnvelope CreateProcUnavailableReply(uint xid)
        {
            return RpcMessageFactory.CreateAcceptedReply(xid, accept_stat.PROC_UNAVAIL);
        }

        private static RpcMessageEnvelope Success(uint xid, byte[]? payload = null)
        {
            return RpcMessageFactory.CreateAcceptedReply(xid, accept_stat.SUCCESS, procedurePayload: payload ?? Array.Empty<byte>());
        }

        private static void RequireVoidPayload(ReadOnlyMemory<byte> payload)
        {
            if (payload.Length != 0)
            {
                throw new XdrDataException("The procedure takes no arguments but " + payload.Length + " bytes were sent.", 0);
            }
        }

        private static int GetStatisticsIndex(uint version)
        {
            // RFC 1833 Section 2.1: RPCBVERS_2_STAT = 0, RPCBVERS_3_STAT = 1, RPCBVERS_4_STAT = 2.
            return version == (uint)PMAP_PROG_Program.Version_PMAP_VERS ? 0 : version == (uint)RPCBPROG_Program.Version_RPCBVERS ? 1 : 2;
        }

        private RpcMessageEnvelope DispatchPortmapCall(RpcMessageEnvelope request, uint procedure)
        {
            uint xid = request.Header.xid;
            try
            {
                switch (procedure)
                {
                    case (uint)PMAP_PROG_Program.Procedure_PMAP_VERS_PMAPPROC_NULL:
                        RequireVoidPayload(request.ProcedurePayload);
                        CountProcedure(0, procedure);
                        return Success(xid);
                    case (uint)PMAP_PROG_Program.Procedure_PMAP_VERS_PMAPPROC_SET:
                    {
                        mapping registration = RpcBindPayloadCodec.ReadPayload(request.ProcedurePayload, mapping.ReadFrom);
                        CountProcedure(0, procedure);
                        bool registered = IsLocalCaller(request) && Register(registration);
                        CountSet(0, registered);
                        return Success(xid, EncodeBoolean(registered));
                    }

                    case (uint)PMAP_PROG_Program.Procedure_PMAP_VERS_PMAPPROC_UNSET:
                    {
                        mapping registration = RpcBindPayloadCodec.ReadPayload(request.ProcedurePayload, mapping.ReadFrom);
                        CountProcedure(0, procedure);
                        bool removed = IsLocalCaller(request) && Unregister(registration);
                        CountUnset(0, removed);
                        return Success(xid, EncodeBoolean(removed));
                    }

                    case (uint)PMAP_PROG_Program.Procedure_PMAP_VERS_PMAPPROC_GETPORT:
                    {
                        mapping lookup = RpcBindPayloadCodec.ReadPayload(request.ProcedurePayload, mapping.ReadFrom);
                        CountProcedure(0, procedure);
                        uint port = GetPort(lookup);
                        CountAddress(0, lookup.prog, lookup.vers, RpcBindNetId.TryGetProtocol(lookup.prot, out RpcBindingProtocol protocol) ? RpcBindNetId.GetNetId(protocol) : string.Empty, port != 0);
                        return Success(xid, EncodeUInt32(port));
                    }

                    case (uint)PMAP_PROG_Program.Procedure_PMAP_VERS_PMAPPROC_DUMP:
                        RequireVoidPayload(request.ProcedurePayload);
                        CountProcedure(0, procedure);
                        return Success(xid, EncodePortmapList());
                    default:
                        // PMAPPROC_CALLIT (5) needs a transport to the local service, which this in-memory service does not have.
                        return CreateProcUnavailableReply(xid);
                }
            }
            catch (XdrDataException)
            {
                return CreateGarbageArgsReply(xid);
            }
        }

        private RpcMessageEnvelope DispatchRpcbindCall(RpcMessageEnvelope request, uint version, uint procedure)
        {
            uint xid = request.Header.xid;
            int statistics = GetStatisticsIndex(version);
            bool version4 = version == (uint)RPCBPROG_Program.Version_RPCBVERS4;
            try
            {
                switch (procedure)
                {
                    case 0:
                        RequireVoidPayload(request.ProcedurePayload);
                        CountProcedure(statistics, procedure);
                        return Success(xid);
                    case 1:
                    {
                        rpcb registration = RpcBindPayloadCodec.ReadPayload(request.ProcedurePayload, rpcb.ReadFrom);
                        CountProcedure(statistics, procedure);
                        bool registered = IsLocalCaller(request) && Register(registration);
                        CountSet(statistics, registered);
                        return Success(xid, EncodeBoolean(registered));
                    }

                    case 2:
                    {
                        rpcb registration = RpcBindPayloadCodec.ReadPayload(request.ProcedurePayload, rpcb.ReadFrom);
                        CountProcedure(statistics, procedure);
                        bool removed = IsLocalCaller(request) && Unregister(registration);
                        CountUnset(statistics, removed);
                        return Success(xid, EncodeBoolean(removed));
                    }

                    case 3:
                    case 9 when version4:
                    {
                        rpcb lookup = RpcBindPayloadCodec.ReadPayload(request.ProcedurePayload, rpcb.ReadFrom);
                        CountProcedure(statistics, procedure);
                        string netId = ResolveRequestNetId(request, lookup.r_netid);
                        string address = GetUniversalAddress(lookup.r_prog, lookup.r_vers, netId, exactVersion: procedure == 9);
                        CountAddress(statistics, lookup.r_prog, lookup.r_vers, netId, address.Length != 0);
                        return Success(xid, EncodeString(address));
                    }

                    case 4:
                        RequireVoidPayload(request.ProcedurePayload);
                        CountProcedure(statistics, procedure);
                        return Success(xid, EncodeRpcbindList());
                    case 6:
                        RequireVoidPayload(request.ProcedurePayload);
                        CountProcedure(statistics, procedure);
                        return Success(xid, EncodeUInt32((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
                    case 7:
                    {
                        string universalAddress = RpcBindPayloadCodec.ReadPayload(request.ProcedurePayload, static reader => reader.ReadString());
                        CountProcedure(statistics, procedure);
                        netbuf transportAddress = RpcBindTransportAddress.FromUniversalAddress(universalAddress);
                        return Success(xid, RpcBindPayloadCodec.WritePayload(transportAddress, static (writer, value) => value.WriteTo(writer)));
                    }

                    case 8:
                    {
                        netbuf transportAddress = RpcBindPayloadCodec.ReadPayload(request.ProcedurePayload, netbuf.ReadFrom);
                        CountProcedure(statistics, procedure);
                        return Success(xid, EncodeString(RpcBindTransportAddress.ToUniversalAddress(transportAddress)));
                    }

                    case 11 when version4:
                    {
                        rpcb lookup = RpcBindPayloadCodec.ReadPayload(request.ProcedurePayload, rpcb.ReadFrom);
                        CountProcedure(statistics, procedure);
                        return Success(xid, EncodeAddressList(lookup));
                    }

                    case 12 when version4:
                        RequireVoidPayload(request.ProcedurePayload);
                        CountProcedure(statistics, procedure);
                        return Success(xid, EncodeStatistics());
                    default:
                        // RPCBPROC_CALLIT / RPCBPROC_BCAST (5) and RPCBPROC_INDIRECT (10) need a transport to the local
                        // service, which this in-memory service does not have.
                        return CreateProcUnavailableReply(xid);
                }
            }
            catch (XdrDataException)
            {
                return CreateGarbageArgsReply(xid);
            }
        }

        private static bool IsLocalCaller(RpcMessageEnvelope request)
        {
            // RFC 1833 Section 2.2.2: SET and UNSET are only accepted from clients on the same machine. A request
            // dispatched without connection information is treated as local.
            IPEndPoint? remote = request.Connection?.RemoteEndPoint;
            return remote is null || IPAddress.IsLoopback(remote.Address);
        }

        private static string ResolveRequestNetId(RpcMessageEnvelope request, string? argumentNetId)
        {
            // RFC 1833 Section 2.2.1: the r_netid of a GETADDR argument is ignored and inferred from the transport the
            // request came in on. A request dispatched without connection information keeps the argument's value.
            switch (request.Connection?.Protocol)
            {
                case RpcTransportProtocol.Tcp:
                    return "tcp";
                case RpcTransportProtocol.Udp:
                    return "udp";
                default:
                    return argumentNetId ?? string.Empty;
            }
        }

        private string GetUniversalAddress(uint program, uint version, string netId, bool exactVersion)
        {
            if (!RpcBindNetId.TryGetProtocol(netId, out RpcBindingProtocol protocol))
            {
                return string.Empty;
            }

            lock (gate)
            {
                RpcBindingRegistration? registration = FindRegistration(program, version, protocol);
                if (registration is null && !exactVersion)
                {
                    // RFC 1833 Section 2.2.2 contrasts GETADDR with GETVERSADDR, which alone returns no address when the
                    // requested version is not registered; GETADDR answers with another version of the program.
                    registration = registrations.FirstOrDefault(candidate => candidate.ProgramNumber == program && candidate.Protocol == protocol);
                }

                return registration?.UniversalAddress ?? string.Empty;
            }
        }

        private byte[] EncodePortmapList()
        {
            XdrWriter writer = new XdrWriter();
            lock (gate)
            {
                foreach (RpcBindingRegistration registration in registrations)
                {
                    writer.WriteBoolean(true);
                    new mapping
                    {
                        prog = registration.ProgramNumber,
                        vers = registration.VersionNumber,
                        prot = (uint)registration.Protocol,
                        port = registration.Port,
                    }.WriteTo(writer);
                }
            }

            writer.WriteBoolean(false);
            return writer.ToArray();
        }

        private byte[] EncodeRpcbindList()
        {
            rp__list? head = null;
            lock (gate)
            {
                for (int index = registrations.Count - 1; index >= 0; index--)
                {
                    RpcBindingRegistration registration = registrations[index];
                    head = new rp__list
                    {
                        rpcb_map = new rpcb
                        {
                            r_prog = registration.ProgramNumber,
                            r_vers = registration.VersionNumber,
                            r_netid = registration.NetId,
                            r_addr = registration.UniversalAddress,
                            r_owner = registration.Owner,
                        },
                        rpcb_next = head,
                    };
                }
            }

            return RpcBindPayloadCodec.WritePayload(new rpcblist_ptr { Value = head }, static (writer, value) => value.WriteTo(writer));
        }

        private byte[] EncodeAddressList(rpcb lookup)
        {
            rpcb_entry_list? head = null;
            lock (gate)
            {
                for (int index = registrations.Count - 1; index >= 0; index--)
                {
                    RpcBindingRegistration registration = registrations[index];
                    if (registration.ProgramNumber != lookup.r_prog || registration.VersionNumber != lookup.r_vers)
                    {
                        continue;
                    }

                    head = new rpcb_entry_list
                    {
                        rpcb_entry_map = new rpcb_entry
                        {
                            r_maddr = registration.UniversalAddress,
                            r_nc_netid = registration.NetId,
                            r_nc_semantics = registration.Protocol == RpcBindingProtocol.Tcp ? NetConfigCotsOrd : NetConfigClts,
                            r_nc_protofmly = "inet",
                            r_nc_proto = registration.Protocol == RpcBindingProtocol.Tcp ? "tcp" : "udp",
                        },
                        rpcb_entry_next = head,
                    };
                }
            }

            return RpcBindPayloadCodec.WritePayload(new rpcb_entry_list_ptr { Value = head }, static (writer, value) => value.WriteTo(writer));
        }

        private byte[] EncodeStatistics()
        {
            rpcb_stat[] byVersion = new rpcb_stat[StatisticsVersionCount];
            lock (gate)
            {
                for (int version = 0; version < StatisticsVersionCount; version++)
                {
                    rpcbs_addrlist? addresses = null;
                    for (int index = addressStatistics[version].Count - 1; index >= 0; index--)
                    {
                        RpcBindAddressStatistic statistic = addressStatistics[version][index];
                        addresses = new rpcbs_addrlist
                        {
                            prog = statistic.Program,
                            vers = statistic.Version,
                            success = statistic.Success,
                            failure = statistic.Failure,
                            netid = statistic.NetId,
                            next = addresses,
                        };
                    }

                    byVersion[version] = new rpcb_stat
                    {
                        info = new rpcbs_proc { Value = (int[])procedureCounts[version].Clone() },
                        setinfo = setCounts[version],
                        unsetinfo = unsetCounts[version],
                        addrinfo = new rpcbs_addrlist_ptr { Value = addresses },
                        rmtinfo = new rpcbs_rmtcalllist_ptr { Value = null },
                    };
                }
            }

            return RpcBindPayloadCodec.WritePayload(new rpcb_stat_byvers { Value = byVersion }, static (writer, value) => value.WriteTo(writer));
        }

        private void CountProcedure(int version, uint procedure)
        {
            lock (gate)
            {
                if (procedure < StatisticsProcedureCount)
                {
                    procedureCounts[version][procedure]++;
                }
            }
        }

        private void CountSet(int version, bool succeeded)
        {
            if (succeeded)
            {
                lock (gate)
                {
                    setCounts[version]++;
                }
            }
        }

        private void CountUnset(int version, bool succeeded)
        {
            if (succeeded)
            {
                lock (gate)
                {
                    unsetCounts[version]++;
                }
            }
        }

        private void CountAddress(int version, uint program, uint programVersion, string netId, bool succeeded)
        {
            lock (gate)
            {
                List<RpcBindAddressStatistic> list = addressStatistics[version];
                RpcBindAddressStatistic? statistic = list.FirstOrDefault(
                    candidate => candidate.Program == program && candidate.Version == programVersion && string.Equals(candidate.NetId, netId, StringComparison.Ordinal));
                if (statistic is null)
                {
                    statistic = new RpcBindAddressStatistic(program, programVersion, netId);
                    list.Add(statistic);
                }

                if (succeeded)
                {
                    statistic.Success++;
                }
                else
                {
                    statistic.Failure++;
                }
            }
        }

        private RpcBindingRegistration? FindRegistration(uint programNumber, uint versionNumber, RpcBindingProtocol protocol)
        {
            return registrations.FirstOrDefault(
                registration => registration.ProgramNumber == programNumber
                    && registration.VersionNumber == versionNumber
                    && registration.Protocol == protocol);
        }

        private bool RegisterInternal(RpcBindingRegistration registration)
        {
            lock (gate)
            {
                // RFC 1833 Sections 2.2.1 and 3.2: SET refuses to establish a mapping if one already exists for
                // (prog, vers, netid) or (prog, vers, prot).
                if (FindRegistration(registration.ProgramNumber, registration.VersionNumber, registration.Protocol) is not null)
                {
                    return false;
                }

                registrations.Add(registration);
                return true;
            }
        }

        private bool RemoveRegistrations(uint programNumber, uint versionNumber, RpcBindingProtocol? protocol)
        {
            lock (gate)
            {
                int removed = registrations.RemoveAll(
                    registration => registration.ProgramNumber == programNumber
                        && registration.VersionNumber == versionNumber
                        && (protocol is null || registration.Protocol == protocol.Value));
                return removed > 0;
            }
        }
    }
}
