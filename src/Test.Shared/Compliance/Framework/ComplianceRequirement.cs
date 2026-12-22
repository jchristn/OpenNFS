namespace Test.Shared.Compliance
{
    /// <summary>
    /// The server-side requirement level of a catalog entry. NFSv4.1 and NFSv4.2 levels come from RFC 8881 Section 17
    /// and RFC 7862 Section 13; NFSv3, MOUNT, NLM, NSM, rpcbind and NFSv4.0 procedures are required unless the
    /// specification says a server may decline them.
    /// </summary>
    internal enum ComplianceRequirement
    {
        /// <summary>REQUIRED (RFC 8881 Section 17 "REQ"), or every procedure of a protocol whose specification has no levels.</summary>
        Required,

        /// <summary>RECOMMENDED ("REC").</summary>
        Recommended,

        /// <summary>OPTIONAL ("OPT"); a server that declines it returns the error the specification names.</summary>
        Optional,

        /// <summary>MUST NOT be implemented in this minor version ("MNI"); the server returns NFS4ERR_NOTSUPP.</summary>
        MustNotImplement,
    }
}
