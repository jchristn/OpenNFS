namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading.Tasks;
    using OpenNFS.Server.Abstractions.Capabilities;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// Test copy and clone capability that records each request and reports it as done, so NFSv4.2 COPY and CLONE reach the
    /// host without moving bytes.
    /// </summary>
    internal sealed class RecordingNfsCopyClone : INfsCopyClone
    {
        private readonly List<NfsCopyRequest> _Copies = new List<NfsCopyRequest>();
        private readonly List<NfsCloneRequest> _Clones = new List<NfsCloneRequest>();
        private readonly object _Gate = new object();

        internal int CopyCount
        {
            get
            {
                lock (_Gate)
                {
                    return _Copies.Count;
                }
            }
        }

        internal int CloneCount
        {
            get
            {
                lock (_Gate)
                {
                    return _Clones.Count;
                }
            }
        }

        public ValueTask<NfsCopyResponse> CopyAsync(NfsCopyRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            lock (_Gate)
            {
                _Copies.Add(request);
            }

            return ValueTask.FromResult(new NfsCopyResponse(request.Count, committedToStableStorage: true));
        }

        public ValueTask<NfsCloneResponse> CloneAsync(NfsCloneRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            lock (_Gate)
            {
                _Clones.Add(request);
            }

            return ValueTask.FromResult(NfsCloneResponse.Success);
        }
    }
}
