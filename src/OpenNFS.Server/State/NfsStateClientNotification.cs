namespace OpenNFS.Server.State
{
    using System;

    /// <summary>
    /// A client that still has to be told (SM_NOTIFY) that the instance it locked through lost its lock state. A store makes
    /// these from its monitored clients (<see cref="INfsStateStore.CaptureMonitoredClientsAsync"/>) and keeps them until one
    /// is completed, so any process of the cluster can send them and take over from one that died while sending. They are the
    /// counterpart of the files in the <c>sm.bak</c> directory of a Linux server's <c>sm-notify</c>.
    /// </summary>
    /// <remarks>Instances of this type are immutable and safe to share across threads.</remarks>
    public sealed class NfsStateClientNotification
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateClientNotification"/> class.
        /// </summary>
        /// <param name="client">The client to tell.</param>
        /// <param name="state">The server's new NSM state number, which must be positive and odd.</param>
        /// <param name="capturedUtc">When the notification was made.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> is null.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="state"/> is not positive and odd.</exception>
        public NfsStateClientNotification(NfsStateMonitoredClient client, int state, DateTimeOffset capturedUtc)
        {
            ArgumentNullException.ThrowIfNull(client);
            if (state < 1 || (state & 1) == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(state), state, "The NSM state of a running server must be positive and odd.");
            }

            Client = client;
            State = state;
            CapturedUtc = capturedUtc;
        }

        /// <summary>
        /// Gets the client to tell.
        /// </summary>
        public NfsStateMonitoredClient Client { get; }

        /// <summary>
        /// Gets the server's new NSM state number. Odd means up. A client ignores a notification whose number is the one it
        /// saw last, so every capture needs a new one.
        /// </summary>
        public int State { get; }

        /// <summary>
        /// Gets when the notification was made.
        /// </summary>
        public DateTimeOffset CapturedUtc { get; }

        /// <summary>
        /// Returns the NSM state number that follows <paramref name="previous"/>: the next odd number, starting again at 1
        /// after the largest one.
        /// </summary>
        /// <param name="previous">The last number a store handed out, or 0.</param>
        /// <returns>The next number.</returns>
        public static int NextState(int previous)
        {
            if (previous < 0 || previous > int.MaxValue - 2)
            {
                return 1;
            }

            return (previous & 1) == 1 ? previous + 2 : previous + 1;
        }
    }
}
