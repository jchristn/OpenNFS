namespace OpenNFS.Rpc.Security.Kerberos
{
    // Adapted from OpenCIFS (MIT License, (c) Joel Christner), src/OpenCIFS.Security/Kerberos/KerberosApReply.cs at commit 74b553e.
    using System;

    /// <summary>
    /// KRB_AP_REP (RFC 4120 section 5.5.2).
    /// </summary>
    internal sealed class KerberosApReply
    {
        /// <summary>
        /// EncAPRepPart encrypted in the ticket session key (key usage 12).
        /// </summary>
        public KerberosEncryptedData EncryptedPart { get; set; } = new KerberosEncryptedData();
    }
}
