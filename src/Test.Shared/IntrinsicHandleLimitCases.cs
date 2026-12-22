namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using Test.Shared.Infrastructure;
    using Touchstone.Core;

    /// <summary>
    /// Cases for the size limits on intrinsic filehandles: at most 64 bytes on NFSv3 (RFC 1813 section 2.5,
    /// <c>NFS3_FHSIZE</c>) and 128 bytes on NFSv4 (RFC 7530 section 4.2.1, <c>NFS4_FHSIZE</c>).
    /// </summary>
    internal static class IntrinsicHandleLimitCases
    {
        private const int Nfs3HandleLimitBytes = 64;

        internal static IReadOnlyList<TestCaseDescriptor> CreateCases()
        {
            return new List<TestCaseDescriptor>
            {
                Create("ShortTargetIsInlineAndSurvivesNewProvider", "A target that fits in 64 bytes is the handle and resolves in a new provider instance with the same secret", ShortTargetIsInlineAsync),
                Create("LongTargetGetsDigestHandleWithinNfs3Limit", "A deep path gets a 38-byte digest handle that resolves to the same target", LongTargetGetsDigestHandleAsync),
                Create("DigestHandleUnknownToNewProviderIsNotFound", "A digest handle from another provider instance is not found, so the server answers it as stale", DigestHandleUnknownToNewProviderAsync),
                Create("MaximumBelowDigestLengthRefusesLongTarget", "A maximum below the digest length refuses a target that does not fit inline", MaximumBelowDigestLengthAsync),
                Create("LocalFileSystemDeepExportHandlesFitNfs3", "The default server hands out handles of at most 64 bytes for a deep LocalNfsFileSystem export", LocalFileSystemDeepExportAsync),
            };
        }

        private static TestCaseDescriptor Create(string caseId, string displayName, Func<CancellationToken, Task> executeAsync)
        {
            return new TestCaseDescriptor(
                suiteId: LocalFileSystemSuites.SuiteId,
                caseId: caseId,
                displayName: displayName,
                tags: new List<string> { TestCategories.Unit, TestCategories.Automated },
                executeAsync: executeAsync);
        }

        private static async Task ShortTargetIsInlineAsync(CancellationToken cancellationToken)
        {
            NfsFileHandleTarget target = new NfsFileHandleTarget("/e", "/srv/e/a.txt");
            byte[] secret = IntrinsicHandleProvider.CreateSecret();
            NfsFileHandle handle = await CreateAsync(new IntrinsicHandleProvider(secret), target, cancellationToken).ConfigureAwait(false);
            if (!Encoding.UTF8.GetString(handle.Bytes.Span).StartsWith("ONFSH1", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Expected a short target to be encoded inline.");
            }

            NfsFileHandleResolution resolution = await ResolveAsync(new IntrinsicHandleProvider(secret), handle, cancellationToken).ConfigureAwait(false);
            ExpectTarget(resolution, target);
        }

        private static async Task LongTargetGetsDigestHandleAsync(CancellationToken cancellationToken)
        {
            IntrinsicHandleProvider provider = new IntrinsicHandleProvider();
            NfsFileHandleTarget target = new NfsFileHandleTarget("/exports/alpha", "/srv/" + new string('d', 200) + "/file-with-a-long-name.txt", new NfsFileHandleIdentity("inode", "42"));
            NfsFileHandle handle = await CreateAsync(provider, target, cancellationToken).ConfigureAwait(false);
            if (handle.Bytes.Length != IntrinsicHandleProvider.DigestHandleLengthBytes || handle.Bytes.Length > Nfs3HandleLimitBytes)
            {
                throw new InvalidOperationException("Expected a " + IntrinsicHandleProvider.DigestHandleLengthBytes + "-byte digest handle, got " + handle.Bytes.Length + " bytes.");
            }

            NfsFileHandle again = await CreateAsync(provider, target, cancellationToken).ConfigureAwait(false);
            if (!handle.Bytes.Span.SequenceEqual(again.Bytes.Span))
            {
                throw new InvalidOperationException("Expected the digest handle to be deterministic for the same target.");
            }

            NfsFileHandleTarget other = new NfsFileHandleTarget("/exports/alpha", "/srv/" + new string('d', 200) + "/another-file.txt");
            NfsFileHandle otherHandle = await CreateAsync(provider, other, cancellationToken).ConfigureAwait(false);
            if (handle.Bytes.Span.SequenceEqual(otherHandle.Bytes.Span))
            {
                throw new InvalidOperationException("Expected different targets to get different digest handles.");
            }

            ExpectTarget(await ResolveAsync(provider, handle, cancellationToken).ConfigureAwait(false), target);
            ExpectTarget(await ResolveAsync(provider, otherHandle, cancellationToken).ConfigureAwait(false), other);
        }

        private static async Task DigestHandleUnknownToNewProviderAsync(CancellationToken cancellationToken)
        {
            NfsFileHandleTarget target = new NfsFileHandleTarget("/exports/alpha", "/srv/" + new string('x', 120));
            NfsFileHandle handle = await CreateAsync(new IntrinsicHandleProvider(), target, cancellationToken).ConfigureAwait(false);
            NfsFileHandleResolution resolution = await ResolveAsync(new IntrinsicHandleProvider(), handle, cancellationToken).ConfigureAwait(false);
            if (resolution.Found)
            {
                throw new InvalidOperationException("Expected a digest handle from another provider instance to be not found.");
            }
        }

        private static async Task MaximumBelowDigestLengthAsync(CancellationToken cancellationToken)
        {
            IntrinsicHandleProvider provider = new IntrinsicHandleProvider(32);
            NfsFileHandleTarget shortTarget = new NfsFileHandleTarget("/e", "/a");
            NfsFileHandle handle = await CreateAsync(provider, shortTarget, cancellationToken).ConfigureAwait(false);
            if (handle.Bytes.Length > 32)
            {
                throw new InvalidOperationException("Expected the inline handle to respect the configured maximum.");
            }

            try
            {
                await CreateAsync(provider, new NfsFileHandleTarget("/exports/alpha", "/srv/a-path-longer-than-thirty-two-bytes"), cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                return;
            }

            throw new InvalidOperationException("Expected a target longer than a 32-byte maximum to be refused.");
        }

        private static async Task LocalFileSystemDeepExportAsync(CancellationToken cancellationToken)
        {
            string exportRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OpenNFS.Tests", "onfs-state-" + Guid.NewGuid().ToString("N"), "export");
            OpenNfsServer server = new OpenNfsServerBuilder().UseLocalFileSystem().AddExport("/", exportRoot).Build();
            NfsFileHandleTarget target = new NfsFileHandleTarget("/", System.IO.Path.Combine(exportRoot, "first-level-directory", "second-level-directory", "file.txt"));
            NfsFileHandle handle = await server.CreateFileHandleAsync(target, cancellationToken).ConfigureAwait(false);
            if (handle.Bytes.Length > Nfs3HandleLimitBytes)
            {
                throw new InvalidOperationException("Expected the default handle to fit NFS3_FHSIZE, got " + handle.Bytes.Length + " bytes.");
            }

            ExpectTarget(await ResolveAsync(server.Settings.FileHandleProvider, handle, cancellationToken).ConfigureAwait(false), target);
        }

        private static async Task<NfsFileHandle> CreateAsync(IFileHandleProvider provider, NfsFileHandleTarget target, CancellationToken cancellationToken)
        {
            NfsCreateFileHandleResponse response = await provider.CreateAsync(new NfsCreateFileHandleRequest(target, cancellationToken)).ConfigureAwait(false);
            return response.FileHandle;
        }

        private static async Task<NfsFileHandleResolution> ResolveAsync(IFileHandleProvider provider, NfsFileHandle handle, CancellationToken cancellationToken)
        {
            NfsResolveFileHandleResponse response = await provider.ResolveAsync(new NfsResolveFileHandleRequest(handle, cancellationToken)).ConfigureAwait(false);
            return response.Resolution;
        }

        private static void ExpectTarget(NfsFileHandleResolution resolution, NfsFileHandleTarget expected)
        {
            if (!resolution.Found
                || resolution.Target is null
                || !string.Equals(resolution.Target.ExportPath, expected.ExportPath, StringComparison.Ordinal)
                || !string.Equals(resolution.Target.SourcePath, expected.SourcePath, StringComparison.Ordinal)
                || !string.Equals(resolution.Target.StableIdentity?.Scheme, expected.StableIdentity?.Scheme, StringComparison.Ordinal)
                || !string.Equals(resolution.Target.StableIdentity?.Value, expected.StableIdentity?.Value, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Expected the handle to resolve to " + expected.ExportPath + " " + expected.SourcePath + ".");
            }
        }
    }
}
