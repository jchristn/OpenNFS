namespace Test.Shared.Infrastructure
{
    using System;
    using System.IO;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;

    /// <summary>
    /// An export with one file, served by a <see cref="PausingLocalFileSystem"/> and a durable filehandle provider, for
    /// the compliance cases that interleave an OPEN and a REMOVE of the same file on two connections. Dispose to delete
    /// the scratch directory.
    /// </summary>
    internal sealed class RemovedOpenFileRaceFixture : IDisposable
    {
        internal const string FileName = "raced.txt";
        internal const string Content = "raced-file-content";

        private readonly DurableFileHandleProvider _Provider;

        internal RemovedOpenFileRaceFixture()
        {
            Root = DurableFileHandleCases.CreateScratchDirectory();
            ExportDirectory = Path.Combine(Root, "export");
            Directory.CreateDirectory(ExportDirectory);
            File.WriteAllText(FilePath, Content);
            FileSystem = new PausingLocalFileSystem();
            _Provider = new DurableFileHandleProvider(Path.Combine(Root, "state"));
        }

        internal string Root { get; }

        internal string ExportDirectory { get; }

        internal string FilePath => Path.Combine(ExportDirectory, FileName);

        internal PausingLocalFileSystem FileSystem { get; }

        internal OpenNfsServer CreateServer()
        {
            return new OpenNfsServerBuilder()
                .UseFileSystem(FileSystem)
                .UseAttributeMutation(FileSystem)
                .UseFileHandleProvider(_Provider)
                .WithListenerAddress("127.0.0.1")
                .AddExport("/", ExportDirectory)
                .Build();
        }

        public void Dispose()
        {
            _Provider.Dispose();
            DurableFileHandleCases.DeleteScratchDirectory(Root);
        }
    }
}
