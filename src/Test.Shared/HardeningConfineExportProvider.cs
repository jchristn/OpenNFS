namespace Test.Shared
{
    using System;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.Abstractions;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;

    /// <summary>
    /// A host export provider with a fixed export list, for settings built without the builder.
    /// </summary>
    internal sealed class HardeningConfineExportProvider : INfsExportProvider
    {
        private readonly OpenNfsExportDefinition[] _Exports;

        internal HardeningConfineExportProvider(params OpenNfsExportDefinition[] exports)
        {
            ArgumentNullException.ThrowIfNull(exports);
            _Exports = exports;
        }

        public Task<NfsGetExportsResponse> GetExportsAsync(NfsGetExportsRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            return Task.FromResult(new NfsGetExportsResponse(_Exports));
        }
    }
}
