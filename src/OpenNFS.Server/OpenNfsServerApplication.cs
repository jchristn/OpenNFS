namespace OpenNFS.Server
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.CodeAnalysis;
    using System.IO;
    using System.Reflection;
    using System.Runtime.ExceptionServices;
    using System.Security.Cryptography;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Protocol.V41.Compound;
    using OpenNFS.Protocol.V41.Sessions;
    using OpenNFS.Protocol.V41.State;
    using OpenNFS.Rpc.RpcMessages;
    using OpenNFS.Rpc.Telemetry;
    using OpenNFS.Rpc.Transport;
    using OpenNFS.Server.Internal.SinglePort;
    using OpenNFS.Server.Requests;
    using OpenNFS.Server.Responses;
    using OpenNFS.Telemetry;

    /// <summary>
    /// Public runnable application surface that hides the current version-specific hosting internals.
    /// </summary>
    public sealed class OpenNfsServerApplication : IAsyncDisposable, IOpenNfsServerStateSource
    {
        private const string NfsV3AssemblyName = "OpenNFS.Protocol.V3";
        private const string NfsV3HostTypeName = "OpenNFS.Protocol.V3.Hosting.OpenNfsTcpServerHost";
        private const string Nfs40AssemblyName = "OpenNFS.Protocol.V40";
        private const string Nfs40HostTypeName = "OpenNFS.Protocol.V40.Hosting.OpenNfsTcpNfs40ServerHost";
        private const string Nfs42AssemblyName = "OpenNFS.Protocol.V42";
        private const string Nfs42HostTypeName = "OpenNFS.Server.Internal.V42.OpenNfsTcpNfs42ServerHost";
        private readonly SemaphoreSlim _lifecycleGate = new SemaphoreSlim(1, 1);
        private readonly OpenNfsServerApplicationOptions _options;
        private readonly OpenNfsServer _server;
        private bool _disposed;
        private List<IAsyncDisposable> _hosts = new List<IAsyncDisposable>();

        internal OpenNfsServerApplication(OpenNfsServer server, OpenNfsServerApplicationOptions options)
        {
            ArgumentNullException.ThrowIfNull(server);
            ArgumentNullException.ThrowIfNull(options);

            _options = options.Clone();
            _options.Validate();
            _server = server;
            ListenerAddress = _options.ListenerAddress;
            OpenNfsServerInstrumentation.StateSources.Register(this);
        }

        /// <summary>
        /// Gets the immutable server wrapper associated with this application.
        /// </summary>
        public OpenNfsServer Server => _server;

        /// <summary>
        /// Gets the configured listener bind address.
        /// </summary>
        public string ListenerAddress { get; }

        /// <summary>
        /// Gets a value indicating whether the application is currently running.
        /// </summary>
        public bool IsRunning { get; private set; }

        /// <summary>
        /// Gets the bound MOUNT v3 TCP port.
        /// Returns <c>0</c> when the NFSv3-era surface is disabled or the application has not been started.
        /// </summary>
        public int MountPort { get; private set; }

        /// <summary>
        /// Gets the bound NFSv3 TCP port.
        /// Returns <c>0</c> when the NFSv3-era surface is disabled or the application has not been started.
        /// </summary>
        public int NfsPort { get; private set; }

        /// <summary>
        /// Gets the bound NLM v4 TCP port.
        /// Returns <c>0</c> when the NFSv3-era surface is disabled or the application has not been started.
        /// </summary>
        public int NlmPort { get; private set; }

        /// <summary>
        /// Gets the bound NSM TCP port.
        /// Returns <c>0</c> when the NFSv3-era surface is disabled or the application has not been started.
        /// </summary>
        public int NsmPort { get; private set; }

        /// <summary>
        /// Gets the bound NFSv4.0 TCP port.
        /// Returns <c>0</c> when the NFSv4.0 surface is disabled or the application has not been started.
        /// </summary>
        public int Nfs40Port { get; private set; }

        /// <summary>
        /// Gets the bound NFSv4.1 TCP port.
        /// Returns <c>0</c> when the NFSv4.1 surface is disabled or the application has not been started.
        /// </summary>
        public int Nfs41Port { get; private set; }

        /// <summary>
        /// Gets the bound NFSv4.2 TCP port.
        /// Returns <c>0</c> when the NFSv4.2 surface is disabled or the application has not been started.
        /// </summary>
        public int Nfs42Port { get; private set; }

        /// <summary>
        /// Gets the bound port of the single NFS listener that serves NFSv3 and NFSv4.x together
        /// (<see cref="OpenNfsServerApplicationOptions.UseSingleNfsPort"/>). In that mode <see cref="NfsPort"/>,
        /// <see cref="Nfs40Port"/>, <see cref="Nfs41Port"/>, and <see cref="Nfs42Port"/> report the same port for each enabled
        /// version. Returns <c>0</c> when single-port mode is off or the application has not been started.
        /// </summary>
        public int SingleNfsPort { get; private set; }

        /// <summary>
        /// Resolves and validates the exports exposed by the configured host surface.
        /// This mirrors the immutable server wrapper on the primary managed application path.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The validated export definitions.</returns>
        public Task<IReadOnlyList<OpenNfsExportDefinition>> GetExportsAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            return _server.GetExportsAsync(cancellationToken);
        }

        /// <summary>
        /// Resolves and validates the exports exposed by the configured host surface using an explicit request context.
        /// This mirrors the immutable server wrapper on the primary managed application path.
        /// </summary>
        /// <param name="request">Request context for the export-resolution operation.</param>
        /// <returns>The response context containing the validated export definitions.</returns>
        public Task<NfsGetExportsResponse> GetExportsAsync(NfsGetExportsRequest request)
        {
            ThrowIfDisposed();
            return _server.GetExportsAsync(request);
        }

        /// <summary>
        /// Starts the configured listeners and preserves typed server failures in a non-throwing result envelope.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Non-throwing result envelope.</returns>
        public Task<OpenNfsServerResult> TryStartAsync(CancellationToken cancellationToken = default)
        {
            return OpenNfsServerResultFactory.TryAsync(() => StartAsync(cancellationToken));
        }

        /// <summary>
        /// Starts the configured server application listeners.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        public async Task StartAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ThrowIfDisposed();

                if (IsRunning)
                {
                    throw new OpenNfsServerStateException("The server application is already running.");
                }

                List<IAsyncDisposable> startedHosts = new List<IAsyncDisposable>();

                try
                {
                    Nfs41SessionOperationProcessor? sessionProcessor = null;
                    if (_options.EnableNfs41 || _options.EnableNfs42)
                    {
                        sessionProcessor = CreateSessionProcessor();
                        _server.Settings.SetSessionListenerMinimums(
                            TimeSpan.FromSeconds(_options.Nfs41LeaseTimeSeconds),
                            _options.Nfs41MaximumIoSize);
                    }

                    if (_options.UseSingleNfsPort)
                    {
                        StartSingleNfsPortHosts(sessionProcessor, startedHosts);
                    }
                    else
                    {
                        StartPerVersionHosts(sessionProcessor, startedHosts);
                    }

                    _hosts = startedHosts;
                    IsRunning = true;
                    OpenNfsServerInstrumentation.RecordLifecycleEvent(OpenNfsTelemetryNames.EventStarted);
                }
                catch (OperationCanceledException)
                {
                    await DisposeHostsAsync(startedHosts).ConfigureAwait(false);
                    ResetBoundPorts();
                    OpenNfsServerInstrumentation.RecordLifecycleEvent(OpenNfsTelemetryNames.EventStartFailed);
                    throw;
                }
                catch (Exception exception)
                {
                    await DisposeHostsAsync(startedHosts).ConfigureAwait(false);
                    ResetBoundPorts();
                    OpenNfsServerInstrumentation.RecordLifecycleEvent(OpenNfsTelemetryNames.EventStartFailed);

                    if (exception is OpenNfsServerException)
                    {
                        throw;
                    }

                    throw new OpenNfsServerStateException("Failed to start the managed OpenNFS listeners.", OpenNfsServerErrorCategory.IoError, exception);
                }
            }
            finally
            {
                _lifecycleGate.Release();
            }
        }

        /// <summary>
        /// Stops the configured listeners and preserves typed server failures in a non-throwing result envelope.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Non-throwing result envelope.</returns>
        public Task<OpenNfsServerResult> TryStopAsync(CancellationToken cancellationToken = default)
        {
            return OpenNfsServerResultFactory.TryAsync(() => StopAsync(cancellationToken));
        }

        /// <summary>
        /// Stops the configured server application listeners.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        public async Task StopAsync(CancellationToken cancellationToken = default)
        {
            List<IAsyncDisposable> hosts;

            ThrowIfDisposed();
            await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                ThrowIfDisposed();

                if (!IsRunning)
                {
                    return;
                }

                hosts = _hosts;
                _hosts = new List<IAsyncDisposable>();
                OpenNfsServerInstrumentation.RecordLifecycleEvent(OpenNfsTelemetryNames.EventStopped);
                IsRunning = false;
                ResetBoundPorts();
            }
            finally
            {
                _lifecycleGate.Release();
            }

            await DisposeHostsAsync(hosts).ConfigureAwait(false);
        }

        /// <summary>
        /// Starts the configured listeners, waits for cancellation, and preserves typed server failures in a non-throwing result envelope.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token used to terminate the running application.</param>
        /// <returns>Non-throwing result envelope.</returns>
        public Task<OpenNfsServerResult> TryRunAsync(CancellationToken cancellationToken = default)
        {
            return OpenNfsServerResultFactory.TryAsync(() => RunAsync(cancellationToken));
        }

        /// <summary>
        /// Starts the configured listeners, waits for cancellation, and then stops the application.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token used to terminate the running application.</param>
        public async Task RunAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            await StartAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            finally
            {
                if (!_disposed)
                {
                    await StopAsync().ConfigureAwait(false);
                }
            }
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            List<IAsyncDisposable> hosts;

            await _lifecycleGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                hosts = _hosts;
                _hosts = new List<IAsyncDisposable>();
                if (IsRunning)
                {
                    OpenNfsServerInstrumentation.RecordLifecycleEvent(OpenNfsTelemetryNames.EventStopped);
                }

                IsRunning = false;
                ResetBoundPorts();
            }
            finally
            {
                _lifecycleGate.Release();
            }

            await DisposeHostsAsync(hosts).ConfigureAwait(false);
        }

        void IOpenNfsServerStateSource.ReadState(OpenNfsServerStateCounts counts)
        {
            if (!IsRunning)
            {
                return;
            }

            counts.RunningApplications += 1;
            counts.MaximumConnections += _server.Settings.MaximumConnections;
        }

        private static async Task DisposeHostsAsync(List<IAsyncDisposable> hosts)
        {
            for (int index = hosts.Count - 1; index >= 0; index--)
            {
                await hosts[index].DisposeAsync().ConfigureAwait(false);
            }
        }

        private void StartPerVersionHosts(Nfs41SessionOperationProcessor? sessionProcessor, List<IAsyncDisposable> startedHosts)
        {
            if (_options.EnableNfsV3)
            {
                object nfsV3Host = StartHost(
                    NfsV3AssemblyName,
                    NfsV3HostTypeName,
                    _server,
                    ListenerAddress,
                    _options.MountPort,
                    _options.NfsPort,
                    _options.NlmPort,
                    _options.NsmPort,
                    true);
                startedHosts.Add(RequireAsyncDisposable(nfsV3Host, NfsV3HostTypeName));
                MountPort = ReadRequiredIntProperty(nfsV3Host, nameof(MountPort));
                NfsPort = ReadRequiredIntProperty(nfsV3Host, nameof(NfsPort));
                NlmPort = ReadRequiredIntProperty(nfsV3Host, nameof(NlmPort));
                NsmPort = ReadRequiredIntProperty(nfsV3Host, nameof(NsmPort));
            }

            if (_options.EnableNfs40)
            {
                object nfs40Host = StartHost(
                    Nfs40AssemblyName,
                    Nfs40HostTypeName,
                    _server,
                    ListenerAddress,
                    _options.Nfs40Port);
                startedHosts.Add(RequireAsyncDisposable(nfs40Host, Nfs40HostTypeName));
                Nfs40Port = ReadRequiredIntProperty(nfs40Host, nameof(NfsPort));
            }

            if (_options.EnableNfs41)
            {
                Internal.V41.OpenNfsTcpNfs41ServerHost nfs41Host = Internal.V41.OpenNfsTcpNfs41ServerHost.Start(
                    _server,
                    CreateNfs41Options(sessionProcessor!),
                    ListenerAddress,
                    _options.Nfs41Port,
                    null);
                startedHosts.Add(nfs41Host);
                Nfs41Port = nfs41Host.NfsPort;
            }

            if (_options.EnableNfs42)
            {
                object nfs42Host = StartHost(
                    Nfs42AssemblyName,
                    Nfs42HostTypeName,
                    _server,
                    sessionProcessor!,
                    ListenerAddress,
                    _options.Nfs42Port);
                startedHosts.Add(RequireAsyncDisposable(nfs42Host, Nfs42HostTypeName));
                Nfs42Port = ReadRequiredIntProperty(nfs42Host, nameof(NfsPort));
            }
        }

        private void StartSingleNfsPortHosts(Nfs41SessionOperationProcessor? sessionProcessor, List<IAsyncDisposable> startedHosts)
        {
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>>? nfsV3Handler = null;
            Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>>? nfs40Handler = null;
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>>? nfs41Handler = null;
            Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>>? nfs42Handler = null;

            if (_options.EnableNfsV3)
            {
                // MOUNT, NLM, and NSM keep their own listeners; NFSv3 itself moves to the single NFS listener.
                object nfsV3Host = StartHost(
                    NfsV3AssemblyName,
                    NfsV3HostTypeName,
                    _server,
                    ListenerAddress,
                    _options.MountPort,
                    0,
                    _options.NlmPort,
                    _options.NsmPort,
                    false);
                startedHosts.Add(RequireAsyncDisposable(nfsV3Host, NfsV3HostTypeName));
                MountPort = ReadRequiredIntProperty(nfsV3Host, nameof(MountPort));
                NlmPort = ReadRequiredIntProperty(nfsV3Host, nameof(NlmPort));
                NsmPort = ReadRequiredIntProperty(nfsV3Host, nameof(NsmPort));
                nfsV3Handler = ReadRequiredProperty<Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>>>(nfsV3Host, "NfsRequestHandler");
            }

            if (_options.EnableNfs40)
            {
                nfs40Handler = InvokeRequiredFactory<Func<RpcMessageEnvelope, CancellationToken, Task<RpcMessageEnvelope>>>(
                    Nfs40AssemblyName,
                    Nfs40HostTypeName,
                    _server);
            }

            if (_options.EnableNfs41)
            {
                Internal.V41.Nfs41RequestHandlerHost nfs41RequestHost = Internal.V41.OpenNfsTcpNfs41ServerHost.StartRequestHandler(
                    _server,
                    CreateNfs41Options(sessionProcessor!),
                    null);
                startedHosts.Add(nfs41RequestHost);
                nfs41Handler = nfs41RequestHost.Handler;
            }

            if (_options.EnableNfs42)
            {
                nfs42Handler = InvokeRequiredFactory<Func<RpcMessageEnvelope, string, CancellationToken, Task<RpcMessageEnvelope>>>(
                    Nfs42AssemblyName,
                    Nfs42HostTypeName,
                    _server,
                    sessionProcessor!);
            }

            NfsProgramVersionRouter router = new NfsProgramVersionRouter(nfsV3Handler, nfs40Handler, nfs41Handler, nfs42Handler);
            OpenNfsTcpSinglePortServerHost singlePortHost = OpenNfsTcpSinglePortServerHost.Start(
                _server,
                router,
                ListenerAddress,
                _options.SingleNfsPort);
            startedHosts.Add(singlePortHost);

            SingleNfsPort = singlePortHost.NfsPort;
            NfsPort = _options.EnableNfsV3 ? SingleNfsPort : 0;
            Nfs40Port = _options.EnableNfs40 ? SingleNfsPort : 0;
            Nfs41Port = _options.EnableNfs41 ? SingleNfsPort : 0;
            Nfs42Port = _options.EnableNfs42 ? SingleNfsPort : 0;
        }

        [UnconditionalSuppressMessage(
            "Trimming",
            "IL2075",
            Justification = "The host types read here are rooted with their public properties by the DynamicDependency attributes on StartHost and InvokeRequiredFactory.")]
        private static T ReadRequiredProperty<T>(object instance, string propertyName)
            where T : class
        {
            PropertyInfo? property = instance.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
            if (property?.GetValue(instance) is not T value)
            {
                throw new OpenNfsServerStateException(
                    "The internal host type '" + instance.GetType().FullName + "' did not expose expected property '" + propertyName + "'.");
            }

            return value;
        }

        [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties, Nfs40HostTypeName, Nfs40AssemblyName)]
        [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties, Nfs42HostTypeName, Nfs42AssemblyName)]
        [UnconditionalSuppressMessage(
            "Trimming",
            "IL2026",
            Justification = "Every host type name passed here is rooted by a DynamicDependency attribute on this method.")]
        [UnconditionalSuppressMessage(
            "Trimming",
            "IL2075",
            Justification = "Every host type name passed here is rooted with its public methods by a DynamicDependency attribute on this method.")]
        private static T InvokeRequiredFactory<T>(string assemblyName, string typeName, params object[] arguments)
            where T : class
        {
            try
            {
                Assembly assembly = Assembly.Load(new AssemblyName(assemblyName));
                Type hostType = assembly.GetType(typeName, throwOnError: true)!;
                MethodInfo? factory = hostType.GetMethod("CreateRequestHandler", BindingFlags.Public | BindingFlags.Static);
                if (factory?.Invoke(null, arguments) is not T handler)
                {
                    throw new OpenNfsServerStateException("The internal host type '" + typeName + "' did not expose a usable CreateRequestHandler factory.");
                }

                return handler;
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
            catch (FileNotFoundException exception)
            {
                throw new OpenNfsServerStateException(
                    "The internal runtime assembly '" + assemblyName + "' is not available. Ensure the OpenNFS server package includes its bundled protocol runtime assemblies.",
                    OpenNfsServerErrorCategory.Unsupported,
                    exception);
            }
        }

        private static IAsyncDisposable RequireAsyncDisposable(object instance, string typeName)
        {
            if (instance is not IAsyncDisposable disposable)
            {
                throw new OpenNfsServerStateException(
                    "The internal host type '" + typeName + "' did not implement IAsyncDisposable as expected.");
            }

            return disposable;
        }

        // The protocol host types live in assemblies that reference OpenNFS.Server, so they are
        // loaded by name. The DynamicDependency attributes on StartHost keep each host type's
        // public static Start method and public properties through trimming and native AOT.
        [UnconditionalSuppressMessage(
            "Trimming",
            "IL2075",
            Justification = "The host types read here are rooted with their public properties by the DynamicDependency attributes on StartHost.")]
        private static int ReadRequiredIntProperty(object instance, string propertyName)
        {
            PropertyInfo? property = instance.GetType().GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public);
            if (property is null || property.PropertyType != typeof(int))
            {
                throw new OpenNfsServerStateException(
                    "The internal host type '" + instance.GetType().FullName + "' did not expose expected int property '" + propertyName + "'.");
            }

            object? rawValue = property.GetValue(instance);
            if (rawValue is not int value)
            {
                throw new OpenNfsServerStateException(
                    "The internal host type '" + instance.GetType().FullName + "' returned a non-int value for '" + propertyName + "'.");
            }

            return value;
        }

        [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties, NfsV3HostTypeName, NfsV3AssemblyName)]
        [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties, Nfs40HostTypeName, Nfs40AssemblyName)]
        [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicProperties, Nfs42HostTypeName, Nfs42AssemblyName)]
        [UnconditionalSuppressMessage(
            "Trimming",
            "IL2026",
            Justification = "Every host type name passed here is rooted by a DynamicDependency attribute on this method.")]
        [UnconditionalSuppressMessage(
            "Trimming",
            "IL2075",
            Justification = "Every host type name passed here is rooted with its public methods by a DynamicDependency attribute on this method.")]
        private static object StartHost(string assemblyName, string typeName, params object?[] arguments)
        {
            try
            {
                Assembly assembly = Assembly.Load(new AssemblyName(assemblyName));
                Type hostType = assembly.GetType(typeName, throwOnError: true)!
                    ?? throw new OpenNfsServerStateException("The internal host type '" + typeName + "' could not be loaded.");
                MethodInfo? startMethod = hostType.GetMethod("Start", BindingFlags.Public | BindingFlags.Static);
                if (startMethod is null)
                {
                    throw new OpenNfsServerStateException("The internal host type '" + typeName + "' did not expose a public static Start method.");
                }

                return startMethod.Invoke(null, arguments)
                    ?? throw new OpenNfsServerStateException("The internal host type '" + typeName + "' returned null from Start.");
            }
            catch (TargetInvocationException exception) when (exception.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
                throw;
            }
            catch (FileNotFoundException exception)
            {
                throw new OpenNfsServerStateException(
                    "The internal runtime assembly '" + assemblyName + "' is not available. Ensure the OpenNFS server package includes its bundled protocol runtime assemblies.",
                    OpenNfsServerErrorCategory.Unsupported,
                    exception);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new OpenNfsServerStateException("The server application has been disposed.");
            }
        }

        private void ResetBoundPorts()
        {
            MountPort = 0;
            NfsPort = 0;
            NlmPort = 0;
            NsmPort = 0;
            Nfs40Port = 0;
            Nfs41Port = 0;
            Nfs42Port = 0;
            SingleNfsPort = 0;
        }

        private Internal.V41.Nfs41ServerOptions CreateNfs41Options(Nfs41SessionOperationProcessor sessionProcessor)
        {
            return Internal.V41.OpenNfsTcpNfs41ServerHost.CreateOptions(
                sessionProcessor.Configuration,
                TimeSpan.FromSeconds(_options.Nfs41LeaseTimeSeconds),
                TimeSpan.FromSeconds(_options.Nfs41GracePeriodSeconds),
                _options.Nfs41ImplementationDomain,
                _options.Nfs41ImplementationName,
                _options.Nfs41MaximumIoSize,
                _options.Nfs41MaximumIoSize);
        }

        private Nfs41SessionOperationProcessor CreateSessionProcessor()
        {
            // RFC 8881 Section 2.10.4 and Section 2.10.5: the host decides which nodes share a scope and an owner.
            OpenNfsServerIdentity serverIdentity = _server.Settings.ServerIdentity;

            // RFC 8881 18.36.3 and 2.10.6.4: ca_maxrequestsize and ca_maxresponsesize must carry a WRITE of maxwrite and
            // a READ of maxread with their COMPOUND and RPC headers, and must not exceed the listener's record limit
            // (Nfs41MaximumIoSize plus RpcServerLimits.RecordOverheadAllowance), so both are that same size.
            uint channelMessageMaximum = (uint)Math.Min(
                RpcServerLimits.MaximumMaximumRecordLength,
                (long)_options.Nfs41MaximumIoSize + RpcServerLimits.RecordOverheadAllowance);
            Nfs41ChannelAttributes channelMaximums = new Nfs41ChannelAttributes(
                headerPadSize: 0,
                maximumRequestSize: channelMessageMaximum,
                maximumResponseSize: channelMessageMaximum,
                maximumCachedResponseSize: 64 * 1024,
                maximumOperations: 64,
                maximumRequests: 64);
            Nfs41ServerConfiguration configuration = new Nfs41ServerConfiguration(
                new Nfs41ServerOwner(
                    minorId: serverIdentity.OwnerMinorId,
                    majorId: serverIdentity.GetOwnerMajorId()),
                serverScope: serverIdentity.GetScope(),
                foreChannelMaximums: channelMaximums,
                backChannelMaximums: channelMaximums);
            Nfs41ClientRegistry clientRegistry = new Nfs41ClientRegistry();
            Nfs41SessionRegistry sessionRegistry = new Nfs41SessionRegistry();

            return new Nfs41SessionOperationProcessor(
                configuration,
                clientRegistry,
                sessionRegistry,
                static () =>
                {
                    byte[] sessionId = new byte[Nfs41SessionId.Length];
                    RandomNumberGenerator.Fill(sessionId);
                    return sessionId;
                });
        }
    }
}
