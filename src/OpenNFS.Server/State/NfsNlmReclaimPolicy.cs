namespace OpenNFS.Server.State
{
    /// <summary>
    /// Which lock reclaims of NFSv3 clients (an NLM LOCK with <c>reclaim</c> set) a server grants.
    /// </summary>
    /// <remarks>
    /// A Linux client whose reclaim is refused, for whatever reason, drops the lock and logs
    /// <c>lockd: failed to reclaim lock</c>; it does not ask again. So a policy other than <see cref="Accept"/> needs the
    /// notification (<see cref="NfsStatusNotifier"/>) to be sent only after the grace period began.
    /// </remarks>
    public enum NfsNlmReclaimPolicy
    {
        /// <summary>
        /// A reclaim is granted whenever no recorded lock conflicts with it, in and out of a grace period. The default.
        /// </summary>
        Accept = 0,

        /// <summary>
        /// Like <see cref="Accept"/>, but only while a grace period is active; at other times the answer is
        /// <c>NLM4_DENIED_GRACE_PERIOD</c>, as from a Linux server. After the grace period another client may have held and
        /// released the lock, and changed what it protects.
        /// </summary>
        RequireGracePeriod = 1,

        /// <summary>
        /// Like <see cref="RequireGracePeriod"/>, and a reclaim is also refused when the store has a reclaim record of another
        /// client that conflicts with it (<see cref="INfsStateStore.HasReclaimableConflictAsync"/>), so a client cannot take
        /// the lock another client held before that client reclaims it. The store must implement that method; its default
        /// implementation makes this policy refuse every reclaim.
        /// </summary>
        RequireNoOtherHolder = 2,
    }
}
