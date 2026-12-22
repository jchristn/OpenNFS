namespace Test.Shared
{
    using System;
    using System.Text;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// A host filehandle provider that trusts the client completely: the handle is the export path and source path in
    /// UTF-8, and any such bytes resolve. The server's export confinement must still refuse targets outside the exports.
    /// </summary>
    internal sealed class HardeningConfineEchoProvider : IFileHandleProvider
    {
        public Task<NfsCreateFileHandleResponse> CreateAsync(NfsCreateFileHandleRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            byte[] bytes = Encoding.UTF8.GetBytes(request.Target.ExportPath + "\n" + request.Target.SourcePath);
            return Task.FromResult(new NfsCreateFileHandleResponse(new NfsFileHandle(bytes)));
        }

        public Task<NfsResolveFileHandleResponse> ResolveAsync(NfsResolveFileHandleRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            string[] parts = Encoding.UTF8.GetString(request.FileHandle.Bytes.Span).Split('\n');
            if (parts.Length != 2 || !parts[0].StartsWith("/", StringComparison.Ordinal) || parts[1].Length == 0)
            {
                return Task.FromResult(new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: false)));
            }

            return Task.FromResult(new NfsResolveFileHandleResponse(new NfsFileHandleResolution(found: true, target: new NfsFileHandleTarget(parts[0], parts[1]))));
        }
    }
}
