namespace Test.Shared.Infrastructure
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;

    /// <summary>
    /// An OpenNfsServerApplication serving NFSv4.1 and NFSv4.2 over a scratch directory exported at "/", either on separate
    /// listeners or on the single NFS port, with local sparse-file and copy/clone capabilities so every NFSv4.2 operation
    /// reaches real bytes. Disposal stops the application and removes the directory.
    /// </summary>
    internal sealed class HardeningV42Server : IAsyncDisposable
    {
        private readonly OpenNfsServerApplication _Application;

        private readonly string _ScratchDirectory;

        private HardeningV42Server(OpenNfsServerApplication application, string scratchDirectory, string rootDirectory, HardeningV42LocalCopyClone? copyClone)
        {
            _Application = application;
            _ScratchDirectory = scratchDirectory;
            RootDirectory = rootDirectory;
            CopyClone = copyClone;
        }

        internal string RootDirectory { get; }

        internal HardeningV42LocalCopyClone? CopyClone { get; }

        /// <summary>Gets the port that serves minor version 2.</summary>
        internal int Nfs42Port => _Application.Nfs42Port;

        /// <summary>Gets the port that serves minor version 1 (the same as <see cref="Nfs42Port"/> on the single port).</summary>
        internal int Nfs41Port => _Application.Nfs41Port;

        internal static Task<HardeningV42Server> StartAsync(HardeningV42Target target, bool enable41, bool withCapabilities, CancellationToken cancellationToken)
        {
            return StartAsync(target, enable41, withCapabilities, 0, false, cancellationToken);
        }

        internal static async Task<HardeningV42Server> StartAsync(HardeningV42Target target, bool enable41, bool withCapabilities, int nfs42Port, bool persistentHandles, CancellationToken cancellationToken)
        {
            string scratchDirectory = Path.Combine(Path.GetTempPath(), "OpenNFS.HardeningV42", Guid.NewGuid().ToString("N"));
            string rootDirectory = Path.Combine(scratchDirectory, "export");
            Directory.CreateDirectory(rootDirectory);
            HardeningV42LocalCopyClone? copyClone = withCapabilities ? new HardeningV42LocalCopyClone() : null;
            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .WithServerName("opennfs-hardening-v42")
                .UseLocalFileSystem()
                .AddExport("/", rootDirectory);
            if (persistentHandles)
            {
                // Handles that survive RENAME, as in the NFSv4.1 pynfs case (NfsV41DockerInteropCases).
                builder.UseFileHandleProvider(new PersistentMappingHandleProvider(Path.Combine(scratchDirectory, "handles.json")));
            }

            if (copyClone is not null)
            {
                builder.UseCopyClone(copyClone).UseSparseFiles(new HardeningV42LocalSparse());
            }

            OpenNfsServerApplicationOptions options = new OpenNfsServerApplicationOptions
            {
                EnableNfsV3 = false,
                EnableNfs40 = false,
                EnableNfs41 = enable41,
                EnableNfs42 = true,
                ListenerAddress = DockerHostListener.Address,
                Nfs41Port = 0,
                Nfs42Port = target == HardeningV42Target.SinglePort ? 0 : nfs42Port,
                UseSingleNfsPort = target == HardeningV42Target.SinglePort,
                SingleNfsPort = target == HardeningV42Target.SinglePort ? nfs42Port : 0,
            };
            OpenNfsServerApplication application = builder.BuildApplication(options);
            try
            {
                await application.StartAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await application.DisposeAsync().ConfigureAwait(false);
                DeleteDirectory(scratchDirectory);
                throw;
            }

            return new HardeningV42Server(application, scratchDirectory, rootDirectory, copyClone);
        }

        internal string HostPath(string name)
        {
            return Path.Combine(RootDirectory, name);
        }

        public async ValueTask DisposeAsync()
        {
            await _Application.DisposeAsync().ConfigureAwait(false);
            DeleteDirectory(_ScratchDirectory);
        }

        private static void DeleteDirectory(string directory)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
