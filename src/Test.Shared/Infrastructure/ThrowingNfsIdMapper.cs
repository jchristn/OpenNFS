namespace Test.Shared.Infrastructure
{
    using System.IO;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// An identity mapper whose every call fails with an I/O error, for rdattr_error coverage.
    /// </summary>
    internal sealed class ThrowingNfsIdMapper : INfsIdMapper
    {
        public Task<NfsGetIdentityResponse> GetIdentityAsync(NfsGetIdentityRequest request)
        {
            throw new IOException("The identity store is unavailable.");
        }

        public Task<NfsSetIdentityResponse> SetIdentityAsync(NfsSetIdentityRequest request)
        {
            throw new IOException("The identity store is unavailable.");
        }
    }
}
