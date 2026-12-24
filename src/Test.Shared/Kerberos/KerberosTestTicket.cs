namespace Test.Shared.Kerberos
{
    using OpenNFS.Rpc.Security.Kerberos;

    /// <summary>
    /// A service ticket as a client holds it: the ticket and its session key.
    /// </summary>
    internal sealed class KerberosTestTicket
    {
        internal KerberosTestTicket(KerberosTicket ticket, KerberosKey sessionKey, string clientRealm, KerberosPrincipalName clientName)
        {
            Ticket = ticket;
            SessionKey = sessionKey;
            ClientRealm = clientRealm;
            ClientName = clientName;
        }

        internal KerberosTicket Ticket { get; }

        internal KerberosKey SessionKey { get; }

        internal string ClientRealm { get; }

        internal KerberosPrincipalName ClientName { get; }
    }
}
