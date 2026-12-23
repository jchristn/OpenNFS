namespace Test.Shared.Compliance
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// One NFSv4.2 compliance scenario: a <see cref="Nfs42ComplianceServer"/> whose export holds <c>file</c> (content
    /// <c>compliance</c>), <c>target</c> (content <c>0123456789</c>), the directory <c>dir</c>, and the expendable files
    /// <c>victim</c> and <c>rename-me</c>; their handles; and an established <see cref="Nfs42ComplianceWireClient"/>.
    /// </summary>
    internal sealed class Nfs42ComplianceFixture : IAsyncDisposable
    {
        /// <summary>Content of <c>file</c>.</summary>
        internal const string FileContent = "compliance";

        /// <summary>Content of <c>target</c>.</summary>
        internal const string TargetContent = "0123456789";

        private Nfs42ComplianceFixture(Nfs42ComplianceServer server, Nfs42ComplianceWireClient client, Nfs42ComplianceProbeContext context, byte[] targetHandle)
        {
            Server = server;
            Client = client;
            Context = context;
            TargetHandle = targetHandle;
        }

        /// <summary>Gets the server.</summary>
        internal Nfs42ComplianceServer Server { get; }

        /// <summary>Gets the established wire client.</summary>
        internal Nfs42ComplianceWireClient Client { get; }

        /// <summary>Gets the handles and client ID.</summary>
        internal Nfs42ComplianceProbeContext Context { get; }

        /// <summary>Gets the handle of <c>target</c>.</summary>
        internal byte[] TargetHandle { get; }

        /// <summary>Gets the host path of <c>file</c>.</summary>
        internal string FilePath => Path.Combine(Server.ExportDirectory, "file");

        /// <summary>Gets the host path of <c>target</c>.</summary>
        internal string TargetPath => Path.Combine(Server.ExportDirectory, "target");

        /// <summary>
        /// Runs a scenario body against a fresh fixture.
        /// </summary>
        /// <param name="withCapabilities">True to give the server INfsSparse and INfsCopyClone.</param>
        /// <param name="body">Scenario body.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task.</returns>
        internal static async Task RunAsync(bool withCapabilities, Func<Nfs42ComplianceFixture, CancellationToken, Task> body, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(body);
            await using Nfs42ComplianceFixture fixture = await StartAsync(withCapabilities, cancellationToken).ConfigureAwait(false);
            await body(fixture, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Starts a fixture.</summary>
        /// <param name="withCapabilities">True to give the server INfsSparse and INfsCopyClone.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The fixture.</returns>
        internal static async Task<Nfs42ComplianceFixture> StartAsync(bool withCapabilities, CancellationToken cancellationToken)
        {
            Nfs42ComplianceServer server = await Nfs42ComplianceServer.StartAsync(withCapabilities, cancellationToken).ConfigureAwait(false);
            Nfs42ComplianceWireClient? client = null;
            try
            {
                server.WriteFile("file", FileContent);
                server.WriteFile("target", TargetContent);
                server.WriteFile("victim", "victim");
                server.WriteFile("rename-me", "rename-me");
                server.CreateDirectory("dir");
                byte[] root = await server.GetHandleAsync(string.Empty, cancellationToken).ConfigureAwait(false);
                byte[] file = await server.GetHandleAsync("file", cancellationToken).ConfigureAwait(false);
                byte[] directory = await server.GetHandleAsync("dir", cancellationToken).ConfigureAwait(false);
                byte[] target = await server.GetHandleAsync("target", cancellationToken).ConfigureAwait(false);
                client = await Nfs42ComplianceWireClient.ConnectAsync(server.Nfs42Port, cancellationToken).ConfigureAwait(false);
                await client.EstablishAsync("onfs-comp-v42-" + Guid.NewGuid().ToString("N"), cancellationToken).ConfigureAwait(false);
                return new Nfs42ComplianceFixture(server, client, new Nfs42ComplianceProbeContext(root, file, directory, client.ClientId), target);
            }
            catch
            {
                if (client is not null)
                {
                    await client.DisposeAsync().ConfigureAwait(false);
                }

                await server.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>Opens another wire client on the NFSv4.2 listener (not established).</summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The client.</returns>
        internal Task<Nfs42ComplianceWireClient> ConnectAsync(CancellationToken cancellationToken)
        {
            return Nfs42ComplianceWireClient.ConnectAsync(Server.Nfs42Port, cancellationToken);
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync().ConfigureAwait(false);
            await Server.DisposeAsync().ConfigureAwait(false);
        }
    }
}
