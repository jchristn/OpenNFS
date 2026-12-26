namespace OpenNFS.Protocol.V40.Compound
{
    using System.Threading;

    /// <summary>
    /// The lease of the NFSv4.0 listener handling the current request, for the <c>lease_time</c> attribute (RFC 7530
    /// 5.8.1.11), which the attribute encoders report without a reference to the listener.
    /// </summary>
    internal static class Nfs40LeaseTimeScope
    {
        /// <summary>The lease reported outside a request: the default 5 minute lease.</summary>
        internal const uint DefaultSeconds = 300U;

        private static readonly AsyncLocal<uint> _Seconds = new AsyncLocal<uint>();

        /// <summary>
        /// Gets or sets the lease in seconds for the current asynchronous flow; 0 means <see cref="DefaultSeconds"/>.
        /// A value set inside an async method reverts when that method returns.
        /// </summary>
        internal static uint Seconds
        {
            get => _Seconds.Value == 0U ? DefaultSeconds : _Seconds.Value;
            set => _Seconds.Value = value;
        }
    }
}
