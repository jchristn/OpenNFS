namespace OpenNFS.Server.State
{
    using System;

    /// <summary>
    /// Outcome of an <see cref="INfsStateStore"/> lock acquire or test.
    /// </summary>
    /// <remarks>Instances of this type are immutable and safe to share across threads.</remarks>
    public sealed class NfsStateLockResult
    {
        private static readonly NfsStateLockResult _GrantedResult = new NfsStateLockResult(null);

        private NfsStateLockResult(NfsStateLock? conflict)
        {
            Conflict = conflict;
        }

        /// <summary>
        /// Gets a result that reports the lock as granted (or, for a test, as grantable).
        /// </summary>
        public static NfsStateLockResult GrantedResult => _GrantedResult;

        /// <summary>
        /// Gets a value indicating whether the lock was granted.
        /// </summary>
        public bool Granted => Conflict is null;

        /// <summary>
        /// Gets the conflicting lock when the request was refused; otherwise null.
        /// </summary>
        public NfsStateLock? Conflict { get; }

        /// <summary>
        /// Creates a refused result naming the conflicting lock.
        /// </summary>
        /// <param name="conflict">The conflicting lock.</param>
        /// <returns>The result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="conflict"/> is null.</exception>
        public static NfsStateLockResult Denied(NfsStateLock conflict)
        {
            ArgumentNullException.ThrowIfNull(conflict);
            return new NfsStateLockResult(conflict);
        }
    }
}
