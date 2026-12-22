namespace OpenNFS.Server.State
{
    using System;

    /// <summary>
    /// A move of path-based state recorded by <see cref="INfsStateStore.MoveSourcePathStateAsync"/>, which the other
    /// instances of a cluster read with <see cref="INfsStateStore.GetSourcePathMovesAsync"/> to move the state they keep
    /// in memory for their own clients.
    /// </summary>
    public sealed class NfsStateSourcePathMove
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NfsStateSourcePathMove"/> class.
        /// </summary>
        /// <param name="sequence">The store's sequence number for the move; later moves have larger numbers.</param>
        /// <param name="fromSourcePath">The source path the state was recorded under.</param>
        /// <param name="toSourcePath">The source path the state is recorded under now.</param>
        /// <param name="instanceId">The instance that made the move.</param>
        /// <exception cref="ArgumentException">Thrown when a path or the instance id is null, empty, or whitespace.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="sequence"/> is not positive.</exception>
        public NfsStateSourcePathMove(long sequence, string fromSourcePath, string toSourcePath, string instanceId)
        {
            if (sequence <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sequence), sequence, "The move sequence number must be positive.");
            }

            Sequence = sequence;
            FromSourcePath = NfsStateGuard.RequireText(fromSourcePath, nameof(fromSourcePath));
            ToSourcePath = NfsStateGuard.RequireText(toSourcePath, nameof(toSourcePath));
            InstanceId = NfsStateGuard.RequireText(instanceId, nameof(instanceId));
        }

        /// <summary>
        /// Gets the store's sequence number for the move.
        /// </summary>
        public long Sequence { get; }

        /// <summary>
        /// Gets the source path the state was recorded under.
        /// </summary>
        public string FromSourcePath { get; }

        /// <summary>
        /// Gets the source path the state is recorded under now.
        /// </summary>
        public string ToSourcePath { get; }

        /// <summary>
        /// Gets the instance that made the move.
        /// </summary>
        public string InstanceId { get; }
    }
}
