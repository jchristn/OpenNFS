namespace Test.Shared
{
    using System;
    using System.IO;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.FileSystems;
    using OpenNFS.Server.State;

    /// <summary>
    /// An export with a file a client opens and a second file that replaces it by RENAME, served by a private
    /// <see cref="LocalNfsFileSystem"/> (so its retained-file count belongs to the case) and a persistent handle provider.
    /// </summary>
    internal sealed class RetainedOpenFileFixture : IDisposable
    {
        internal const string OpenFileName = "held-open.txt";
        internal const string ReplacementFileName = "replacement.txt";
        internal const string RenamedFileName = "held-open-renamed.txt";
        internal const string OriginalContent = "original-content";
        internal const string ReplacementContent = "replacement-content";
        internal const string OverwrittenPrefix = "ORIGINAL";

        private readonly RetainedOpenFileProviderKind _Kind;
        private DurableFileHandleProvider? _Durable;

        internal RetainedOpenFileFixture(RetainedOpenFileProviderKind kind)
        {
            _Kind = kind;
            Root = DurableFileHandleCases.CreateScratchDirectory();
            ExportDirectory = Path.Combine(Root, "export");
            Directory.CreateDirectory(ExportDirectory);
            File.WriteAllText(OpenFilePath, OriginalContent);
            File.WriteAllText(Path.Combine(ExportDirectory, ReplacementFileName), ReplacementContent);
            FileSystem = new LocalNfsFileSystem();
        }

        internal string Root { get; }

        internal string ExportDirectory { get; }

        internal string OpenFilePath => Path.Combine(ExportDirectory, OpenFileName);

        internal LocalNfsFileSystem FileSystem { get; }

        internal IFileHandleProvider? Provider { get; private set; }

        internal OpenNfsServer CreateServer(string listenerAddress, NfsStateSettings? stateSettings = null)
        {
            if (Provider is null)
            {
                Provider = _Kind == RetainedOpenFileProviderKind.Durable
                    ? _Durable = new DurableFileHandleProvider(Path.Combine(Root, "state"))
                    : new PersistentMappingHandleProvider(Path.Combine(Root, "handles.json"));
            }

            OpenNfsServerBuilder builder = new OpenNfsServerBuilder()
                .UseFileSystem(FileSystem)
                .UseAttributeMutation(FileSystem)
                .UseFileHandleProvider(Provider)
                .WithListenerAddress(listenerAddress)
                .AddExport("/", ExportDirectory);
            if (stateSettings is not null)
            {
                builder.UseStateSettings(stateSettings);
            }

            return builder.Build();
        }

        public void Dispose()
        {
            _Durable?.Dispose();
            _Durable = null;
            DurableFileHandleCases.DeleteScratchDirectory(Root);
        }
    }
}
