namespace Test.Shared
{
    using System;
    using System.IO;
    using System.Text;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;

    /// <summary>
    /// A temporary export with a deep directory tree and a state directory, for the restart cases: each call to
    /// <see cref="CreateServer"/> stands for one server process, with a fresh <see cref="DurableFileHandleProvider"/>
    /// over the same state directory.
    /// </summary>
    internal sealed class DurableFileHandleFixture : IDisposable
    {
        internal const string FirstDirectory = "first-level-directory-with-a-long-enough-name";
        internal const string SecondDirectory = "second-level-directory-with-a-long-enough-name";
        internal const string FileName = "a-file-with-a-long-enough-name.txt";
        internal const string RenamedFileName = "the-same-file-after-a-rename.txt";
        internal const string FileContent = "durable";

        private DurableFileHandleProvider? _Provider;

        internal DurableFileHandleFixture()
        {
            Root = DurableFileHandleCases.CreateScratchDirectory();
            ExportDirectory = Path.Combine(Root, "export");
            StateDirectory = Path.Combine(Root, "state");
            DeepDirectory = Path.Combine(ExportDirectory, FirstDirectory, SecondDirectory);
            Directory.CreateDirectory(DeepDirectory);
            File.WriteAllText(Path.Combine(DeepDirectory, FileName), FileContent);
            if (Encoding.UTF8.GetByteCount(Path.Combine(DeepDirectory, FileName)) <= IntrinsicHandleProvider.InlineHandleLimitBytes)
            {
                throw new InvalidOperationException("The deep path must be longer than an inline handle; the temporary directory is too short.");
            }
        }

        internal string Root { get; }

        internal string ExportDirectory { get; }

        internal string StateDirectory { get; }

        internal string DeepDirectory { get; }

        internal OpenNfsServer CreateServer(string listenerAddress)
        {
            _Provider?.Dispose();
            _Provider = new DurableFileHandleProvider(StateDirectory);
            return new OpenNfsServerBuilder()
                .UseLocalFileSystem()
                .UseFileHandleProvider(_Provider)
                .WithListenerAddress(listenerAddress)
                .AddExport("/", ExportDirectory)
                .Build();
        }

        internal void StopServer()
        {
            _Provider?.Dispose();
            _Provider = null;
        }

        public void Dispose()
        {
            StopServer();
            DurableFileHandleCases.DeleteScratchDirectory(Root);
        }
    }
}
