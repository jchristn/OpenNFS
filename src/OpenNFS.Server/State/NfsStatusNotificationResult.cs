namespace OpenNFS.Server.State
{
    using System;

    /// <summary>
    /// What became of one notification <see cref="NfsStatusNotifier"/> sent.
    /// </summary>
    /// <remarks>Instances of this type are immutable and safe to share across threads.</remarks>
    public sealed class NfsStatusNotificationResult
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStatusNotificationResult"/> class.
        /// </summary>
        /// <param name="notification">The notification.</param>
        /// <param name="delivered">Whether the client's status monitor answered.</param>
        /// <param name="attempts">How often it was tried.</param>
        /// <param name="lastError">Why the last attempt failed, or null.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="notification"/> is null.</exception>
        public NfsStatusNotificationResult(NfsStateClientNotification notification, bool delivered, int attempts, string? lastError)
        {
            ArgumentNullException.ThrowIfNull(notification);
            Notification = notification;
            Delivered = delivered;
            Attempts = attempts;
            LastError = lastError;
        }

        /// <summary>
        /// Gets the notification.
        /// </summary>
        public NfsStateClientNotification Notification { get; }

        /// <summary>
        /// Gets a value indicating whether the client's status monitor answered. SM_NOTIFY has no result, so this does not say
        /// that the client recognized the server or reclaimed its locks.
        /// </summary>
        public bool Delivered { get; }

        /// <summary>
        /// Gets how often the notification was tried.
        /// </summary>
        public int Attempts { get; }

        /// <summary>
        /// Gets why the last attempt failed, or null when it did not.
        /// </summary>
        public string? LastError { get; }
    }
}
