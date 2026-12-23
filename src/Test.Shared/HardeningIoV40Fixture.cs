namespace Test.Shared
{
    using System;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Server;
    using Test.Shared.Infrastructure;

    /// <summary>
    /// An NFSv4.0 COMPOUND service over a recording file system with a large directory and two files.
    /// </summary>
    internal sealed class HardeningIoV40Fixture
    {
        internal HardeningIoV40Fixture(
            IoSizeRecordingNfsFileSystem fileSystem,
            Nfs40CompoundService service,
            NfsFileHandle docs,
            NfsFileHandle notes,
            NfsFileHandle bigFile,
            NfsFileHandle list)
        {
            ArgumentNullException.ThrowIfNull(fileSystem);
            ArgumentNullException.ThrowIfNull(service);
            ArgumentNullException.ThrowIfNull(docs);
            ArgumentNullException.ThrowIfNull(notes);
            ArgumentNullException.ThrowIfNull(bigFile);
            ArgumentNullException.ThrowIfNull(list);
            FileSystem = fileSystem;
            Service = service;
            Docs = docs;
            Notes = notes;
            BigFile = bigFile;
            List = list;
        }

        internal IoSizeRecordingNfsFileSystem FileSystem { get; }

        internal Nfs40CompoundService Service { get; }

        internal NfsFileHandle Docs { get; }

        internal NfsFileHandle Notes { get; }

        internal NfsFileHandle BigFile { get; }

        internal NfsFileHandle List { get; }
    }
}
