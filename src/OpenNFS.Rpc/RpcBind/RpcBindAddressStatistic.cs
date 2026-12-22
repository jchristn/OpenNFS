namespace OpenNFS.Rpc.RpcBind
{
    /// <summary>
    /// Counts the address lookups of one (program, version, netid) for RPCBPROC_GETSTAT (RFC 1833 Section 2.2.2).
    /// </summary>
    internal sealed class RpcBindAddressStatistic
    {
        internal RpcBindAddressStatistic(uint program, uint version, string netId)
        {
            Program = program;
            Version = version;
            NetId = netId;
        }

        internal uint Program { get; }

        internal uint Version { get; }

        internal string NetId { get; }

        internal int Success { get; set; }

        internal int Failure { get; set; }
    }
}
