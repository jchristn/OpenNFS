namespace Test.Shared
{
    using OpenNFS.Protocol.V3.Nlm;
    using OpenNFS.Protocol.V40.Compound;
    using OpenNFS.Server;
    using OpenNFS.Server.State;

    /// <summary>
    /// One in-process OpenNFS server instance of a test cluster.
    /// </summary>
    internal sealed class ClusterStateNode
    {
        internal ClusterStateNode(
            OpenNfsServer server,
            NfsStateSettings stateSettings,
            Nfs40CompoundService service,
            NlmV4Service nlmService,
            NfsFileHandle docsHandle,
            NfsFileHandle notesHandle)
        {
            Server = server;
            StateSettings = stateSettings;
            Service = service;
            NlmService = nlmService;
            DocsHandle = docsHandle;
            NotesHandle = notesHandle;
        }

        internal OpenNfsServer Server { get; }

        internal NfsStateSettings StateSettings { get; }

        internal Nfs40CompoundService Service { get; }

        internal NlmV4Service NlmService { get; }

        internal NfsFileHandle DocsHandle { get; }

        internal NfsFileHandle NotesHandle { get; }

        internal string InstanceId => StateSettings.InstanceId;
    }
}
