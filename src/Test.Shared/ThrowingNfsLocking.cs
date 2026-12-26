namespace Test.Shared
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Test host lock manager that throws <see cref="Failure"/> while it is set, and grants every request otherwise.
    /// </summary>
    internal sealed class ThrowingNfsLocking : INfsLocking
    {
        internal Exception? Failure { get; set; }

        public Task<NfsLockResponse> ProcessLockAsync(NfsLockRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return Failure is null
                ? Task.FromResult(new NfsLockResponse(OpenNFS.Server.NfsLockDisposition.Granted))
                : Task.FromException<NfsLockResponse>(Failure);
        }
    }
}
