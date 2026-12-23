namespace OpenNFS.Server.Internal.V41
{
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// The outcome of a delegation grant attempt: the delegation, or why none was granted (RFC 8881 Section 18.16.3).
    /// </summary>
    internal sealed class Nfs41DelegationDecision
    {
        private Nfs41DelegationDecision(Nfs41DelegationStateRecord? delegation, why_no_delegation4 why)
        {
            Delegation = delegation;
            Why = why;
        }

        internal Nfs41DelegationStateRecord? Delegation { get; }

        internal why_no_delegation4 Why { get; }

        internal static Nfs41DelegationDecision Granted(Nfs41DelegationStateRecord delegation)
        {
            return new Nfs41DelegationDecision(delegation, why_no_delegation4.WND4_NOT_WANTED);
        }

        internal static Nfs41DelegationDecision None(why_no_delegation4 why)
        {
            return new Nfs41DelegationDecision(null, why);
        }
    }
}
