namespace Test.Shared
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Test host lock manager that grants every request, so conflicts are decided by the server's state store alone.
    /// </summary>
    internal sealed class GrantingNfsLocking : INfsLocking
    {
        public Task<NfsLockResponse> ProcessLockAsync(NfsLockRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return Task.FromResult(new NfsLockResponse(NfsLockDisposition.Granted));
        }
    }
}
