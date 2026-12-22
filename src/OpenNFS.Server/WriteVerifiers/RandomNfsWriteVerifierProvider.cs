namespace OpenNFS.Server.WriteVerifiers
{
    using System;
    using System.Security.Cryptography;
    using System.Threading;
    using OpenNFS.Server.Abstractions;

    /// <summary>
    /// Write verifier provider that returns a random value chosen when the provider is created, which is the default
    /// for a server whose uncommitted data lives in the server process (RFC 8881 Section 18.32.3; RFC 1813 Section 3.3.7).
    /// </summary>
    /// <remarks>
    /// Every new server settings instance gets its own provider, so the verifier changes whenever the server is rebuilt,
    /// for example when the process restarts. Call <see cref="Rotate"/> when uncommitted data may have been lost while the
    /// process kept running. This type is thread safe.
    /// </remarks>
    public sealed class RandomNfsWriteVerifierProvider : INfsWriteVerifierProvider
    {
        /// <summary>
        /// The length in bytes of a write verifier.
        /// </summary>
        public const int VerifierLength = 8;

        private byte[] _Verifier;

        /// <summary>
        /// Initializes a new instance of the <see cref="RandomNfsWriteVerifierProvider"/> class with a new random value.
        /// </summary>
        public RandomNfsWriteVerifierProvider()
        {
            _Verifier = CreateRandomVerifier();
        }

        /// <inheritdoc />
        public byte[] GetWriteVerifier()
        {
            return (byte[])Volatile.Read(ref _Verifier).Clone();
        }

        /// <summary>
        /// Replaces the verifier with a new random value that differs from the current one, so that clients resend every
        /// write the server acknowledged as UNSTABLE before the call.
        /// </summary>
        public void Rotate()
        {
            byte[] current = Volatile.Read(ref _Verifier);
            byte[] next = CreateRandomVerifier();
            while (next.AsSpan().SequenceEqual(current))
            {
                next = CreateRandomVerifier();
            }

            Volatile.Write(ref _Verifier, next);
        }

        private static byte[] CreateRandomVerifier()
        {
            byte[] verifier = new byte[VerifierLength];
            RandomNumberGenerator.Fill(verifier);
            return verifier;
        }
    }
}
