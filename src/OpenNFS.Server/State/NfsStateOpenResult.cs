namespace OpenNFS.Server.State
{
    using System;

    /// <summary>
    /// Outcome of an <see cref="INfsStateStore"/> open check or insert.
    /// </summary>
    /// <remarks>Instances of this type are immutable and safe to share across threads.</remarks>
    public sealed class NfsStateOpenResult
    {
        private static readonly NfsStateOpenResult _Allowed = new NfsStateOpenResult(NfsStateConflictKind.None, null, null);

        private NfsStateOpenResult(NfsStateConflictKind conflictKind, NfsStateOpen? conflictingOpen, NfsStateDelegation? conflictingDelegation)
        {
            ConflictKind = conflictKind;
            ConflictingOpen = conflictingOpen;
            ConflictingDelegation = conflictingDelegation;
        }

        /// <summary>
        /// Gets a result that reports no conflict.
        /// </summary>
        public static NfsStateOpenResult Allowed => _Allowed;

        /// <summary>
        /// Gets a value indicating whether the open was allowed (and, for an insert, recorded).
        /// </summary>
        public bool Succeeded => ConflictKind == NfsStateConflictKind.None;

        /// <summary>
        /// Gets the kind of conflict, or <see cref="NfsStateConflictKind.None"/>.
        /// </summary>
        public NfsStateConflictKind ConflictKind { get; }

        /// <summary>
        /// Gets the conflicting open when <see cref="ConflictKind"/> is <see cref="NfsStateConflictKind.ShareReservation"/>; otherwise null.
        /// </summary>
        public NfsStateOpen? ConflictingOpen { get; }

        /// <summary>
        /// Gets the conflicting delegation when <see cref="ConflictKind"/> is <see cref="NfsStateConflictKind.Delegation"/>; otherwise null.
        /// </summary>
        public NfsStateDelegation? ConflictingDelegation { get; }

        /// <summary>
        /// Creates a share-reservation conflict result.
        /// </summary>
        /// <param name="conflictingOpen">The open that conflicts.</param>
        /// <returns>The result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="conflictingOpen"/> is null.</exception>
        public static NfsStateOpenResult ShareConflict(NfsStateOpen conflictingOpen)
        {
            ArgumentNullException.ThrowIfNull(conflictingOpen);
            return new NfsStateOpenResult(NfsStateConflictKind.ShareReservation, conflictingOpen, null);
        }

        /// <summary>
        /// Creates a delegation conflict result.
        /// </summary>
        /// <param name="conflictingDelegation">The delegation that conflicts.</param>
        /// <returns>The result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="conflictingDelegation"/> is null.</exception>
        public static NfsStateOpenResult DelegationConflict(NfsStateDelegation conflictingDelegation)
        {
            ArgumentNullException.ThrowIfNull(conflictingDelegation);
            return new NfsStateOpenResult(NfsStateConflictKind.Delegation, null, conflictingDelegation);
        }
    }
}
