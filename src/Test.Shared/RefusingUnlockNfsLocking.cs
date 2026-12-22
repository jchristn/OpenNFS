namespace Test.Shared
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Test locking provider that forwards to another provider but refuses unlocks while <see cref="RefuseUnlocks"/> is set,
    /// so a test can make LOCKU fail after its seqid check.
    /// </summary>
    internal sealed class RefusingUnlockNfsLocking : INfsLocking
    {
        private readonly INfsLocking _Inner;

        internal RefusingUnlockNfsLocking(INfsLocking inner)
        {
            _Inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        internal bool RefuseUnlocks { get; set; }

        public Task<NfsLockResponse> ProcessLockAsync(NfsLockRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (RefuseUnlocks && request.Operation == NfsLockOperation.Unlock)
            {
                return Task.FromResult(new NfsLockResponse(NfsLockDisposition.DeniedNoLocks));
            }

            return _Inner.ProcessLockAsync(request);
        }
    }
}
