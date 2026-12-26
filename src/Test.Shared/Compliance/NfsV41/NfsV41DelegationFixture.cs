namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Generated;
    using OpenNFS.Server;
    using OpenNFS.Server.Delegations;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// A server with delegations enabled and helpers for the NFSv4.1 delegation compliance cases: an export holding
    /// <c>file.txt</c> and the directory <c>sub</c>, and clients whose connection is also their backchannel.
    /// </summary>
    internal sealed class NfsV41DelegationFixture : IAsyncDisposable
    {
        internal const string FileContent = "delegated content";

        private readonly List<Nfs41BackchannelTestClient> _Clients = new List<Nfs41BackchannelTestClient>();
        private int _NextOwner;

        private OpenNFS.Server.Internal.V42.OpenNfsTcpNfs42ServerHost? _Nfs42;

        private NfsV41DelegationFixture(string root, OpenNfsServer server, Nfs41WireTestServer wire)
        {
            Root = root;
            Server = server;
            Wire = wire;
        }

        internal string Root { get; }

        internal OpenNfsServer Server { get; }

        internal Nfs41WireTestServer Wire { get; }

        internal TimeSpan Lease { get; private set; }

        internal static NfsV41DelegationFixture Start(NfsDelegationSettings? delegationSettings = null, TimeSpan? lease = null)
        {
            string root = Path.Combine(Path.GetTempPath(), "onfs-deleg41-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "sub"));
            File.WriteAllText(Path.Combine(root, "file.txt"), FileContent);
            File.WriteAllText(Path.Combine(root, "other.txt"), FileContent);
            NfsDelegationSettings settings = delegationSettings ?? new NfsDelegationSettings { Enabled = true, CallbackTimeout = TimeSpan.FromSeconds(2) };
            OpenNfsServer server = new OpenNfsServerBuilder()
                .WithServerName("onfs-deleg41")
                .UseLocalFileSystem()
                .AddExport("/export", root)
                .UseDelegationSettings(settings)
                .Build();
            TimeSpan leaseTime = lease ?? TimeSpan.FromSeconds(90);
            Nfs41WireTestServer wire = Nfs41WireTestServer.Start(server, leaseTime);
            return new NfsV41DelegationFixture(root, server, wire) { Lease = leaseTime };
        }

        internal async Task<Nfs41BackchannelTestClient> ClientAsync(string name, CancellationToken cancellationToken, bool backchannel = true, uint minorVersion = 1U)
        {
            int port = Wire.Port;
            if (minorVersion == 2U)
            {
                // The NFSv4.2 listener has its own client IDs, sessions, and state (OpenNfsTcpNfs42ServerHost).
                _Nfs42 ??= OpenNFS.Server.Internal.V42.OpenNfsTcpNfs42ServerHost.Start(Server, NfsV41SuiteSupport.CreateProcessorWithScope("onfs-deleg42"), "127.0.0.1", 0);
                port = _Nfs42.NfsPort;
            }

            Nfs41BackchannelTestClient client = await Nfs41BackchannelTestClient.ConnectAsync(port, cancellationToken).ConfigureAwait(false);
            _Clients.Add(client);
            client.MinorVersion = minorVersion;
            await client.EstablishAsync("onfs-deleg41-" + name + "-" + Guid.NewGuid().ToString("N"), backchannel, backchannel, cancellationToken).ConfigureAwait(false);
            return client;
        }

        /// <summary>A client with the owner and verifier given, which sends RECLAIM_COMPLETE only when asked.</summary>
        internal async Task<Nfs41BackchannelTestClient> ClientAsync(string ownerName, byte[] verifier, bool reclaimComplete, CancellationToken cancellationToken)
        {
            Nfs41BackchannelTestClient client = await Nfs41BackchannelTestClient.ConnectAsync(Wire.Port, cancellationToken).ConfigureAwait(false);
            _Clients.Add(client);
            await client.EstablishAsync(ownerName, verifier, true, true, reclaimComplete, cancellationToken).ConfigureAwait(false);
            return client;
        }

        internal byte[] NextOwner()
        {
            return Encoding.ASCII.GetBytes("owner-" + Interlocked.Increment(ref _NextOwner));
        }

        /// <summary>Runs one pass of probes, recalls, and revocations of the NFSv4.1 listener.</summary>
        internal Task RunPassAsync(CancellationToken cancellationToken)
        {
            return Server.RunDelegationPassAsync(cancellationToken);
        }

        /// <summary>OPEN of an existing file in the export with the share access (and want flags) given.</summary>
        internal static async Task<NfsV41DelegatedOpen> OpenAsync(Nfs41BackchannelTestClient client, string name, uint access, uint deny, byte[] owner, CancellationToken cancellationToken)
        {
            COMPOUND4res result = await client.SendInSessionAsync(
                cancellationToken,
                Nfs41WireOps.PutRootFh(),
                Nfs41WireOps.Open(name, access, deny, owner, false, createmode4.UNCHECKED4, null),
                Nfs41WireOps.GetFh()).ConfigureAwait(false);
            return new NfsV41DelegatedOpen(result);
        }

        internal static async Task<byte[]> HandleAsync(Nfs41BackchannelTestClient client, string name, CancellationToken cancellationToken)
        {
            List<nfs_argop4> operations = new List<nfs_argop4> { Nfs41WireOps.PutRootFh() };
            if (name.Length > 0)
            {
                operations.Add(Nfs41WireOps.Lookup(name));
            }

            operations.Add(Nfs41WireOps.GetFh());
            COMPOUND4res result = await client.SendInSessionAsync(cancellationToken, operations.ToArray()).ConfigureAwait(false);
            Nfs41WireAssert.Compound(result, nfsstat4.NFS4_OK, "LOOKUP of " + name);
            return result.resarray![result.resarray.Length - 1].opgetfh!.resok4!.@object!.Value!;
        }

        internal static nfs_argop4 DelegReturn(stateid4 stateId)
        {
            return new nfs_argop4 { argop = nfs_opnum4.OP_DELEGRETURN, opdelegreturn = new DELEGRETURN4args { deleg_stateid = stateId } };
        }

        internal static nfs_argop4 WantDelegation(uint want, open_claim_type4 claim, open_delegation_type4? reclaimType = null)
        {
            return new nfs_argop4
            {
                argop = nfs_opnum4.OP_WANT_DELEGATION,
                opwant_delegation = new WANT_DELEGATION4args
                {
                    wda_want = want,
                    wda_claim = new deleg_claim4 { dc_claim = claim, dc_delegate_type = reclaimType },
                },
            };
        }

        internal static stateid4 Anonymous()
        {
            return new stateid4 { seqid = 0U, other = new byte[12] };
        }

        internal static uint StatusFlags(COMPOUND4res result)
        {
            return result.resarray![0].opsequence!.sr_resok4!.sr_status_flags;
        }

        public async ValueTask DisposeAsync()
        {
            foreach (Nfs41BackchannelTestClient client in _Clients)
            {
                await client.DisposeAsync().ConfigureAwait(false);
            }

            if (_Nfs42 is not null)
            {
                await _Nfs42.DisposeAsync().ConfigureAwait(false);
            }

            await Wire.DisposeAsync().ConfigureAwait(false);
            try
            {
                Directory.Delete(Root, true);
            }
            catch (IOException)
            {
                // A file still in use; the temporary directory is cleaned later.
            }
            catch (UnauthorizedAccessException)
            {
                // As above.
            }
        }
    }
}
