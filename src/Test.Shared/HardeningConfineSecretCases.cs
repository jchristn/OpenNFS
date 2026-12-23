namespace Test.Shared
{
    using System;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// The HMAC that authenticates <see cref="IntrinsicHandleProvider"/> and <see cref="DurableFileHandleProvider"/>
    /// handles, and the server secret behind it: handles stay within NFS3_FHSIZE (RFC 1813 Section 2.5) and NFS4_FHSIZE
    /// (RFC 7530 Section 4.2.1), a handle altered by the client or made under another secret resolves to nothing, and a
    /// kept or shared secret keeps handles valid across restarts and cluster nodes.
    /// </summary>
    internal static class HardeningConfineSecretCases
    {
        internal static async Task AlteredHandlesDoNotAuthenticateAsync(CancellationToken cancellationToken)
        {
            byte[] secret = IntrinsicHandleProvider.CreateSecret();
            IntrinsicHandleProvider provider = new IntrinsicHandleProvider(secret);
            NfsFileHandleTarget shortTarget = new NfsFileHandleTarget("/", "/srv/a.txt");
            NfsFileHandleTarget deepTarget = new NfsFileHandleTarget("/", "/srv/" + new string('d', 300) + "/file.txt");
            foreach (NfsFileHandleTarget target in new[] { shortTarget, deepTarget })
            {
                byte[] handle = (await CreateAsync(provider, target, cancellationToken).ConfigureAwait(false)).ToArray();
                Expect(handle.Length <= 64, "Every intrinsic handle must fit NFS3_FHSIZE (64), got " + handle.Length + " bytes.");
                Expect((await ResolveAsync(provider, handle, cancellationToken).ConfigureAwait(false)).Found, "An issued handle must resolve.");
                for (int index = 0; index < handle.Length; index++)
                {
                    byte[] altered = (byte[])handle.Clone();
                    altered[index] ^= 0x01;
                    Expect(!(await ResolveAsync(provider, altered, cancellationToken).ConfigureAwait(false)).Found, "A handle with byte " + index + " altered must not resolve.");
                }

                Expect(!(await ResolveAsync(provider, handle.AsSpan(0, handle.Length - 1).ToArray(), cancellationToken).ConfigureAwait(false)).Found, "A truncated handle must not resolve.");
                Expect(!(await ResolveAsync(new IntrinsicHandleProvider(IntrinsicHandleProvider.CreateSecret()), handle, cancellationToken).ConfigureAwait(false)).Found, "A handle made under another secret must not resolve.");
                Expect(!(await ResolveAsync(new IntrinsicHandleProvider(), handle, cancellationToken).ConfigureAwait(false)).Found, "A handle must not resolve in a provider with a random secret.");
            }

            // An inline handle needs no state: a new provider with the same secret resolves it (a restart that kept the
            // secret, or another cluster node). A digest handle is volatile and needs the provider that made it.
            byte[] inline = (await CreateAsync(provider, shortTarget, cancellationToken).ConfigureAwait(false)).ToArray();
            Expect((await ResolveAsync(new IntrinsicHandleProvider(secret), inline, cancellationToken).ConfigureAwait(false)).Found, "An inline handle must resolve in a new provider with the same secret.");
            byte[] digest = (await CreateAsync(provider, deepTarget, cancellationToken).ConfigureAwait(false)).ToArray();
            Expect(digest.Length == IntrinsicHandleProvider.DigestHandleLengthBytes, "A deep target must get a " + IntrinsicHandleProvider.DigestHandleLengthBytes + "-byte digest handle.");
            Expect(!(await ResolveAsync(new IntrinsicHandleProvider(secret), digest, cancellationToken).ConfigureAwait(false)).Found, "A digest handle is unknown to a new provider.");

            // The longest inline target: an encoded target of 52 bytes plus the 12-byte authenticator is exactly 64.
            string exactly = "/srv/" + new string('e', 64 - IntrinsicHandleProvider.AuthenticatorLengthBytes - 6 - 4 - 1 - 5);
            byte[] boundary = (await CreateAsync(provider, new NfsFileHandleTarget("/", exactly), cancellationToken).ConfigureAwait(false)).ToArray();
            Expect(boundary.Length == IntrinsicHandleProvider.InlineHandleLimitBytes, "A target that fills the inline limit must be a 64-byte inline handle, got " + boundary.Length + ".");
            byte[] over = (await CreateAsync(provider, new NfsFileHandleTarget("/", exactly + "f"), cancellationToken).ConfigureAwait(false)).ToArray();
            Expect(over.Length == IntrinsicHandleProvider.DigestHandleLengthBytes, "A target one byte past the inline limit must get a digest handle, got " + over.Length + ".");
        }

        internal static async Task ServerSecretIsConfigurableAsync(CancellationToken cancellationToken)
        {
            string scratch = DurableFileHandleCases.CreateScratchDirectory();
            try
            {
                // Short host paths, so every handle is an inline handle that needs no provider state.
                string export = @"C:\e";
                NfsFileHandleTarget target = new NfsFileHandleTarget("/", @"C:\e\a");

                // Without a configured secret every server instance has its own random one.
                OpenNfsServer first = new OpenNfsServerBuilder().UseFileSystem(CreateFileSystem()).AddExport("/", export).Build();
                OpenNfsServer second = new OpenNfsServerBuilder().UseFileSystem(CreateFileSystem()).AddExport("/", export).Build();
                Expect(first.Settings.FileHandleSecret.Length == IntrinsicHandleProvider.GeneratedSecretLengthBytes, "The default secret must be " + IntrinsicHandleProvider.GeneratedSecretLengthBytes + " bytes.");
                Expect(!first.Settings.FileHandleSecret.Span.SequenceEqual(second.Settings.FileHandleSecret.Span), "Two servers without a configured secret must not share one.");
                NfsFileHandle firstHandle = await first.CreateFileHandleAsync(target, cancellationToken).ConfigureAwait(false);
                Expect(!(await second.ResolveFileHandleAsync(firstHandle, cancellationToken).ConfigureAwait(false)).Found, "A handle from a server with another random secret must not resolve (handles go stale across restarts).");

                // A secret file is created once and loaded after: restarted servers and cluster nodes share it.
                string secretFile = Path.Combine(scratch, "state", "filehandle.key");
                OpenNfsServer before = new OpenNfsServerBuilder().UseFileSystem(CreateFileSystem()).UseFileHandleSecretFile(secretFile).AddExport("/", export).Build();
                Expect(File.Exists(secretFile) && new FileInfo(secretFile).Length == IntrinsicHandleProvider.GeneratedSecretLengthBytes, "UseFileHandleSecretFile must create a " + IntrinsicHandleProvider.GeneratedSecretLengthBytes + "-byte secret file.");
                if (!OperatingSystem.IsWindows())
                {
                    UnixFileMode mode = File.GetUnixFileMode(secretFile);
                    Expect(mode == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "The secret file must be readable and writable by its owner only, got " + mode + ".");
                }

                OpenNfsServer after = new OpenNfsServerBuilder().UseFileSystem(CreateFileSystem()).UseFileHandleSecretFile(secretFile).AddExport("/", export).Build();
                Expect(before.Settings.FileHandleSecret.Span.SequenceEqual(after.Settings.FileHandleSecret.Span), "Loading the secret file again must give the same secret.");
                NfsFileHandle kept = await before.CreateFileHandleAsync(target, cancellationToken).ConfigureAwait(false);
                Expect((await after.ResolveFileHandleAsync(kept, cancellationToken).ConfigureAwait(false)).Found, "A handle must survive a restart that keeps the secret file.");

                byte[] shared = Encoding.ASCII.GetBytes("cluster-shared-filehandle-secret");
                OpenNfsServer nodeA = new OpenNfsServerBuilder().UseFileSystem(CreateFileSystem()).UseFileHandleSecret(shared).AddExport("/", export).Build();
                OpenNfsServer nodeB = new OpenNfsServer(new OpenNfsServerSettings(CreateFileSystem(), exportProvider: new HardeningConfineExportProvider(new OpenNfsExportDefinition("/", export))) { FileHandleSecret = shared });
                NfsFileHandle fromA = await nodeA.CreateFileHandleAsync(target, cancellationToken).ConfigureAwait(false);
                Expect((await nodeB.ResolveFileHandleAsync(fromA, cancellationToken).ConfigureAwait(false)).Found, "Cluster nodes with the same secret must resolve each other's handles.");

                // Length validation and misuse.
                ExpectThrows<ArgumentException>(() => new OpenNfsServerBuilder().UseFileHandleSecret(new byte[IntrinsicHandleProvider.MinimumSecretLengthBytes - 1]), "a secret shorter than the minimum");
                ExpectThrows<ArgumentException>(() => new OpenNfsServerBuilder().UseFileHandleSecret(new byte[IntrinsicHandleProvider.MaximumSecretLengthBytes + 1]), "a secret longer than the maximum");
                ExpectThrows<ArgumentException>(() => new IntrinsicHandleProvider(new byte[8]), "an IntrinsicHandleProvider secret shorter than the minimum");
                ExpectThrows<ArgumentNullException>(() => new IntrinsicHandleProvider((byte[])null!), "a null IntrinsicHandleProvider secret");
                ExpectThrows<ArgumentException>(() => new OpenNfsServerSettings(new OpenNFS.Server.FileSystems.LocalNfsFileSystem()) { FileHandleSecret = new byte[4] }, "a settings secret shorter than the minimum");
                ExpectThrows<InvalidOperationException>(
                    () => new OpenNfsServerBuilder().UseFileSystem(CreateFileSystem()).UseFileHandleProvider(new IntrinsicHandleProvider()).UseFileHandleSecret(shared).Build(),
                    "a secret combined with a configured provider");
                string badFile = Path.Combine(scratch, "bad.key");
                File.WriteAllBytes(badFile, new byte[3]);
                ExpectThrows<InvalidDataException>(() => IntrinsicHandleProvider.LoadOrCreateSecretFile(badFile), "a secret file of 3 bytes");
                OpenNfsServer custom = new OpenNfsServerBuilder().UseFileSystem(CreateFileSystem()).UseFileHandleProvider(new IntrinsicHandleProvider()).Build();
                Expect(custom.Settings.FileHandleSecret.IsEmpty, "FileHandleSecret must be empty when a provider was configured.");
            }
            finally
            {
                DurableFileHandleCases.DeleteScratchDirectory(scratch);
            }
        }

        internal static async Task DurableHandlesAreAuthenticatedAsync(CancellationToken cancellationToken)
        {
            string scratch = DurableFileHandleCases.CreateScratchDirectory();
            try
            {
                string state = Path.Combine(scratch, "state");
                NfsFileHandleTarget target = new NfsFileHandleTarget("/", "/srv/export/a.txt");
                byte[] handle;
                using (DurableFileHandleProvider provider = new DurableFileHandleProvider(state))
                {
                    handle = (await CreateAsync(provider, target, cancellationToken).ConfigureAwait(false)).ToArray();
                    Expect(handle.Length == DurableFileHandleProvider.HandleLengthBytes && handle.Length <= 64, "A durable handle must be " + DurableFileHandleProvider.HandleLengthBytes + " bytes.");
                    Expect(File.Exists(Path.Combine(state, DurableFileHandleProvider.SecretFileName)), "The durable provider must keep its secret in the state directory.");
                    for (int index = 0; index < handle.Length; index++)
                    {
                        byte[] altered = (byte[])handle.Clone();
                        altered[index] ^= 0x01;
                        Expect(!(await ResolveAsync(provider, altered, cancellationToken).ConfigureAwait(false)).Found, "A durable handle with byte " + index + " altered (for example the next handle id) must not resolve.");
                    }
                }

                using (DurableFileHandleProvider reopened = new DurableFileHandleProvider(state))
                {
                    Expect((await ResolveAsync(reopened, handle, cancellationToken).ConfigureAwait(false)).Found, "A durable handle must resolve after the provider reopens its state directory.");
                }

                // Intrinsic handles keep resolving through the provider given to the overload, under that provider's secret.
                byte[] secret = IntrinsicHandleProvider.CreateSecret();
                byte[] intrinsic = (await CreateAsync(new IntrinsicHandleProvider(secret), target, cancellationToken).ConfigureAwait(false)).ToArray();
                using (DurableFileHandleProvider switched = new DurableFileHandleProvider(Path.Combine(scratch, "switched"), new IntrinsicHandleProvider(secret)))
                {
                    Expect((await ResolveAsync(switched, intrinsic, cancellationToken).ConfigureAwait(false)).Found, "An intrinsic handle must resolve through DurableFileHandleProvider given an intrinsic provider with its secret.");
                }

                using (DurableFileHandleProvider fresh = new DurableFileHandleProvider(Path.Combine(scratch, "fresh")))
                {
                    Expect(!(await ResolveAsync(fresh, intrinsic, cancellationToken).ConfigureAwait(false)).Found, "An intrinsic handle made under another secret must not resolve.");
                }
            }
            finally
            {
                DurableFileHandleCases.DeleteScratchDirectory(scratch);
            }
        }

        private static DictionaryNfsFileSystem CreateFileSystem()
        {
            return new DictionaryNfsFileSystem(
                new System.Collections.Generic.Dictionary<string, OpenNFS.Server.NfsPathKind>(StringComparer.OrdinalIgnoreCase)
                {
                    [@"C:\e"] = OpenNFS.Server.NfsPathKind.Directory,
                    [@"C:\e\a"] = OpenNFS.Server.NfsPathKind.File,
                });
        }

        private static async Task<NfsFileHandle> CreateAsync(OpenNFS.Server.Abstractions.IFileHandleProvider provider, NfsFileHandleTarget target, CancellationToken cancellationToken)
        {
            NfsCreateFileHandleResponse response = await provider.CreateAsync(new NfsCreateFileHandleRequest(target, cancellationToken)).ConfigureAwait(false);
            return response.FileHandle;
        }

        private static async Task<NfsFileHandleResolution> ResolveAsync(OpenNFS.Server.Abstractions.IFileHandleProvider provider, byte[] handle, CancellationToken cancellationToken)
        {
            NfsResolveFileHandleResponse response = await provider.ResolveAsync(new NfsResolveFileHandleRequest(new NfsFileHandle(handle), cancellationToken)).ConfigureAwait(false);
            return response.Resolution;
        }

        private static void ExpectThrows<TException>(Action action, string what)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }

            throw new InvalidOperationException("Expected " + typeof(TException).Name + " for " + what + ".");
        }

        private static void Expect(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }
    }
}
