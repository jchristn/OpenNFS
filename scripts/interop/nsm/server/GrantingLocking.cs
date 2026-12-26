namespace OpenNFS.Interop.Nsm
{
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// A host lock manager without locks of its own: the state store decides every conflict.
    /// </summary>
    internal sealed class GrantingLocking : INfsLocking
    {
        public Task<NfsLockResponse> ProcessLockAsync(NfsLockRequest request)
        {
            return Task.FromResult(new NfsLockResponse(NfsLockDisposition.Granted));
        }
    }
}
