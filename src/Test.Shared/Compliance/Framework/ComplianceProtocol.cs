namespace Test.Shared.Compliance
{
    /// <summary>
    /// A protocol and version covered by the compliance catalog. Each value has its own Touchstone suite
    /// (see <see cref="ComplianceProtocols.GetSuiteId"/>) and its own catalog identifier prefix
    /// (see <see cref="ComplianceProtocols.GetPrefix"/>).
    /// </summary>
    internal enum ComplianceProtocol
    {
        /// <summary>ONC RPC version 2 message protocol (RFC 5531): call and reply rules, auth flavors, record marking.</summary>
        OncRpc,

        /// <summary>RPCSEC_GSS version 1 (RFC 2203): control procedures and per-message protection.</summary>
        RpcSecGss,

        /// <summary>Port mapper version 2 (RFC 1833 Section 3).</summary>
        PortmapV2,

        /// <summary>rpcbind version 3 (RFC 1833 Section 2).</summary>
        RpcBindV3,

        /// <summary>rpcbind version 4 (RFC 1833 Section 2).</summary>
        RpcBindV4,

        /// <summary>RPC-with-TLS (RFC 9289): the AUTH_TLS probe, STARTTLS and the TLS session rules.</summary>
        RpcTls,

        /// <summary>MOUNT version 3 (RFC 1813 Appendix I).</summary>
        MountV3,

        /// <summary>NFS version 3 (RFC 1813).</summary>
        NfsV3,

        /// <summary>Network Lock Manager version 4 (RFC 1813 Appendix II, X/Open XNFS).</summary>
        NlmV4,

        /// <summary>Network Status Monitor version 1 (X/Open XNFS).</summary>
        NsmV1,

        /// <summary>NFS version 4.0 (RFC 7530, XDR RFC 7531).</summary>
        NfsV40,

        /// <summary>NFS version 4.1 (RFC 8881, XDR RFC 5662).</summary>
        NfsV41,

        /// <summary>NFS version 4.2 (RFC 7862, XDR RFC 7863).</summary>
        NfsV42,
    }
}
