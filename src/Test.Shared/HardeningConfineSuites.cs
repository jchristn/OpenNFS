namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Export confinement: forged filehandles, handles outside every export, the HMAC that authenticates intrinsic and
    /// durable handles, the server secret, and symbolic links that point out of a LocalNfsFileSystem export, on NFSv3,
    /// NFSv4.0, NFSv4.1, NFSv4.2, NLM, and MOUNT. See docs/filehandles.md.
    /// </summary>
    internal static class HardeningConfineSuites
    {
        private const string SuiteId = "HardeningConfineSuites";

        internal static TestSuiteDescriptor Create()
        {
            return new TestSuiteDescriptor(
                suiteId: SuiteId,
                displayName: "Hardening: filehandles and paths confined to the exports",
                cases: new List<TestCaseDescriptor>
                {
                    Case("ForgedHandlesAreStaleOnEveryProtocol", "Client-written handles (the ONFSH1 /etc/hosts repro) and server-authenticated handles outside the export are NFS3ERR_STALE, and NFS4ERR_STALE on v4.0, v4.1, and v4.2, and read nothing (RFC 1813 2.6, RFC 7530 13.1.2.7, RFC 8881 15.1.2.7)", HardeningConfineForgedHandleCases.ForgedHandlesAreStaleOnEveryProtocolAsync, HardeningConfineTree.SkipReason),
                    Case("NlmForgedHandlesAreStale", "NLM v4 LOCK and TEST of a client-written handle, or of a server-authenticated handle for a file beside or above the export, are NLM4_STALE_FH; an issued handle is NLM4_GRANTED", HardeningConfineForgedHandleCases.NlmForgedHandlesAreStaleAsync, null),
                    Case("MountHandsOutOnlyConfiguredExports", "MOUNT MNT returns a handle only for a configured export path; \"/..\", \"/etc\", the host source path, and other paths are MNT3ERR_NOENT (RFC 1813 Appendix I)", HardeningConfineForgedHandleCases.MountHandsOutOnlyConfiguredExportsAsync, null),
                    Case("EveryProviderIsConfined", "IntrinsicHandleProvider, PersistentMappingHandleProvider, DurableFileHandleProvider, and a host provider that trusts the client all resolve only targets inside a configured export through the server", HardeningConfineForgedHandleCases.EveryProviderIsConfinedAsync, null),
                    Case("OpaqueIdentityHostsDecideMembership", "With an INfsObjectIdentity host the server asks CheckExportMembershipAsync, and an object outside the export does not resolve", HardeningConfineForgedHandleCases.OpaqueIdentityHostsDecideMembershipAsync, null),
                    Case("PathComparisonUsesComponentBoundaries", "Source paths are compared by component: /export2 is not in /export, and a . or .. component is never inside", HardeningConfineForgedHandleCases.PathComparisonUsesComponentBoundariesAsync, null),
                    Case("RealPathsResolveLinksAndCase", "LocalNfsFileSystem handles are compared by canonical real path: links through the export's parent resolve, a link out of the export is outside, and an export configured in another case on a case-insensitive host file system still confines", HardeningConfineForgedHandleCases.RealPathsResolveLinksAndCaseAsync, HardeningConfineTree.SkipReason),
                    Case("AlteredHandlesDoNotAuthenticate", "Every byte of an intrinsic handle is authenticated; handles fit NFS3_FHSIZE; a handle under another secret does not resolve; an inline handle resolves in a new provider with the same secret (RFC 1813 2.5, RFC 7530 4.2.1)", HardeningConfineSecretCases.AlteredHandlesDoNotAuthenticateAsync, null),
                    Case("ServerSecretIsConfigurable", "OpenNfsServerSettings.FileHandleSecret: random per server by default, loaded or created by UseFileHandleSecretFile (owner-only), shared by cluster nodes, and length-validated", HardeningConfineSecretCases.ServerSecretIsConfigurableAsync, null),
                    Case("DurableHandlesAreAuthenticated", "DurableFileHandleProvider handles carry an HMAC under the state directory's secret, so a guessed handle id does not resolve; handles survive reopening the state", HardeningConfineSecretCases.DurableHandlesAreAuthenticatedAsync, null),
                    Case("LocalFileSystemNeverFollowsLinks", "LocalNfsFileSystem called directly never reads, writes, creates, renames, links, or removes through a symbolic link in the last component or used as a directory, and a dangling link's name counts as existing", HardeningConfineFileSystemCases.LocalFileSystemNeverFollowsLinksAsync, HardeningConfineTree.SkipReason),
                    Case("V3SymlinksNeverLeaveTheExport", "NFSv3 LOOKUP through a symbolic link is NFS3ERR_NOTDIR, LOOKUP \"..\" stays in the export, READLINK returns the link text, and READ, WRITE, SETATTR, CREATE, MKDIR, SYMLINK, REMOVE, RENAME, LINK, and READDIR never touch the canary outside (RFC 1813 3.3.3)", HardeningConfineSymlinkCases.V3SymlinksNeverLeaveTheExportAsync, HardeningConfineTree.SkipReason),
                    Case("V40SymlinksNeverLeaveTheExport", "NFSv4.0 LOOKUP through a symbolic link is NFS4ERR_SYMLINK or NFS4ERR_NOTDIR, \".\" and \"..\" are refused, and OPEN, CREATE, REMOVE, RENAME, LINK, READ, WRITE, and SETATTR never touch the canary outside (RFC 7530 16.13.5, 12.7)", HardeningConfineSymlinkCases.V40SymlinksNeverLeaveTheExportAsync, HardeningConfineTree.SkipReason),
                    Case("V41SymlinksNeverLeaveTheExport", "NFSv4.1 LOOKUP through a symbolic link is NFS4ERR_SYMLINK or NFS4ERR_NOTDIR, OPEN of a link is NFS4ERR_SYMLINK, and nothing outside the export is touched (RFC 8881 18.13.4, 18.16.4, 14.5)", HardeningConfineSymlinkCases.V41SymlinksNeverLeaveTheExportAsync, HardeningConfineTree.SkipReason),
                    Case("V42SymlinksNeverLeaveTheExport", "NFSv4.2 LOOKUP through a symbolic link is NFS4ERR_SYMLINK or NFS4ERR_NOTDIR and READ_PLUS of a link's handle reads nothing (RFC 8881 18.13.4, RFC 7862 15.10)", HardeningConfineSymlinkCases.V42SymlinksNeverLeaveTheExportAsync, HardeningConfineTree.SkipReason),
                });
        }

        private static TestCaseDescriptor Case(string caseId, string displayName, Func<CancellationToken, Task> execute, string? skipReason)
        {
            return new TestCaseDescriptor(
                suiteId: SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                skipReason: skipReason,
                executeAsync: execute);
        }
    }
}
