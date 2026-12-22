namespace OpenNFS.Server.Internal.V41
{
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// The result of validating a stateid argument (RFC 8881 Section 8.2.4).
    /// </summary>
    internal sealed class Nfs41StateLookup
    {
        internal Nfs41StateLookup(nfsstat4 status, Nfs41StateRecord? state, bool isSpecial, bool isReadBypass)
        {
            Status = status;
            State = state;
            IsSpecial = isSpecial;
            IsReadBypass = isReadBypass;
        }

        internal nfsstat4 Status { get; }

        internal Nfs41StateRecord? State { get; }

        /// <summary>True for the anonymous and READ-bypass special stateids.</summary>
        internal bool IsSpecial { get; }

        internal bool IsReadBypass { get; }

        internal static Nfs41StateLookup Failure(nfsstat4 status)
        {
            return new Nfs41StateLookup(status, null, false, false);
        }
    }
}
