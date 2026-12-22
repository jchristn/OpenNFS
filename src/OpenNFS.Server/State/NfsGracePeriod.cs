namespace OpenNFS.Server.State
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// A cluster-wide grace period recorded in an <see cref="INfsStateStore"/> (RFC 7530 section 9.6.2).
    /// </summary>
    /// <remarks>Instances of this type are immutable and safe to share across threads.</remarks>
    public sealed class NfsGracePeriod
    {
        private readonly string[] _InstanceIds;

        /// <summary>
        /// Initializes a new instance of the <see cref="NfsGracePeriod"/> class.
        /// </summary>
        /// <param name="generation">Monotonic generation number; a later grace period has a larger value. Minimum value: <c>1</c>.</param>
        /// <param name="startsUtc">When the grace period started.</param>
        /// <param name="endsUtc">When the grace period ends; must not precede <paramref name="startsUtc"/>.</param>
        /// <param name="reason">Why the grace period was started.</param>
        /// <param name="instanceIds">Instances whose state was captured for reclaim. Null means none.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="generation"/> is less than one or <paramref name="endsUtc"/> precedes <paramref name="startsUtc"/>.</exception>
        public NfsGracePeriod(
            long generation,
            DateTimeOffset startsUtc,
            DateTimeOffset endsUtc,
            NfsGraceReason reason,
            IReadOnlyList<string>? instanceIds)
        {
            if (generation < 1L)
            {
                throw new ArgumentOutOfRangeException(nameof(generation), generation, "The grace generation must be at least 1.");
            }

            if (endsUtc < startsUtc)
            {
                throw new ArgumentOutOfRangeException(nameof(endsUtc), endsUtc, "The grace period must not end before it starts.");
            }

            Generation = generation;
            StartsUtc = startsUtc;
            EndsUtc = endsUtc;
            Reason = reason;
            List<string> copy = new List<string>();
            if (instanceIds is not null)
            {
                for (int index = 0; index < instanceIds.Count; index++)
                {
                    copy.Add(NfsStateGuard.RequireText(instanceIds[index], nameof(instanceIds)));
                }
            }

            _InstanceIds = copy.ToArray();
        }

        /// <summary>
        /// Gets the generation number.
        /// </summary>
        public long Generation { get; }

        /// <summary>
        /// Gets when the grace period started.
        /// </summary>
        public DateTimeOffset StartsUtc { get; }

        /// <summary>
        /// Gets when the grace period ends.
        /// </summary>
        public DateTimeOffset EndsUtc { get; }

        /// <summary>
        /// Gets why the grace period was started (the reason of the most recent request when periods were merged).
        /// </summary>
        public NfsGraceReason Reason { get; }

        /// <summary>
        /// Gets the instances whose state was captured for reclaim.
        /// </summary>
        public IReadOnlyList<string> InstanceIds => _InstanceIds;

        /// <summary>
        /// Returns true when the grace period has not ended at <paramref name="now"/>.
        /// </summary>
        /// <param name="now">The time to evaluate.</param>
        /// <returns>True while <paramref name="now"/> is earlier than <see cref="EndsUtc"/>.</returns>
        public bool IsActive(DateTimeOffset now)
        {
            return now < EndsUtc;
        }
    }
}
