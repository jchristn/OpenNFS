namespace OpenNFS.Server.Internal.State
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Stands in for a host lock manager when the state store alone decides (<see cref="OpenNfsServerBuilder.UseStateStoreLocking"/>):
    /// it grants everything, and the store then checks against the locks of every instance, this one included.
    /// </summary>
    internal sealed class GrantAllNfsLocking : INfsLocking
    {
        internal static GrantAllNfsLocking Instance { get; } = new GrantAllNfsLocking();

        /// <inheritdoc />
        public Task<NfsLockResponse> ProcessLockAsync(NfsLockRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return Task.FromResult(new NfsLockResponse(NfsLockDisposition.Granted));
        }
    }
}
