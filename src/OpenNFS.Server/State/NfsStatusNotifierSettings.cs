namespace OpenNFS.Server.State
{
    using System;
    using System.Collections.Generic;
    using System.Net;

    /// <summary>
    /// How <see cref="NfsStatusNotifier"/> sends SM_NOTIFY.
    /// </summary>
    /// <remarks>Values are set with object initializers and validated when set. Reading is thread safe.</remarks>
    public sealed class NfsStatusNotifierSettings
    {
        /// <summary>
        /// Default for <see cref="RetryDuration"/>: 15 minutes, as Linux <c>sm-notify</c>.
        /// </summary>
        public static readonly TimeSpan DefaultRetryDuration = TimeSpan.FromMinutes(15);

        /// <summary>
        /// The longest name an SM_NOTIFY can carry (<c>SM_MAXSTRLEN</c>), in bytes: 1024.
        /// </summary>
        public const int MaximumServerNameLength = 1024;

        private IReadOnlyList<string> _ServerNames = Array.Empty<string>();
        private int _RpcBindPort = 111;
        private int _StatusMonitorPort;
        private TimeSpan _AttemptTimeout = TimeSpan.FromSeconds(5);
        private TimeSpan _FirstRetryDelay = TimeSpan.FromSeconds(2);
        private TimeSpan _MaximumRetryDelay = TimeSpan.FromSeconds(60);
        private TimeSpan _RetryDuration = DefaultRetryDuration;
        private int _MaximumParallelism = 16;

        /// <summary>
        /// Gets the names and addresses clients mount this service by, sent in addition to the address each client was seen
        /// to use (<see cref="NfsStateMonitoredClient.ServerAddress"/>). A client matches a notification to the server it
        /// monitors by this name or by the address the notification comes from; a Linux client monitors the server's IP
        /// address unless <c>nsm_use_hostnames</c> is set. Give the floating address here when neither the server's own
        /// address nor a PROXY protocol header tells it.
        /// Default value: empty.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        /// <exception cref="ArgumentException">Thrown when a name is empty or longer than <see cref="MaximumServerNameLength"/> bytes.</exception>
        public IReadOnlyList<string> ServerNames
        {
            get => _ServerNames;
            init
            {
                ArgumentNullException.ThrowIfNull(value);
                List<string> names = new List<string>(value.Count);
                foreach (string name in value)
                {
                    NfsStateGuard.RequireText(name, nameof(ServerNames));
                    if (System.Text.Encoding.UTF8.GetByteCount(name) > MaximumServerNameLength)
                    {
                        throw new ArgumentException("A server name must not be longer than " + MaximumServerNameLength + " bytes.", nameof(ServerNames));
                    }

                    names.Add(name);
                }

                _ServerNames = names;
            }
        }

        /// <summary>
        /// Gets the local address notifications are sent from, for example the floating address clients mounted.
        /// Default value: null, the address the operating system chooses.
        /// </summary>
        public IPAddress? SourceAddress { get; init; }

        /// <summary>
        /// Gets the port of the clients' rpcbind, which is asked for the port of the status monitor.
        /// Default value: 111. Minimum value: 1. Maximum value: 65535.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int RpcBindPort
        {
            get => _RpcBindPort;
            init => _RpcBindPort = value >= 1 && value <= 65535
                ? value
                : throw new ArgumentOutOfRangeException(nameof(RpcBindPort), value, "The rpcbind port must be between 1 and 65535.");
        }

        /// <summary>
        /// Gets a fixed port of the clients' status monitor, used without asking rpcbind.
        /// Default value: 0, ask rpcbind. Minimum value: 0. Maximum value: 65535.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int StatusMonitorPort
        {
            get => _StatusMonitorPort;
            init => _StatusMonitorPort = value >= 0 && value <= 65535
                ? value
                : throw new ArgumentOutOfRangeException(nameof(StatusMonitorPort), value, "The status monitor port must be between 0 and 65535.");
        }

        /// <summary>
        /// Gets how long one call (an rpcbind lookup or an SM_NOTIFY) waits for its reply.
        /// Default value: 5 seconds. Minimum value: greater than zero. Maximum value: 1 minute.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public TimeSpan AttemptTimeout
        {
            get => _AttemptTimeout;
            init => _AttemptTimeout = RequireRange(value, TimeSpan.FromMinutes(1), nameof(AttemptTimeout));
        }

        /// <summary>
        /// Gets the wait after the first failed attempt; every further wait is twice as long, up to
        /// <see cref="MaximumRetryDelay"/>.
        /// Default value: 2 seconds. Minimum value: greater than zero. Maximum value: 1 hour.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public TimeSpan FirstRetryDelay
        {
            get => _FirstRetryDelay;
            init => _FirstRetryDelay = RequireRange(value, TimeSpan.FromHours(1), nameof(FirstRetryDelay));
        }

        /// <summary>
        /// Gets the longest wait between two attempts.
        /// Default value: 60 seconds. Minimum value: greater than zero. Maximum value: 1 hour.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public TimeSpan MaximumRetryDelay
        {
            get => _MaximumRetryDelay;
            init => _MaximumRetryDelay = RequireRange(value, TimeSpan.FromHours(1), nameof(MaximumRetryDelay));
        }

        /// <summary>
        /// Gets how long after its capture a notification is tried before it is given up and removed from the store. It is
        /// always tried once.
        /// Default value: 15 minutes. Minimum value: greater than zero. Maximum value: 1 day.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public TimeSpan RetryDuration
        {
            get => _RetryDuration;
            init => _RetryDuration = RequireRange(value, TimeSpan.FromDays(1), nameof(RetryDuration));
        }

        /// <summary>
        /// Gets how many clients are told at the same time. A client that does not answer holds a place only while a call
        /// waits, not between its retries.
        /// Default value: 16. Minimum value: 1. Maximum value: 1024.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the accepted range.</exception>
        public int MaximumParallelism
        {
            get => _MaximumParallelism;
            init => _MaximumParallelism = value >= 1 && value <= 1024
                ? value
                : throw new ArgumentOutOfRangeException(nameof(MaximumParallelism), value, "The parallelism must be between 1 and 1024.");
        }

        private static TimeSpan RequireRange(TimeSpan value, TimeSpan maximum, string parameterName)
        {
            if (value <= TimeSpan.Zero || value > maximum)
            {
                throw new ArgumentOutOfRangeException(parameterName, value, "The value must be greater than zero and at most " + maximum + ".");
            }

            return value;
        }
    }
}
