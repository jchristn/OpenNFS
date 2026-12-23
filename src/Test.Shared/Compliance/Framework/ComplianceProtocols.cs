namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Names, identifier prefixes and suite ids of the <see cref="ComplianceProtocol"/> values.
    /// </summary>
    internal static class ComplianceProtocols
    {
        /// <summary>Prefix of every compliance suite id.</summary>
        internal const string SuitePrefix = "Compliance-";

        /// <summary>Suite id of the inventory guard suite.</summary>
        internal const string InventorySuiteId = "Compliance-Inventory";

        /// <summary>Tag every compliance case carries.</summary>
        internal const string ComplianceTag = "compliance";

        /// <summary>Tag prefix naming a catalog entry a case tests on the server side.</summary>
        internal const string ServerTagPrefix = "server:";

        /// <summary>Tag prefix naming a catalog entry a case tests on the client side.</summary>
        internal const string ClientTagPrefix = "client:";

        /// <summary>Tag prefix naming a catalog entry whose argument and result types a case round-trips through XDR.</summary>
        internal const string XdrTagPrefix = "xdr:";

        /// <summary>Tag prefix naming a protocol (by its catalog prefix) that an external conformance run covers as a whole.</summary>
        internal const string ProtocolTagPrefix = "protocol:";

        /// <summary>Tag prefix naming one spec-listed error a case drives the server to return: <c>err:prefix:name:ERROR</c>.</summary>
        internal const string ErrorTagPrefix = "err:";

        /// <summary>Gets every protocol, in catalog order.</summary>
        internal static IReadOnlyList<ComplianceProtocol> All { get; } = new ComplianceProtocol[]
        {
            ComplianceProtocol.OncRpc,
            ComplianceProtocol.RpcSecGss,
            ComplianceProtocol.PortmapV2,
            ComplianceProtocol.RpcBindV3,
            ComplianceProtocol.RpcBindV4,
            ComplianceProtocol.RpcTls,
            ComplianceProtocol.MountV3,
            ComplianceProtocol.NfsV3,
            ComplianceProtocol.NlmV4,
            ComplianceProtocol.NsmV1,
            ComplianceProtocol.NfsV40,
            ComplianceProtocol.NfsV41,
            ComplianceProtocol.NfsV42,
        };

        /// <summary>Gets the catalog identifier prefix, for example <c>NFSv4.1</c>.</summary>
        /// <param name="protocol">Protocol.</param>
        /// <returns>The prefix.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The value is not defined.</exception>
        internal static string GetPrefix(ComplianceProtocol protocol)
        {
            switch (protocol)
            {
                case ComplianceProtocol.OncRpc: return "RPC";
                case ComplianceProtocol.RpcSecGss: return "RPCSEC_GSS";
                case ComplianceProtocol.PortmapV2: return "PMAPv2";
                case ComplianceProtocol.RpcBindV3: return "RPCBINDv3";
                case ComplianceProtocol.RpcBindV4: return "RPCBINDv4";
                case ComplianceProtocol.RpcTls: return "RPC-TLS";
                case ComplianceProtocol.MountV3: return "MOUNTv3";
                case ComplianceProtocol.NfsV3: return "NFSv3";
                case ComplianceProtocol.NlmV4: return "NLMv4";
                case ComplianceProtocol.NsmV1: return "NSMv1";
                case ComplianceProtocol.NfsV40: return "NFSv4.0";
                case ComplianceProtocol.NfsV41: return "NFSv4.1";
                case ComplianceProtocol.NfsV42: return "NFSv4.2";
                default: throw new ArgumentOutOfRangeException(nameof(protocol), protocol, "Unknown compliance protocol.");
            }
        }

        /// <summary>Gets the Touchstone suite id, for example <c>Compliance-NFSv4-1</c> (suite ids cannot hold '.').</summary>
        /// <param name="protocol">Protocol.</param>
        /// <returns>The suite id.</returns>
        internal static string GetSuiteId(ComplianceProtocol protocol)
        {
            return SuitePrefix + GetPrefix(protocol).Replace('.', '-').Replace('_', '-');
        }

        /// <summary>Gets the display title, for example <c>NFSv4.1 (RFC 8881, RFC 5662)</c>.</summary>
        /// <param name="protocol">Protocol.</param>
        /// <returns>The title.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The value is not defined.</exception>
        internal static string GetTitle(ComplianceProtocol protocol)
        {
            switch (protocol)
            {
                case ComplianceProtocol.OncRpc: return "ONC RPC version 2 (RFC 5531)";
                case ComplianceProtocol.RpcSecGss: return "RPCSEC_GSS version 1 (RFC 2203)";
                case ComplianceProtocol.PortmapV2: return "Port mapper version 2 (RFC 1833 Section 3)";
                case ComplianceProtocol.RpcBindV3: return "rpcbind version 3 (RFC 1833 Section 2)";
                case ComplianceProtocol.RpcBindV4: return "rpcbind version 4 (RFC 1833 Section 2)";
                case ComplianceProtocol.RpcTls: return "RPC-with-TLS (RFC 9289)";
                case ComplianceProtocol.MountV3: return "MOUNT version 3 (RFC 1813 Appendix I)";
                case ComplianceProtocol.NfsV3: return "NFS version 3 (RFC 1813)";
                case ComplianceProtocol.NlmV4: return "NLM version 4 (RFC 1813 Appendix II)";
                case ComplianceProtocol.NsmV1: return "NSM version 1 (X/Open XNFS)";
                case ComplianceProtocol.NfsV40: return "NFS version 4.0 (RFC 7530, RFC 7531)";
                case ComplianceProtocol.NfsV41: return "NFS version 4.1 (RFC 8881, RFC 5662)";
                case ComplianceProtocol.NfsV42: return "NFS version 4.2 (RFC 7862, RFC 7863)";
                default: throw new ArgumentOutOfRangeException(nameof(protocol), protocol, "Unknown compliance protocol.");
            }
        }
    }
}
