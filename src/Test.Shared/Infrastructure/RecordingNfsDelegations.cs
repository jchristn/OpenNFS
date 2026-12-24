namespace Test.Shared.Infrastructure
{
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Delegations;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// An <see cref="INfsDelegations"/> host that allows every delegation the protocol layer would grant (a write
    /// delegation for an open with write access, otherwise a read delegation) and records each grant, recall, and
    /// return, so a test can see what the server did on behalf of real clients.
    /// </summary>
    internal sealed class RecordingNfsDelegations : INfsDelegations
    {
        private readonly object _Sync = new object();
        private readonly List<string> _Events = new List<string>();
        private readonly List<ulong> _ReadGrants = new List<ulong>();
        private readonly List<ulong> _Recalls = new List<ulong>();
        private readonly List<ulong> _Returns = new List<ulong>();

        /// <summary>Gets a transcript of every grant, recall, and return.</summary>
        internal IReadOnlyList<string> Events
        {
            get
            {
                lock (_Sync)
                {
                    return _Events.ToArray();
                }
            }
        }

        /// <inheritdoc />
        public Task<NfsAcquireDelegationResponse> AcquireDelegationAsync(NfsAcquireDelegationRequest request)
        {
            NfsDelegationKind kind = (request.ShareAccess & 2U) != 0U ? NfsDelegationKind.Write : NfsDelegationKind.Read;
            lock (_Sync)
            {
                _Events.Add("acquire client=" + request.ClientId + " kind=" + kind + " path=" + request.SourcePath);
                if (kind == NfsDelegationKind.Read)
                {
                    _ReadGrants.Add(request.ClientId);
                }
            }

            return Task.FromResult(new NfsAcquireDelegationResponse(kind));
        }

        /// <inheritdoc />
        public Task RecallDelegationAsync(NfsRecallDelegationRequest request)
        {
            lock (_Sync)
            {
                _Events.Add("recall client=" + request.ClientId + " kind=" + request.DelegationKind + " reason=" + request.Reason + " path=" + request.SourcePath);
                _Recalls.Add(request.ClientId);
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task ReturnDelegationAsync(NfsReturnDelegationRequest request)
        {
            lock (_Sync)
            {
                _Events.Add("return client=" + request.ClientId + " kind=" + request.DelegationKind + " path=" + request.SourcePath);
                _Returns.Add(request.ClientId);
            }

            return Task.CompletedTask;
        }

        /// <summary>Gets the client that was granted the first read delegation, or null.</summary>
        internal ulong? FirstReadGrantClient()
        {
            lock (_Sync)
            {
                return _ReadGrants.Count == 0 ? null : _ReadGrants[0];
            }
        }

        /// <summary>Gets how many recalls were sent to <paramref name="clientId"/>.</summary>
        internal int RecallsOf(ulong clientId)
        {
            lock (_Sync)
            {
                return _Recalls.FindAll(value => value == clientId).Count;
            }
        }

        /// <summary>Gets how many delegations <paramref name="clientId"/> returned.</summary>
        internal int ReturnsOf(ulong clientId)
        {
            lock (_Sync)
            {
                return _Returns.FindAll(value => value == clientId).Count;
            }
        }
    }
}
