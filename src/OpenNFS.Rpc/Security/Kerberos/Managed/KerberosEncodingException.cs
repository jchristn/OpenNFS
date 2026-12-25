namespace OpenNFS.Rpc.Security.Kerberos
{
    using System;

    /// <summary>
    /// Bytes that do not decode as the Kerberos or GSS-API structure expected (RFC 4120 section 5, RFC 2743 section 3.1,
    /// RFC 4121 section 4).
    /// </summary>
    internal sealed class KerberosEncodingException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="KerberosEncodingException"/> class.
        /// </summary>
        /// <param name="message">What did not decode.</param>
        internal KerberosEncodingException(string message)
            : base(message)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="KerberosEncodingException"/> class.
        /// </summary>
        /// <param name="message">What did not decode.</param>
        /// <param name="innerException">The decoder's exception.</param>
        internal KerberosEncodingException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
