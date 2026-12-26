namespace OpenNFS.Rpc.Security.Kerberos
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Remembers Kerberos authenticators already accepted, so a replayed AP-REQ is refused (RFC 4120 Section 3.2.3).
    /// </summary>
    /// <remarks>
    /// Servers behind a load balancer should share one cache (for example a database table), so an authenticator
    /// captured on one node cannot be replayed to another. Implementations must be thread safe.
    /// </remarks>
    public interface IOpenNfsKerberosReplayCache
    {
        /// <summary>
        /// Records an authenticator unless it is already recorded and has not expired.
        /// </summary>
        /// <param name="key">An opaque, fixed-length key that identifies the authenticator. Never null.</param>
        /// <param name="expiresAt">When the entry may be forgotten: the authenticator time plus the allowed clock skew,
        /// after which the authenticator is refused as skewed anyway.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns><c>true</c> when the authenticator is new; <c>false</c> for a replay.</returns>
        ValueTask<bool> TryAddAsync(string key, DateTimeOffset expiresAt, CancellationToken cancellationToken);
    }
}
