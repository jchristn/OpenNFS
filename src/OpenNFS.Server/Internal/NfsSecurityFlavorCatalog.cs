namespace OpenNFS.Server.Internal
{
    using System;

    /// <summary>
    /// The security flavors the server advertises, which are exactly the ones it accepts: AUTH_NONE and AUTH_SYS always,
    /// and the Kerberos V5 triples (RFC 7530 Section 3.2.1.1, RFC 8881 Section 2.2.1.1.1.1) only when an RPCSEC_GSS
    /// mechanism is registered, so SECINFO, SECINFO_NO_NAME and the MOUNT reply never list a flavor that cannot work.
    /// </summary>
    internal static class NfsSecurityFlavorCatalog
    {
        /// <summary>
        /// The krb5 pseudo-flavor, Kerberos V5 with rpc_gss_svc_none (RFC 2623 Section 4.2).
        /// </summary>
        internal const int Krb5PseudoFlavor = 390003;

        /// <summary>
        /// The krb5i pseudo-flavor, Kerberos V5 with rpc_gss_svc_integrity (RFC 2623 Section 4.2).
        /// </summary>
        internal const int Krb5iPseudoFlavor = 390004;

        /// <summary>
        /// The krb5p pseudo-flavor, Kerberos V5 with rpc_gss_svc_privacy (RFC 2623 Section 4.2).
        /// </summary>
        internal const int Krb5pPseudoFlavor = 390005;

        /// <summary>
        /// The RPCSEC_GSS flavor number (RFC 2203 Section 3).
        /// </summary>
        internal const uint RpcSecGssFlavor = 6U;

        private static readonly byte[] _KerberosV5Oid = new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x12, 0x01, 0x02, 0x02 };

        /// <summary>
        /// Returns the Kerberos V5 mechanism OID 1.2.840.113554.1.2.2 as GSS-API carries it in the <c>mech_type</c> argument
        /// (the OID's content octets, RFC 2743 and RFC 2744), which is what <c>sec_oid4</c> holds (RFC 7530 Section 2.2).
        /// </summary>
        /// <returns>A new array the caller may keep.</returns>
        internal static byte[] GetKerberosV5Oid()
        {
            return (byte[])_KerberosV5Oid.Clone();
        }

        /// <summary>
        /// Returns the RPCSEC_GSS services offered, strongest first (privacy 3, integrity 2, none 1), or none when no
        /// mechanism is registered.
        /// </summary>
        /// <param name="settings">The server settings.</param>
        /// <returns>The <c>rpc_gss_svc_t</c> values in order of preference.</returns>
        internal static uint[] GetRpcSecGssServices(OpenNfsServerSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            return settings.OffersRpcSecGss ? new uint[] { 3U, 2U, 1U } : Array.Empty<uint>();
        }

        /// <summary>
        /// Returns the MOUNT v3 <c>auth_flavors</c> list (RFC 1813 Section 5.2.1, RFC 2623 Section 2.2): krb5p, krb5i and
        /// krb5 first when RPCSEC_GSS is offered, then AUTH_NONE and AUTH_SYS.
        /// </summary>
        /// <param name="settings">The server settings.</param>
        /// <returns>The flavor numbers.</returns>
        internal static int[] GetMountFlavors(OpenNfsServerSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            return settings.OffersRpcSecGss
                ? new int[] { Krb5pPseudoFlavor, Krb5iPseudoFlavor, Krb5PseudoFlavor, 0, 1 }
                : new int[] { 0, 1 };
        }
    }
}
