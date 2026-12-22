namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.Internal;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// Forged and out-of-export filehandles. A handle a client wrote itself does not authenticate, and a handle whose target
    /// lies outside every configured export resolves as not found, so NFSv3, NFSv4.0, NFSv4.1, NFSv4.2, and NLM answer it
    /// as stale: RFC 1813 Section 2.6 NFS3ERR_STALE and RFC 8881 Section 15.1.2.7 NFS4ERR_STALE ("access to it has been
    /// revoked"), RFC 7530 Section 13.1.2.7. MOUNT hands out root handles only for configured export paths.
    /// </summary>
    internal static class HardeningConfineForgedHandleCases
    {
        internal static async Task ForgedHandlesAreStaleOnEveryProtocolAsync(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(true, cancellationToken).ConfigureAwait(false);
            HardeningConfineTree tree = HardeningConfineTree.SkipReason is null ? HardeningConfineTree.Create(harness) : throw new InvalidOperationException(HardeningConfineTree.SkipReason);
            HardeningDecodeCompoundSession v40 = await HardeningDecodeCompoundSession.CreateAsync(harness, 0U, cancellationToken).ConfigureAwait(false);
            HardeningDecodeCompoundSession v41 = await HardeningDecodeCompoundSession.CreateAsync(harness, 1U, cancellationToken).ConfigureAwait(false);
            HardeningDecodeCompoundSession v42 = await HardeningDecodeCompoundSession.CreateAsync(harness, 2U, cancellationToken).ConfigureAwait(false);
            HardeningConfineStatus status = new HardeningConfineStatus();

            // The handles the server issued work on every protocol.
            byte[] hello = (await harness.Server.CreateFileHandleAsync(new NfsFileHandleTarget("/", Path.Combine(harness.ExportSource, "hello.txt")), cancellationToken).ConfigureAwait(false)).ToArray();
            byte[]? helloData = await HardeningConfineWire.V3ReadAsync(harness, hello, status, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(helloData is not null, "NFSv3 READ of an issued handle must succeed, got " + status.Value + ".");
            foreach (HardeningDecodeCompoundSession session in new[] { v40, v41, v42 })
            {
                HardeningDecodeCompoundReply put = await HardeningConfineWire.V4Async(session, session.Name + " PUTFH of an issued handle", cancellationToken, HardeningConfineWire.PutFh(hello)).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, put, 0), session.Name + " PUTFH of an issued handle", HardeningConfineWire.Nfs4Ok);
            }

            foreach (KeyValuePair<string, byte[]> forged in await CreateForgedHandlesAsync(harness.Server, tree, cancellationToken).ConfigureAwait(false))
            {
                string context = "a handle " + forged.Key;
                HardeningConfineWire.Expect(forged.Value.Length <= 64, context + " must fit NFS3_FHSIZE for this case, got " + forged.Value.Length + " bytes.");

                await HardeningConfineWire.V3FileIdAsync(harness, forged.Value, status, cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(status.Value, "NFSv3 GETATTR of " + context + " (RFC 1813 2.6)", HardeningConfineWire.Nfs3ErrStale, HardeningConfineWire.Nfs3ErrBadHandle);
                byte[]? data = await HardeningConfineWire.V3ReadAsync(harness, forged.Value, status, cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.Expect(data is null, "NFSv3 READ of " + context + " returned data.");
                HardeningConfineWire.ExpectStatus(status.Value, "NFSv3 READ of " + context, HardeningConfineWire.Nfs3ErrStale, HardeningConfineWire.Nfs3ErrBadHandle);
                byte[]? child = await HardeningConfineWire.V3LookupAsync(harness, forged.Value, "hosts", status, cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.Expect(child is null, "NFSv3 LOOKUP in " + context + " returned a handle.");

                foreach (HardeningDecodeCompoundSession session in new[] { v40, v41, v42 })
                {
                    HardeningDecodeCompoundReply reply = session.MinorVersion == 2U
                        ? await HardeningConfineWire.V4Async(session, session.Name + " PUTFH of " + context, cancellationToken, HardeningConfineWire.PutFh(forged.Value), HardeningConfineWire.ReadPlusAnonymous()).ConfigureAwait(false)
                        : await HardeningConfineWire.V4Async(session, session.Name + " PUTFH of " + context, cancellationToken, HardeningConfineWire.PutFh(forged.Value), HardeningConfineWire.GetAttrTypeAndSize(), HardeningConfineWire.ReadAnonymous()).ConfigureAwait(false);
                    HardeningConfineWire.ExpectStatus(HardeningConfineWire.StatusOf(session, reply, 0), session.Name + " PUTFH of " + context + " (RFC 8881 15.1.2.7)", HardeningConfineWire.Nfs4ErrStale, HardeningConfineWire.Nfs4ErrBadHandle);
                    HardeningConfineWire.Expect(HardeningConfineWire.StatusOf(session, reply, 1) is null, session.Name + ": the COMPOUND must stop at the failed PUTFH of " + context + ".");
                }

            }

            tree.ExpectCanariesUntouched("forged handles");
        }

        internal static async Task NlmForgedHandlesAreStaleAsync(CancellationToken cancellationToken)
        {
            // NLM needs a locking host; the in-memory one keeps host paths that never touch the disk.
            CapabilityAwareDictionaryNfsFileSystem fileSystem = new CapabilityAwareDictionaryNfsFileSystem(
                new Dictionary<string, OpenNFS.Server.NfsPathKind>(StringComparer.OrdinalIgnoreCase)
                {
                    [@"C:\locks"] = OpenNFS.Server.NfsPathKind.Directory,
                    [@"C:\locks\data.bin"] = OpenNFS.Server.NfsPathKind.File,
                    [@"C:\locks2"] = OpenNFS.Server.NfsPathKind.Directory,
                    [@"C:\locks2\secret.bin"] = OpenNFS.Server.NfsPathKind.File,
                    [@"C:\secret.bin"] = OpenNFS.Server.NfsPathKind.File,
                });
            OpenNfsServer server = new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .AddExport("/", @"C:\locks")
                .Build();
            OpenNFS.Protocol.V3.Nlm.NlmV4Service service = new OpenNFS.Protocol.V3.Nlm.NlmV4Service(server, recoveryCoordinator: new OpenNFS.Protocol.V3.Nsm.NsmRecoveryCoordinator());
            Func<OpenNFS.Rpc.RpcMessages.RpcMessageEnvelope, CancellationToken, Task<OpenNFS.Rpc.RpcMessages.RpcMessageEnvelope>> nlm = service.DispatchAsync;

            byte[] inside = (await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", @"C:\locks\data.bin"), cancellationToken).ConfigureAwait(false)).ToArray();
            int granted = await HardeningConfineWire.NlmLockAsync(nlm, inside, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.ExpectStatus(granted, "NLM v4 LOCK of an issued handle", HardeningConfineWire.NlmGranted);
            await HardeningConfineWire.NlmUnlockAsync(nlm, inside, cancellationToken).ConfigureAwait(false);

            List<KeyValuePair<string, byte[]>> forged = new List<KeyValuePair<string, byte[]>>
            {
                new KeyValuePair<string, byte[]>("written by the client", Encoding.UTF8.GetBytes("ONFSH1\0/\0C:\\secret.bin\0\0")),
                new KeyValuePair<string, byte[]>("the server authenticated for a sibling of the export", (await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", @"C:\locks2\secret.bin"), cancellationToken).ConfigureAwait(false)).ToArray()),
                new KeyValuePair<string, byte[]>("the server authenticated for a file above the export", (await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", @"C:\secret.bin"), cancellationToken).ConfigureAwait(false)).ToArray()),
                new KeyValuePair<string, byte[]>("the server authenticated with a .. component", (await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", @"C:\locks\..\secret.bin"), cancellationToken).ConfigureAwait(false)).ToArray()),
            };
            foreach (KeyValuePair<string, byte[]> item in forged)
            {
                int locked = await HardeningConfineWire.NlmLockAsync(nlm, item.Value, cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(locked, "NLM v4 LOCK of a handle " + item.Key, HardeningConfineWire.NlmStaleFh);
                int tested = await HardeningConfineWire.NlmTestAsync(nlm, item.Value, cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.ExpectStatus(tested, "NLM v4 TEST of a handle " + item.Key, HardeningConfineWire.NlmStaleFh);
            }
        }

        internal static async Task MountHandsOutOnlyConfiguredExportsAsync(CancellationToken cancellationToken)
        {
            await using HardeningDecodeHarness harness = await HardeningDecodeHarness.CreateAsync(true, cancellationToken).ConfigureAwait(false);
            HardeningConfineStatus status = new HardeningConfineStatus();
            byte[]? root = await HardeningConfineWire.MountAsync(harness, "/", status, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(root is not null, "MOUNT of the configured export \"/\" must succeed, got " + status.Value + ".");
            ulong? rootId = await HardeningConfineWire.V3FileIdAsync(harness, root!, status, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(rootId.HasValue, "The handle MOUNT returned must work, got " + status.Value + ".");

            string[] refused = new[]
            {
                "/..",
                "/../",
                "/../etc",
                "/./",
                "//",
                "/etc",
                "/x2",
                harness.ExportSource,
                Path.Combine(harness.ExportSource, ".."),
                "/hello.txt",
            };
            foreach (string path in refused)
            {
                byte[]? handle = await HardeningConfineWire.MountAsync(harness, path, status, cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.Expect(handle is null, "MOUNT of \"" + path + "\", which is no configured export path, must not return a handle.");
                HardeningConfineWire.ExpectStatus(status.Value, "MOUNT of \"" + path + "\" (RFC 1813 Appendix I MNT3ERR_NOENT)", HardeningConfineWire.MountErrNoEnt, 13);
            }
        }

        internal static async Task EveryProviderIsConfinedAsync(CancellationToken cancellationToken)
        {
            string scratch = DurableFileHandleCases.CreateScratchDirectory();
            try
            {
                string export = Path.Combine(scratch, "export");
                string sibling = Path.Combine(scratch, "export2");
                Directory.CreateDirectory(export);
                Directory.CreateDirectory(sibling);
                File.WriteAllText(Path.Combine(export, "inside.txt"), "inside");
                File.WriteAllText(Path.Combine(sibling, "outside.txt"), "outside");
                NfsFileHandleTarget inside = new NfsFileHandleTarget("/", Path.Combine(export, "inside.txt"));
                NfsFileHandleTarget[] outside = new[]
                {
                    new NfsFileHandleTarget("/", Path.Combine(sibling, "outside.txt")),
                    new NfsFileHandleTarget("/", Path.Combine(export, "..", "export2", "outside.txt")),
                    new NfsFileHandleTarget("/elsewhere", Path.Combine(sibling, "outside.txt")),
                    new NfsFileHandleTarget("/", OperatingSystem.IsWindows() ? @"C:\Windows\win.ini" : "/etc/hosts"),
                };

                using DurableFileHandleProvider durable = new DurableFileHandleProvider(Path.Combine(scratch, "durable"));
                List<KeyValuePair<string, IFileHandleProvider>> providers = new List<KeyValuePair<string, IFileHandleProvider>>
                {
                    new KeyValuePair<string, IFileHandleProvider>("IntrinsicHandleProvider", new IntrinsicHandleProvider(IntrinsicHandleProvider.CreateSecret())),
                    new KeyValuePair<string, IFileHandleProvider>("PersistentMappingHandleProvider", new PersistentMappingHandleProvider(Path.Combine(scratch, "mapping.json"))),
                    new KeyValuePair<string, IFileHandleProvider>("DurableFileHandleProvider", durable),
                    new KeyValuePair<string, IFileHandleProvider>("a host provider", new HardeningConfineEchoProvider()),
                };

                foreach (KeyValuePair<string, IFileHandleProvider> provider in providers)
                {
                    OpenNfsServer server = new OpenNfsServerBuilder()
                        .UseLocalFileSystem()
                        .UseFileHandleProvider(provider.Value)
                        .AddExport("/", export)
                        .Build();
                    NfsFileHandle insideHandle = await server.CreateFileHandleAsync(inside, cancellationToken).ConfigureAwait(false);
                    NfsFileHandleResolution resolved = await server.ResolveFileHandleAsync(insideHandle, cancellationToken).ConfigureAwait(false);
                    HardeningConfineWire.Expect(resolved.Found, provider.Key + ": a handle inside the export must resolve.");
                    foreach (NfsFileHandleTarget target in outside)
                    {
                        NfsFileHandle handle = await server.CreateFileHandleAsync(target, cancellationToken).ConfigureAwait(false);
                        NfsResolveFileHandleResponse direct = await provider.Value.ResolveAsync(new NfsResolveFileHandleRequest(handle, cancellationToken)).ConfigureAwait(false);
                        HardeningConfineWire.Expect(direct.Resolution.Found, provider.Key + ": the provider itself resolves its handle for " + target.SourcePath + " (the server must still refuse it).");
                        NfsFileHandleResolution confined = await server.ResolveFileHandleAsync(handle, cancellationToken).ConfigureAwait(false);
                        HardeningConfineWire.Expect(!confined.Found, provider.Key + ": a handle for " + target.SourcePath + " (export path " + target.ExportPath + ") is outside every export and must not resolve.");
                    }
                }

                // With no export at all, nothing resolves.
                OpenNfsServer unexported = new OpenNfsServerBuilder().UseLocalFileSystem().Build();
                NfsFileHandle unexportedHandle = await unexported.CreateFileHandleAsync(inside, cancellationToken).ConfigureAwait(false);
                NfsFileHandleResolution unexportedResolution = await unexported.ResolveFileHandleAsync(unexportedHandle, cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.Expect(!unexportedResolution.Found, "A server with no export must resolve no handle.");
            }
            finally
            {
                DurableFileHandleCases.DeleteScratchDirectory(scratch);
            }
        }

        internal static async Task OpaqueIdentityHostsDecideMembershipAsync(CancellationToken cancellationToken)
        {
            OpaqueIdentityReferenceFileSystem fileSystem = new OpaqueIdentityReferenceFileSystem();
            OpenNfsServer server = new OpenNfsServerBuilder()
                .UseFileSystem(fileSystem)
                .AddExport("/", OpaqueIdentityReferenceFileSystem.RootId)
                .Build();
            NfsFileHandle root = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", OpaqueIdentityReferenceFileSystem.RootId), cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect((await server.ResolveFileHandleAsync(root, cancellationToken).ConfigureAwait(false)).Found, "The export root of an opaque-identity host must resolve.");
            foreach (string identifier in new[] { "n:999999", "/etc/hosts", OpaqueIdentityReferenceFileSystem.RootId + "/../x" })
            {
                NfsFileHandle handle = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", identifier), cancellationToken).ConfigureAwait(false);
                NfsFileHandleResolution resolution = await server.ResolveFileHandleAsync(handle, cancellationToken).ConfigureAwait(false);
                HardeningConfineWire.Expect(!resolution.Found, "An object \"" + identifier + "\" the host's CheckExportMembershipAsync does not place in the export must not resolve.");
            }
        }

        internal static Task PathComparisonUsesComponentBoundariesAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExpectInside("/export", "/export", true);
            ExpectInside("/export/a/b", "/export", true);
            ExpectInside("/export/", "/export", true);
            ExpectInside("/export//a", "/export/", true);
            ExpectInside("/export2", "/export", false);
            ExpectInside("/export2/a", "/export", false);
            ExpectInside("/exp", "/export", false);
            ExpectInside("/export/../etc", "/export", false);
            ExpectInside("/export/a/../../etc", "/export", false);
            ExpectInside("/export/./a", "/export", false);
            ExpectInside("/export/a/..", "/export", false);
            ExpectInside("export/a", "/export", false);
            ExpectInside("/etc/hosts", "/", true);
            ExpectInside(@"C:\locks\data.bin", @"C:\locks", true);
            ExpectInside(@"C:\locks2\data.bin", @"C:\locks", false);
            ExpectInside(@"C:\locks\..\x", @"C:\locks", false);
            ExpectInside(@"C:\locks\a\..\..\x", @"C:\locks", false);
            ExpectInside("/export/a\0b", "/export", false);
            ExpectInside("/srv/data/x", "/srv/other/../data", true);
            return Task.CompletedTask;
        }

        internal static async Task RealPathsResolveLinksAndCaseAsync(CancellationToken cancellationToken)
        {
            string scratch = DurableFileHandleCases.CreateScratchDirectory();
            try
            {
                string export = Path.Combine(scratch, "export");
                Directory.CreateDirectory(Path.Combine(export, "sub"));
                Directory.CreateDirectory(Path.Combine(scratch, "export2"));
                File.WriteAllText(Path.Combine(export, "sub", "inside.txt"), "inside");
                File.WriteAllText(Path.Combine(scratch, "export2", "outside.txt"), "outside");
                Directory.CreateSymbolicLink(Path.Combine(export, "sideways"), Path.Combine("..", "export2"));
                Directory.CreateSymbolicLink(Path.Combine(export, "inner"), "sub");

                // The scratch directory is under the temporary directory, which on macOS is itself reached through a
                // symbolic link (/var -> /private/var): the export root resolves, and paths under it stay inside.
                OpenNfsServer server = new OpenNfsServerBuilder().UseLocalFileSystem().AddExport("/", export).Build();
                await ExpectResolvesAsync(server, Path.Combine(export, "sub", "inside.txt"), true, cancellationToken).ConfigureAwait(false);
                await ExpectResolvesAsync(server, Path.Combine(export, "sideways"), true, cancellationToken).ConfigureAwait(false);
                await ExpectResolvesAsync(server, Path.Combine(export, "inner", "inside.txt"), true, cancellationToken).ConfigureAwait(false);
                await ExpectResolvesAsync(server, Path.Combine(export, "sideways", "outside.txt"), false, cancellationToken).ConfigureAwait(false);
                await ExpectResolvesAsync(server, Path.Combine(scratch, "export2", "outside.txt"), false, cancellationToken).ConfigureAwait(false);

                string upper = Path.Combine(scratch, "EXPORT");
                if (Directory.Exists(upper))
                {
                    // A case-insensitive host file system (the macOS and Windows default): an export configured with
                    // another case resolves to the same directory, and a sibling is still outside it.
                    OpenNfsServer folded = new OpenNfsServerBuilder().UseLocalFileSystem().AddExport("/", upper).Build();
                    await ExpectResolvesAsync(folded, Path.Combine(upper, "sub", "inside.txt"), true, cancellationToken).ConfigureAwait(false);
                    await ExpectResolvesAsync(folded, Path.Combine(upper, "sideways", "outside.txt"), false, cancellationToken).ConfigureAwait(false);
                    await ExpectResolvesAsync(folded, Path.Combine(scratch, "EXPORT2", "outside.txt"), false, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                DurableFileHandleCases.DeleteScratchDirectory(scratch);
            }
        }

        private static async Task ExpectResolvesAsync(OpenNfsServer server, string sourcePath, bool expected, CancellationToken cancellationToken)
        {
            NfsFileHandle handle = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", sourcePath), cancellationToken).ConfigureAwait(false);
            NfsFileHandleResolution resolution = await server.ResolveFileHandleAsync(handle, cancellationToken).ConfigureAwait(false);
            HardeningConfineWire.Expect(resolution.Found == expected, "A handle for " + sourcePath + " must " + (expected ? string.Empty : "not ") + "resolve.");
        }

        private static void ExpectInside(string sourcePath, string root, bool expected)
        {
            bool actual = NfsExportConfinement.IsLexicallyInside(sourcePath, root);
            HardeningConfineWire.Expect(actual == expected, "\"" + sourcePath.Replace("\0", "\\0", StringComparison.Ordinal) + "\" must " + (expected ? string.Empty : "not ") + "be inside \"" + root + "\".");
        }

        private static async Task<List<KeyValuePair<string, byte[]>>> CreateForgedHandlesAsync(OpenNfsServer server, HardeningConfineTree tree, CancellationToken cancellationToken)
        {
            string hosts = OperatingSystem.IsWindows() ? @"C:\Windows\win.ini" : "/etc/hosts";
            List<KeyValuePair<string, byte[]>> handles = new List<KeyValuePair<string, byte[]>>
            {
                // The reported repro: the pre-0.3.0 intrinsic format, written by the client, no authenticator.
                new KeyValuePair<string, byte[]>("written by the client naming " + hosts, Encoding.UTF8.GetBytes("ONFSH1\0/\0" + hosts + "\0\0")),
                new KeyValuePair<string, byte[]>("written by the client with a zero authenticator", Encoding.UTF8.GetBytes("ONFSH1\0/\0" + hosts + "\0\0" + new string('\0', IntrinsicHandleProvider.AuthenticatorLengthBytes))),
                new KeyValuePair<string, byte[]>("written by the client in the digest form", Encoding.ASCII.GetBytes("ONFSH2" + new string('A', 32))),
                new KeyValuePair<string, byte[]>("written by the client in the durable form", Encoding.ASCII.GetBytes("ONFSH3" + new string('\u0001', 20))),
            };

            // Handles the server itself authenticated, for targets outside the export: confinement alone must refuse them.
            string[] outside = new[]
            {
                hosts,
                tree.CanaryPath,
                tree.SiblingCanaryPath,
                Path.Combine(tree.ExportSource, "..", "outside", "canary.txt"),
                Path.Combine(tree.ExportSource, "up", "canary.txt"),
                Path.Combine(tree.ExportSource, "link", hosts.TrimStart('/')),
            };
            foreach (string sourcePath in outside)
            {
                NfsFileHandle handle = await server.CreateFileHandleAsync(new NfsFileHandleTarget("/", sourcePath), cancellationToken).ConfigureAwait(false);
                handles.Add(new KeyValuePair<string, byte[]>("the server authenticated for " + sourcePath, handle.ToArray()));
            }

            return handles;
        }
    }
}
