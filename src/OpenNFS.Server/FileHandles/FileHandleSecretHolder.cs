namespace OpenNFS.Server.FileHandles
{
    using System;
    using System.Threading;

    /// <summary>
    /// The secret an <see cref="IntrinsicHandleProvider"/> authenticates its handles with. The settings of a server that
    /// makes its own default provider replace it once, while the settings object is initialized and before any handle
    /// is made.
    /// </summary>
    internal sealed class FileHandleSecretHolder
    {
        private byte[] _Secret;

        internal FileHandleSecretHolder(byte[] secret)
        {
            ArgumentNullException.ThrowIfNull(secret);
            _Secret = secret;
        }

        internal byte[] Secret => Volatile.Read(ref _Secret);

        internal void Replace(byte[] secret)
        {
            ArgumentNullException.ThrowIfNull(secret);
            Volatile.Write(ref _Secret, secret);
        }
    }
}
