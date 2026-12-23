namespace Test.Shared.Compliance
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// OpenNFS.Client NFSv4.0 operations against the in-process OpenNFS server: each client API sends the RFC 7530
    /// operation, decodes every reply field it exposes, and reports the server's error status unchanged.
    /// </summary>
    internal static class Nfs40ClientComplianceCases
    {
        internal static IReadOnlyList<TestCaseDescriptor> Create()
        {
            return new List<TestCaseDescriptor>
            {
                Client("ClientSessionAndFileIo", "OpenNFS.Client establishes a client ID, opens, confirms, reads, writes, commits, downgrades and closes a file over NFSv4.0", new[] { "SETCLIENTID", "SETCLIENTID_CONFIRM", "RENEW", "PUTROOTFH", "PUTFH", "GETFH", "LOOKUP", "OPEN", "OPEN_CONFIRM", "READ", "WRITE", "COMMIT", "OPEN_DOWNGRADE", "CLOSE", "GETATTR", "ACCESS", "COMPOUND" }, new[] { "LOOKUP:NFS4ERR_NOENT", "OPEN:NFS4ERR_SHARE_DENIED", "RENEW:NFS4ERR_STALE_CLIENTID", "CLOSE:NFS4ERR_BAD_STATEID" }, SessionAndFileIoAsync),
                Client("ClientNamespace", "OpenNFS.Client creates, links, renames, lists, reads links of, looks up the parent of and removes objects over NFSv4.0", new[] { "CREATE", "LINK", "RENAME", "READDIR", "READLINK", "LOOKUPP", "REMOVE", "SECINFO", "SAVEFH", "RESTOREFH" }, new[] { "CREATE:NFS4ERR_EXIST", "REMOVE:NFS4ERR_NOTEMPTY", "READLINK:NFS4ERR_INVAL" }, NamespaceAsync),
                Client("ClientLocks", "OpenNFS.Client takes, tests, extends and releases byte-range locks over NFSv4.0 and reports conflicts", new[] { "LOCK", "LOCKT", "LOCKU" }, new[] { "LOCK:NFS4ERR_DENIED", "LOCKT:NFS4ERR_DENIED" }, LocksAsync),
                Client("ClientDelegationAndSetAttr", "OpenNFS.Client receives an OPEN_DELEGATE_READ, returns it, and sends SETATTR (owner and group) with the server's status passed through", new[] { "DELEGRETURN", "SETATTR" }, new[] { "DELEGRETURN:NFS4ERR_BAD_STATEID" }, DelegationAndSetAttrAsync, withDelegation: true),
            };
        }

        private static TestCaseDescriptor Client(string caseId, string displayName, string[] entries, string[] errors, Func<OpenNfsClient, Nfs40ComplianceServer, CancellationToken, Task> body, bool withDelegation = false)
        {
            return ComplianceCases.Client(ComplianceProtocol.NfsV40, caseId, displayName, entries, cancellationToken => RunAsync(body, withDelegation, cancellationToken), errors);
        }

        private static async Task RunAsync(Func<OpenNfsClient, Nfs40ComplianceServer, CancellationToken, Task> body, bool withDelegation, CancellationToken cancellationToken)
        {
            await using Nfs40ComplianceServer server = withDelegation ? Nfs40ComplianceServer.StartWithReadDelegation(out TestNfsDelegations _) : Nfs40ComplianceServer.Start();
            await using OpenNfsClient client = new OpenNfsClientBuilder().WithPrimaryEndpoint(IPAddress.Loopback.ToString(), server.Port).Build();
            await client.OpenAsync(cancellationToken).ConfigureAwait(false);
            await body(client, server, cancellationToken).ConfigureAwait(false);
        }

        internal static void Expect(OpenNfsV40Status actual, OpenNfsV40Status expected, string what)
        {
            Nfs40Check.That(actual == expected, what + ": expected " + expected + ", got " + actual + ".");
        }

        internal static async Task<ulong> EstablishAsync(OpenNfsClient client, string identity, CancellationToken cancellationToken)
        {
            OpenNfsV40SetClientIdResult set = await client.Sessions.SetClientIdV40Async(identity, Encoding.ASCII.GetBytes("clientvf"), Infrastructure.TestNfs40CallbackListener.Program, "tcp", Infrastructure.TestNfs40CallbackListener.Shared.UniversalAddress, 1U, cancellationToken).ConfigureAwait(false);
            Expect(set.Status, OpenNfsV40Status.Ok, "SETCLIENTID");
            Nfs40Check.That(set.ClientId != 0UL && set.ConfirmationVerifier.Length == 8, "SETCLIENTID returns the client ID and an 8-byte verifier.");
            OpenNfsV40SessionResult confirmed = await client.Sessions.ConfirmClientIdV40Async(set.ClientId, set.ConfirmationVerifier.ToArray(), cancellationToken).ConfigureAwait(false);
            Expect(confirmed.Status, OpenNfsV40Status.Ok, "SETCLIENTID_CONFIRM");
            return set.ClientId;
        }

        private static async Task SessionAndFileIoAsync(OpenNfsClient client, Nfs40ComplianceServer server, CancellationToken cancellationToken)
        {
            ulong clientId = await EstablishAsync(client, "onfs-comp-v40-client-io", cancellationToken).ConfigureAwait(false);
            Expect((await client.Sessions.RenewV40Async(clientId, cancellationToken).ConfigureAwait(false)).Status, OpenNfsV40Status.Ok, "RENEW");
            Expect((await client.Sessions.RenewV40Async(0x0BADC0DEUL, cancellationToken).ConfigureAwait(false)).Status, OpenNfsV40Status.StaleClientId, "RENEW of an unknown client ID");

            OpenNfsV40LookupResult root = await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false);
            Expect(root.Status, OpenNfsV40Status.Ok, "PUTROOTFH, GETFH");
            byte[] rootHandle = root.ObjectFileHandle.ToArray();
            Nfs40Check.That(rootHandle.Length > 0, "The root filehandle is returned.");
            OpenNfsV40LookupResult file = await client.Directories.LookupV40Async(rootHandle, "file.txt", cancellationToken).ConfigureAwait(false);
            Expect(file.Status, OpenNfsV40Status.Ok, "LOOKUP file.txt");
            Expect((await client.Directories.LookupV40Async(rootHandle, "missing", cancellationToken).ConfigureAwait(false)).Status, OpenNfsV40Status.NoEnt, "LOOKUP of a missing name");
            byte[] fileHandle = file.ObjectFileHandle.ToArray();

            OpenNfsV40GetAttributesResult attributes = await client.Files.GetAttributesV40Async(fileHandle, cancellationToken).ConfigureAwait(false);
            Expect(attributes.Status, OpenNfsV40Status.Ok, "GETATTR");
            Nfs40Check.That(attributes.Attributes?.SizeBytes == (ulong)Nfs40ComplianceServer.FileContent.Length, "GETATTR decodes size.");
            Nfs40Check.That(attributes.Attributes?.FileType == OpenNfsV40FileType.RegularFile, "GETATTR decodes type.");
            OpenNfsV40AccessResult access = await client.Files.AccessV40Async(fileHandle, OpenNfsV40AccessMask.Read | OpenNfsV40AccessMask.Modify, cancellationToken).ConfigureAwait(false);
            Expect(access.Status, OpenNfsV40Status.Ok, "ACCESS");
            Nfs40Check.That((access.GrantedAccess & ~access.SupportedAccess) == 0 && (access.GrantedAccess & OpenNfsV40AccessMask.Read) != 0, "ACCESS decodes supported and granted masks.");

            uint seqid = 1U;
            OpenNfsV40OpenResult opened = await client.Files.OpenExistingV40Async(rootHandle, clientId, "client-owner", "file.txt", OpenNfsV40ShareAccess.Both, OpenNfsV40ShareDeny.Write, seqid++, cancellationToken).ConfigureAwait(false);
            Expect(opened.Status, OpenNfsV40Status.Ok, "OPEN");
            Nfs40Check.That(opened.StateId is not null && opened.ObjectFileHandle.Length > 0, "OPEN decodes the stateid and filehandle.");
            OpenNfsV40StateId openState = opened.StateId!;
            if (opened.RequiresConfirmation)
            {
                OpenNfsV40StateIdResult confirmed = await client.Files.ConfirmOpenV40Async(fileHandle, openState, seqid++, cancellationToken).ConfigureAwait(false);
                Expect(confirmed.Status, OpenNfsV40Status.Ok, "OPEN_CONFIRM");
                Nfs40Check.That(confirmed.StateId!.SequenceId == openState.SequenceId + 1U, "OPEN_CONFIRM decodes the next stateid seqid.");
                openState = confirmed.StateId;
            }

            Expect((await client.Files.OpenExistingV40Async(rootHandle, clientId, "client-other", "file.txt", OpenNfsV40ShareAccess.Write, OpenNfsV40ShareDeny.None, 1U, cancellationToken).ConfigureAwait(false)).Status, OpenNfsV40Status.ShareDenied, "OPEN against DENY_WRITE");

            OpenNfsV40ReadResult read = await client.Files.ReadV40Async(fileHandle, 0UL, 1024U, cancellationToken).ConfigureAwait(false);
            Expect(read.Status, OpenNfsV40Status.Ok, "READ");
            Nfs40Check.That(Encoding.UTF8.GetString(read.Data.Span) == Nfs40ComplianceServer.FileContent && read.EndOfFile, "READ decodes the data and eof.");
            OpenNfsV40WriteResult written = await client.Files.WriteV40Async(fileHandle, openState, 0UL, OpenNfsWriteStability.Unstable, Encoding.UTF8.GetBytes("HELLO"), cancellationToken).ConfigureAwait(false);
            Expect(written.Status, OpenNfsV40Status.Ok, "WRITE");
            Nfs40Check.That(written.Count == 5U && written.Verifier.Length == 8, "WRITE decodes count and verifier.");
            OpenNfsV40CommitResult committed = await client.Files.CommitV40Async(fileHandle, 0UL, 0U, cancellationToken).ConfigureAwait(false);
            Expect(committed.Status, OpenNfsV40Status.Ok, "COMMIT");
            Nfs40Check.That(committed.Verifier.Span.SequenceEqual(written.Verifier.Span), "COMMIT decodes the same verifier as WRITE.");
            Nfs40Check.That(File.ReadAllText(server.HostPath("file.txt")).StartsWith("HELLO", StringComparison.Ordinal), "The write reached the host file.");

            // RFC 7530 16.19.4: OPEN_DOWNGRADE returns to the bits of OPENs in effect, so the open-owner opens READ, DENY_NONE too.
            OpenNfsV40OpenResult reopened = await client.Files.OpenExistingV40Async(rootHandle, clientId, "client-owner", "file.txt", OpenNfsV40ShareAccess.Read, OpenNfsV40ShareDeny.None, seqid++, cancellationToken).ConfigureAwait(false);
            Expect(reopened.Status, OpenNfsV40Status.Ok, "OPEN again by the same open-owner");
            openState = reopened.StateId!;
            OpenNfsV40StateIdResult downgraded = await client.Files.DowngradeOpenV40Async(fileHandle, openState, seqid++, OpenNfsV40ShareAccess.Read, OpenNfsV40ShareDeny.None, cancellationToken).ConfigureAwait(false);
            Expect(downgraded.Status, OpenNfsV40Status.Ok, "OPEN_DOWNGRADE");
            OpenNfsV40StateIdResult closed = await client.Files.CloseV40Async(fileHandle, downgraded.StateId!, seqid++, cancellationToken).ConfigureAwait(false);
            Expect(closed.Status, OpenNfsV40Status.Ok, "CLOSE");
            Expect((await client.Files.CloseV40Async(fileHandle, downgraded.StateId!, seqid, cancellationToken).ConfigureAwait(false)).Status, OpenNfsV40Status.BadStateId, "CLOSE of a closed stateid");
        }

        private static async Task NamespaceAsync(OpenNfsClient client, Nfs40ComplianceServer server, CancellationToken cancellationToken)
        {
            _ = await EstablishAsync(client, "onfs-comp-v40-client-ns", cancellationToken).ConfigureAwait(false);
            byte[] root = (await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
            OpenNfsV40CreateResult directory = await client.Directories.CreateDirectoryV40Async(root, "made", cancellationToken).ConfigureAwait(false);
            Expect(directory.Status, OpenNfsV40Status.Ok, "CREATE NF4DIR");
            Nfs40Check.That(directory.DirectoryChangeInfo is not null && directory.ObjectFileHandle.Length > 0, "CREATE decodes change_info and the new filehandle.");
            Expect((await client.Directories.CreateDirectoryV40Async(root, "made", cancellationToken).ConfigureAwait(false)).Status, OpenNfsV40Status.Exists, "CREATE of an existing name");
            OpenNfsV40CreateResult link = await client.Directories.CreateSymbolicLinkV40Async(root, "lnk", "file.txt", cancellationToken).ConfigureAwait(false);
            Expect(link.Status, OpenNfsV40Status.Ok, "CREATE NF4LNK");
            OpenNfsV40ReadLinkResult target = await client.Files.ReadLinkV40Async(link.ObjectFileHandle.ToArray(), cancellationToken).ConfigureAwait(false);
            Expect(target.Status, OpenNfsV40Status.Ok, "READLINK");
            Nfs40Check.That(target.TargetPath == "file.txt", "READLINK decodes the target.");
            byte[] fileHandle = (await client.Directories.LookupV40Async(root, "file.txt", cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
            Expect((await client.Files.ReadLinkV40Async(fileHandle, cancellationToken).ConfigureAwait(false)).Status, OpenNfsV40Status.Invalid, "READLINK of a regular file");

            byte[] made = directory.ObjectFileHandle.ToArray();
            OpenNfsV40LinkResult hard = await client.Directories.CreateHardLinkV40Async(fileHandle, made, "hard.txt", cancellationToken).ConfigureAwait(false);
            Expect(hard.Status, OpenNfsV40Status.Ok, "LINK");
            Nfs40Check.That(hard.DirectoryChangeInfo is not null, "LINK decodes change_info.");
            OpenNfsV40RenameResult renamed = await client.Directories.RenameV40Async(made, "hard.txt", root, "moved.txt", cancellationToken).ConfigureAwait(false);
            Expect(renamed.Status, OpenNfsV40Status.Ok, "RENAME");
            Nfs40Check.That(renamed.SourceDirectoryChangeInfo is not null && renamed.TargetDirectoryChangeInfo is not null, "RENAME decodes both change_infos.");
            Nfs40Check.That(File.Exists(server.HostPath("moved.txt")), "The rename reached the host.");

            OpenNfsV40ReadDirectoryResult listing = await client.Directories.ReadDirectoryV40Async(root, 0UL, new byte[8], 8192U, cancellationToken).ConfigureAwait(false);
            Expect(listing.Status, OpenNfsV40Status.Ok, "READDIR");
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            for (int index = 0; index < listing.Entries.Count; index++)
            {
                names.Add(listing.Entries[index].Name);
            }

            Nfs40Check.That(names.SetEquals(new[] { "file.txt", "sub", "made", "lnk", "moved.txt" }) && listing.EndOfFile, "READDIR decodes every entry and eof, got " + string.Join(",", names) + ".");
            OpenNfsV40LookupResult parent = await client.Directories.LookupParentV40Async(made, cancellationToken).ConfigureAwait(false);
            Expect(parent.Status, OpenNfsV40Status.Ok, "LOOKUPP");
            Nfs40Check.That(parent.ObjectFileHandle.Span.SequenceEqual(root), "LOOKUPP decodes the parent filehandle.");
            OpenNfsV40SecurityInfoResult security = await client.Directories.GetSecurityInfoV40Async(root, "file.txt", cancellationToken).ConfigureAwait(false);
            Expect(security.Status, OpenNfsV40Status.Ok, "SECINFO");
            Nfs40Check.That(security.SecurityFlavors.Count > 0, "SECINFO decodes the flavors.");

            File.WriteAllText(server.HostPath("sub/inner.txt"), "x");
            Expect((await client.Directories.RemoveEntryV40Async(root, "sub", cancellationToken).ConfigureAwait(false)).Status, OpenNfsV40Status.NotEmpty, "REMOVE of a non-empty directory");
            OpenNfsV40DirectoryMutationResult removed = await client.Directories.RemoveEntryV40Async(root, "moved.txt", cancellationToken).ConfigureAwait(false);
            Expect(removed.Status, OpenNfsV40Status.Ok, "REMOVE");
            Nfs40Check.That(removed.DirectoryChangeInfo is not null && !File.Exists(server.HostPath("moved.txt")), "REMOVE decodes change_info and the file is gone.");
        }

        private static async Task LocksAsync(OpenNfsClient client, Nfs40ComplianceServer server, CancellationToken cancellationToken)
        {
            ulong clientId = await EstablishAsync(client, "onfs-comp-v40-client-locks", cancellationToken).ConfigureAwait(false);
            byte[] root = (await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
            OpenNfsV40OpenResult opened = await client.Files.OpenExistingV40Async(root, clientId, "lock-open-owner", "file.txt", OpenNfsV40ShareAccess.Both, OpenNfsV40ShareDeny.None, 1U, cancellationToken).ConfigureAwait(false);
            Expect(opened.Status, OpenNfsV40Status.Ok, "OPEN");
            byte[] handle = opened.ObjectFileHandle.ToArray();
            OpenNfsV40StateId openState = opened.StateId!;
            uint seqid = 2U;
            if (opened.RequiresConfirmation)
            {
                openState = (await client.Files.ConfirmOpenV40Async(handle, openState, seqid++, cancellationToken).ConfigureAwait(false)).StateId!;
            }

            Expect((await client.Locks.TestV40Async(handle, clientId, "tester", OpenNfsV40LockType.Write, 0UL, 100UL, cancellationToken).ConfigureAwait(false)).Status, OpenNfsV40Status.Ok, "LOCKT with nothing locked");
            OpenNfsV40LockResult locked = await client.Locks.LockFromOpenV40Async(handle, openState, seqid++, clientId, "holder", 1U, OpenNfsV40LockType.Write, 0UL, 10UL, false, cancellationToken).ConfigureAwait(false);
            Expect(locked.Status, OpenNfsV40Status.Ok, "LOCK");
            Nfs40Check.That(locked.StateId is not null, "LOCK decodes the lock stateid.");
            OpenNfsV40LockResult conflict = await client.Locks.TestV40Async(handle, clientId, "tester", OpenNfsV40LockType.Read, 5UL, 1UL, cancellationToken).ConfigureAwait(false);
            Expect(conflict.Status, OpenNfsV40Status.Denied, "LOCKT against the lock");
            Nfs40Check.That(conflict.Conflict is not null && conflict.Conflict.Offset == 0UL && conflict.Conflict.Length == 10UL && conflict.Conflict.LockType == OpenNfsV40LockType.Write && Encoding.UTF8.GetString(conflict.Conflict.Owner.Span) == "holder", "LOCKT decodes LOCK4denied.");
            OpenNfsV40LockResult extended = await client.Locks.LockV40Async(handle, locked.StateId!, 2U, OpenNfsV40LockType.Write, 10UL, 10UL, cancellationToken).ConfigureAwait(false);
            Expect(extended.Status, OpenNfsV40Status.Ok, "LOCK by the existing owner");
            OpenNfsV40LockResult unlocked = await client.Locks.UnlockV40Async(handle, extended.StateId!, 3U, OpenNfsV40LockType.Write, 0UL, 20UL, cancellationToken).ConfigureAwait(false);
            Expect(unlocked.Status, OpenNfsV40Status.Ok, "LOCKU");
            Nfs40Check.That(unlocked.StateId is not null && unlocked.StateId.SequenceId > extended.StateId!.SequenceId, "LOCKU decodes the newer lock stateid.");

            OpenNfsV40OpenResult other = await client.Files.OpenExistingV40Async(root, clientId, "lock-open-other", "file.txt", OpenNfsV40ShareAccess.Both, OpenNfsV40ShareDeny.None, 1U, cancellationToken).ConfigureAwait(false);
            OpenNfsV40StateId otherState = other.StateId!;
            uint otherSeqid = 2U;
            if (other.RequiresConfirmation)
            {
                otherState = (await client.Files.ConfirmOpenV40Async(handle, otherState, otherSeqid++, cancellationToken).ConfigureAwait(false)).StateId!;
            }

            Expect((await client.Locks.LockFromOpenV40Async(handle, openState, seqid++, clientId, "holder-2", 1U, OpenNfsV40LockType.Read, 50UL, 10UL, false, cancellationToken).ConfigureAwait(false)).Status, OpenNfsV40Status.Ok, "READ_LT");
            OpenNfsV40LockResult denied = await client.Locks.LockFromOpenV40Async(handle, otherState, otherSeqid++, clientId, "contender", 1U, OpenNfsV40LockType.Write, 55UL, 1UL, false, cancellationToken).ConfigureAwait(false);
            Expect(denied.Status, OpenNfsV40Status.Denied, "LOCK against a read lock");
            Nfs40Check.That(denied.Conflict is not null && denied.Conflict.Offset == 50UL && denied.Conflict.LockType == OpenNfsV40LockType.Read, "LOCK decodes LOCK4denied.");
        }

        private static async Task DelegationAndSetAttrAsync(OpenNfsClient client, Nfs40ComplianceServer server, CancellationToken cancellationToken)
        {
            TestNfsDelegations delegations = server.ReadDelegations!;
            ulong clientId = await EstablishAsync(client, "onfs-comp-v40-client-deleg", cancellationToken).ConfigureAwait(false);
            byte[] root = (await client.Directories.GetRootV40Async(cancellationToken).ConfigureAwait(false)).ObjectFileHandle.ToArray();
            OpenNfsV40OpenResult opened = await client.Files.OpenExistingV40Async(root, clientId, "deleg-owner", "file.txt", OpenNfsV40ShareAccess.Read, OpenNfsV40ShareDeny.None, 1U, cancellationToken).ConfigureAwait(false);
            Expect(opened.Status, OpenNfsV40Status.Ok, "OPEN");
            Nfs40Check.That(opened.Delegation is not null && opened.Delegation.DelegationType == OpenNfsV40DelegationType.Read, "OPEN decodes OPEN_DELEGATE_READ.");
            byte[] handle = opened.ObjectFileHandle.ToArray();
            OpenNfsV40DelegationReturnResult returned = await client.Files.ReturnDelegationV40Async(handle, opened.Delegation!.StateId, cancellationToken).ConfigureAwait(false);
            Expect(returned.Status, OpenNfsV40Status.Ok, "DELEGRETURN");
            Nfs40Check.That(delegations.WasReturned(server.HostPath("file.txt")), "The host saw the return.");
            Expect((await client.Files.ReturnDelegationV40Async(handle, opened.Delegation.StateId, cancellationToken).ConfigureAwait(false)).Status, OpenNfsV40Status.BadStateId, "A second DELEGRETURN");

            OpenNfsV40SetIdentityResult identity = await client.Files.SetOwnerAndGroupV40Async(handle, "0", "0", cancellationToken).ConfigureAwait(false);
            await using Nfs40ComplianceClient wire = await Nfs40ComplianceClient.ConnectAsync(server.Port, cancellationToken).ConfigureAwait(false);
            OpenNFS.Protocol.V40.Generated.COMPOUND4res raw = await wire.SendAsync(cancellationToken, Nfs40Ops.PutFh(handle), Nfs40Ops.SetAttr(Nfs40Ops.AnonymousStateId, OwnerAttributes("0", "0"))).ConfigureAwait(false);
            Nfs40Check.That((uint)identity.Status == (uint)Nfs40Ops.StatusOf(Nfs40Check.Last(raw)), "The client's SETATTR status (" + identity.Status + ") is the server's (" + Nfs40Ops.StatusOf(Nfs40Check.Last(raw)) + ").");
        }

        private static OpenNFS.Protocol.V40.Generated.fattr4 OwnerAttributes(string owner, string group)
        {
            OpenNFS.Rpc.Xdr.XdrWriter writer = new OpenNFS.Rpc.Xdr.XdrWriter();
            writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(owner));
            writer.WriteVariableOpaque(Encoding.UTF8.GetBytes(group));
            return Nfs40Ops.Attributes(Nfs40Ops.Bitmap(36, 37), writer.ToArray());
        }
    }
}
