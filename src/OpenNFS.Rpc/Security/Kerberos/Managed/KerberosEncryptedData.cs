namespace OpenNFS.Rpc.Security.Kerberos
{
    // Adapted from OpenCIFS (MIT License, (c) Joel Christner), src/OpenCIFS.Security/Kerberos/KerberosEncryptedData.cs at commit 74b553e.
    using System;

    /// <summary>
    /// EncryptedData (RFC 4120 section 5.2.9): an encryption type, an optional key version number, and the ciphertext.
    /// </summary>
    internal sealed class KerberosEncryptedData
    {
        /// <summary>
        /// Encryption type number (etype). May name a type OpenNFS does not implement.
        /// </summary>
        public int EncryptionType { get; set; }

        /// <summary>
        /// Key version number (kvno), or <c>null</c> when absent.
        /// </summary>
        public uint? KeyVersionNumber { get; set; }

        /// <summary>
        /// Ciphertext. Default: empty.
        /// </summary>
        public byte[] Cipher
        {
            get
            {
                return _Cipher;
            }
            set
            {
                _Cipher = value ?? throw new ArgumentNullException(nameof(Cipher), "Cipher cannot be null.");
            }
        }

        private byte[] _Cipher = Array.Empty<byte>();
    }
}
