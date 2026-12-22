namespace OpenNFS.Server.WriteVerifiers
{
    using System;
    using System.Buffers.Binary;
    using OpenNFS.Server.Abstractions;

    /// <summary>
    /// Write verifier provider that always returns one host-supplied value.
    /// </summary>
    /// <remarks>
    /// Use this when the host derives the verifier from state it already tracks, for example the boot instance of the
    /// store that holds uncommitted data. The host must build a new server with a new value whenever uncommitted data may
    /// have been lost (RFC 8881 Section 18.32.3). This type is immutable and thread safe.
    /// </remarks>
    public sealed class FixedNfsWriteVerifierProvider : INfsWriteVerifierProvider
    {
        private readonly byte[] _Verifier;

        /// <summary>
        /// Initializes a new instance of the <see cref="FixedNfsWriteVerifierProvider"/> class.
        /// </summary>
        /// <param name="verifier">The verifier. Must contain exactly <see cref="RandomNfsWriteVerifierProvider.VerifierLength"/> bytes. The value is copied.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="verifier"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="verifier"/> does not contain exactly 8 bytes.</exception>
        public FixedNfsWriteVerifierProvider(byte[] verifier)
        {
            ArgumentNullException.ThrowIfNull(verifier);
            if (verifier.Length != RandomNfsWriteVerifierProvider.VerifierLength)
            {
                throw new ArgumentException(
                    "A write verifier must contain exactly " + RandomNfsWriteVerifierProvider.VerifierLength + " bytes, but " + verifier.Length + " were supplied.",
                    nameof(verifier));
            }

            _Verifier = (byte[])verifier.Clone();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="FixedNfsWriteVerifierProvider"/> class from a 64-bit value, encoded
        /// big-endian.
        /// </summary>
        /// <param name="verifier">The verifier value.</param>
        public FixedNfsWriteVerifierProvider(ulong verifier)
        {
            _Verifier = new byte[RandomNfsWriteVerifierProvider.VerifierLength];
            BinaryPrimitives.WriteUInt64BigEndian(_Verifier, verifier);
        }

        /// <inheritdoc />
        public byte[] GetWriteVerifier()
        {
            return (byte[])_Verifier.Clone();
        }
    }
}
