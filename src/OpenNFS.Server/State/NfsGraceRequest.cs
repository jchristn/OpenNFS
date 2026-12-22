namespace OpenNFS.Server.State
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Asks an <see cref="INfsStateStore"/> to start (or extend) the cluster grace period and to capture the state of
    /// the named instances as reclaim records.
    /// </summary>
    /// <remarks>Instances of this type are immutable and safe to share across threads.</remarks>
    public sealed class NfsGraceRequest
    {
        private readonly string[] _InstanceIds;

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsGraceRequest"/> class.
        /// </summary>
        /// <param name="reason">Why the grace period is being started.</param>
        /// <param name="instanceIds">
        /// Instances whose state is lost. Every unexpired client registered through one of them has its opens and
        /// lock owners captured as reclaim records keyed by the client identity, and then all of that instance's
        /// clients, opens, byte-range locks, lock owners, and delegations are removed. May be empty.
        /// </param>
        /// <param name="startsUtc">When the grace period starts; also the time used to decide which clients are unexpired.</param>
        /// <param name="duration">How long the grace period lasts. RFC 7530 section 9.6.2 requires at least the lease period. Must be greater than zero.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="instanceIds"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when an instance id is empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="duration"/> is not positive.</exception>
        public NfsGraceRequest(NfsGraceReason reason, IReadOnlyList<string> instanceIds, DateTimeOffset startsUtc, TimeSpan duration)
        {
            ArgumentNullException.ThrowIfNull(instanceIds);
            if (duration <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(duration), duration, "The grace period duration must be greater than zero.");
            }

            List<string> copy = new List<string>();
            for (int index = 0; index < instanceIds.Count; index++)
            {
                copy.Add(NfsStateGuard.RequireText(instanceIds[index], nameof(instanceIds)));
            }

            Reason = reason;
            _InstanceIds = copy.ToArray();
            StartsUtc = startsUtc;
            Duration = duration;
        }

        /// <summary>
        /// Gets why the grace period is being started.
        /// </summary>
        public NfsGraceReason Reason { get; }

        /// <summary>
        /// Gets the instances whose state is captured for reclaim.
        /// </summary>
        public IReadOnlyList<string> InstanceIds => _InstanceIds;

        /// <summary>
        /// Gets when the grace period starts.
        /// </summary>
        public DateTimeOffset StartsUtc { get; }

        /// <summary>
        /// Gets how long the grace period lasts.
        /// </summary>
        public TimeSpan Duration { get; }

        /// <summary>
        /// Gets when the grace period ends.
        /// </summary>
        public DateTimeOffset EndsUtc => StartsUtc.Add(Duration);
    }
}
