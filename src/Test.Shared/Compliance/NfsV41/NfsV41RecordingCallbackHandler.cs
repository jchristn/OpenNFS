namespace Test.Shared.Compliance
{
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Client.Sessions;
    using OpenNFS.Protocol.V41.Generated;

    /// <summary>
    /// A callback handler that implements CB_GETATTR, CB_RECALL and CB_RECALL_ANY, records the arguments it received
    /// and counts recalls. Not thread safe; the compliance cases call it from one connection at a time.
    /// </summary>
    internal sealed class NfsV41RecordingCallbackHandler : OpenNfsV41CallbackHandler
    {
        /// <summary>Gets or sets the status CB_RECALL returns.</summary>
        internal nfsstat4 RecallStatus { get; set; } = nfsstat4.NFS4_OK;

        /// <summary>Gets the number of CB_RECALL calls.</summary>
        internal int Recalls { get; private set; }

        /// <summary>Gets the truncate flag of the last CB_RECALL.</summary>
        internal bool LastRecallTruncate { get; private set; }

        /// <summary>Gets the filehandle of the last CB_GETATTR.</summary>
        internal byte[]? LastGetAttrHandle { get; private set; }

        /// <summary>Gets craa_objects_to_keep of the last CB_RECALL_ANY.</summary>
        internal uint LastObjectsToKeep { get; private set; }

        /// <inheritdoc />
        public override ValueTask<CB_RECALL4res> OnRecallAsync(CB_RECALL4args arguments, CancellationToken cancellationToken)
        {
            Recalls++;
            LastRecallTruncate = arguments.truncate;
            return ValueTask.FromResult(new CB_RECALL4res { status = RecallStatus });
        }

        /// <inheritdoc />
        public override ValueTask<CB_GETATTR4res> OnGetAttributesAsync(CB_GETATTR4args arguments, CancellationToken cancellationToken)
        {
            LastGetAttrHandle = arguments.fh?.Value;
            byte[] size = new byte[8];
            size[7] = 42;
            return ValueTask.FromResult(new CB_GETATTR4res
            {
                status = nfsstat4.NFS4_OK,
                resok4 = new CB_GETATTR4resok
                {
                    obj_attributes = new fattr4 { attrmask = new bitmap4 { Value = new uint[] { 1U << 4 } }, attr_vals = new attrlist4 { Value = size } },
                },
            });
        }

        /// <inheritdoc />
        public override ValueTask<CB_RECALL_ANY4res> OnRecallAnyAsync(CB_RECALL_ANY4args arguments, CancellationToken cancellationToken)
        {
            LastObjectsToKeep = arguments.craa_objects_to_keep;
            return ValueTask.FromResult(new CB_RECALL_ANY4res { crar_status = nfsstat4.NFS4_OK });
        }
    }
}
