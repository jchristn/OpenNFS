namespace Test.Shared
{
    using System;
    using OpenNFS.Protocol.V3.Server.Procedures;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// An NFSv3 dispatcher over a recording file system with a directory of many entries and two files.
    /// </summary>
    internal sealed class HardeningIoV3Fixture
    {
        internal HardeningIoV3Fixture(
            IoSizeRecordingNfsFileSystem fileSystem,
            Nfs3ProcedureDispatcher dispatcher,
            NfsFileHandle directory,
            NfsFileHandle bigFile,
            NfsFileHandle writeFile)
        {
            ArgumentNullException.ThrowIfNull(fileSystem);
            ArgumentNullException.ThrowIfNull(dispatcher);
            ArgumentNullException.ThrowIfNull(directory);
            ArgumentNullException.ThrowIfNull(bigFile);
            ArgumentNullException.ThrowIfNull(writeFile);
            FileSystem = fileSystem;
            Dispatcher = dispatcher;
            Directory = directory;
            BigFile = bigFile;
            WriteFile = writeFile;
        }

        internal IoSizeRecordingNfsFileSystem FileSystem { get; }

        internal Nfs3ProcedureDispatcher Dispatcher { get; }

        internal NfsFileHandle Directory { get; }

        internal NfsFileHandle BigFile { get; }

        internal NfsFileHandle WriteFile { get; }
    }
}
