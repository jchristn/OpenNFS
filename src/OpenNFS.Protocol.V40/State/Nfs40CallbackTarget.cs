namespace OpenNFS.Protocol.V40.State
{
    using OpenNFS.Server;

    /// <summary>
    /// A snapshot of the callback a client set with SETCLIENTID (RFC 7530 Section 16.33): where and how the server calls it.
    /// </summary>
    internal sealed class Nfs40CallbackTarget
    {
        internal Nfs40CallbackTarget(
            ulong clientId,
            long epoch,
            string netId,
            string address,
            uint program,
            uint callbackIdent,
            NfsAuthSysCredential? credential,
            bool requiresGss,
            Nfs40CallbackState state)
        {
            ClientId = clientId;
            Epoch = epoch;
            NetId = netId;
            Address = address;
            Program = program;
            CallbackIdent = callbackIdent;
            Credential = credential;
            RequiresGss = requiresGss;
            State = state;
        }

        internal ulong ClientId { get; }

        internal long Epoch { get; }

        internal string NetId { get; }

        internal string Address { get; }

        internal uint Program { get; }

        internal uint CallbackIdent { get; }

        internal NfsAuthSysCredential? Credential { get; }

        internal bool RequiresGss { get; }

        internal Nfs40CallbackState State { get; }
    }
}
