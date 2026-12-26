namespace Sample.OpenNfsServer
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.Json;

    internal sealed class SampleServerConfiguration
    {
        private SampleServerConfiguration(
            bool showHelp,
            string serverName,
            string exportPath,
            string sourcePath,
            string owner,
            string ownerGroup,
            string listenerAddress,
            int mountPort,
            int nfsPort,
            int nfs40Port,
            bool enableNfs41,
            int nfs41Port,
            int nfs41LeaseTimeSeconds,
            int nfs41GracePeriodSeconds,
            bool enableNfs42,
            int nfs42Port,
            string mappingPath,
            bool denyMounts,
            bool enableDelegations,
            string? kerberosTargetSpn,
            string? kerberosKeytab,
            SampleTelemetrySettings telemetry,
            IReadOnlyList<string>? kerberosManagedKeytabs = null)
        {
            ShowHelp = showHelp;
            ServerName = serverName;
            ExportPath = exportPath;
            SourcePath = sourcePath;
            Owner = owner;
            OwnerGroup = ownerGroup;
            ListenerAddress = listenerAddress;
            MountPort = mountPort;
            NfsPort = nfsPort;
            Nfs40Port = nfs40Port;
            EnableNfs41 = enableNfs41;
            Nfs41Port = nfs41Port;
            Nfs41LeaseTimeSeconds = nfs41LeaseTimeSeconds;
            Nfs41GracePeriodSeconds = nfs41GracePeriodSeconds;
            EnableNfs42 = enableNfs42;
            Nfs42Port = nfs42Port;
            MappingPath = mappingPath;
            DenyMounts = denyMounts;
            EnableDelegations = enableDelegations;
            KerberosTargetSpn = kerberosTargetSpn;
            KerberosKeytab = kerberosKeytab;
            Telemetry = telemetry;
            KerberosManagedKeytabs = kerberosManagedKeytabs ?? Array.Empty<string>();
        }

        internal bool DenyMounts { get; }

        internal bool EnableDelegations { get; }

        internal string ExportPath { get; }

        internal string ListenerAddress { get; }

        internal string MappingPath { get; }

        internal int MountPort { get; }

        internal int NfsPort { get; }

        internal int Nfs40Port { get; }

        internal bool EnableNfs41 { get; }

        internal int Nfs41Port { get; }

        internal int Nfs41LeaseTimeSeconds { get; }

        internal int Nfs41GracePeriodSeconds { get; }

        internal bool EnableNfs42 { get; }

        internal int Nfs42Port { get; }

        internal string Owner { get; }

        internal string OwnerGroup { get; }

        internal string ServerName { get; }

        internal bool ShowHelp { get; }

        internal string SourcePath { get; }

        internal string? KerberosTargetSpn { get; }

        internal string? KerberosKeytab { get; }

        /// <summary>
        /// Gets the keytabs of the managed Kerberos acceptor (one or more per realm), or an empty list when it is off.
        /// </summary>
        internal IReadOnlyList<string> KerberosManagedKeytabs { get; }

        internal SampleTelemetrySettings Telemetry { get; }

        internal static SampleServerConfiguration Parse(string[] args)
        {
            ArgumentNullException.ThrowIfNull(args);

            string defaultSourcePath = Path.Combine(Path.GetTempPath(), "OpenNFS.Sample", "Export");
            bool showHelp = false;
            bool denyMounts = false;
            bool enableDelegations = false;
            string serverName = "OpenNFS Sample";
            string exportPath = "/exports/sample";
            string sourcePath = defaultSourcePath;
            string owner = "sample-owner@example.test";
            string ownerGroup = "sample-group@example.test";
            string listenerAddress = "0.0.0.0";
            int mountPort = 20048;
            int nfsPort = 2049;
            int nfs40Port = 3049;
            bool enableNfs41 = false;
            int nfs41Port = 4049;
            int nfs41LeaseTimeSeconds = OpenNFS.Server.OpenNfsServerApplicationOptions.DefaultNfs41LeaseTimeSeconds;
            int nfs41GracePeriodSeconds = OpenNFS.Server.OpenNfsServerApplicationOptions.DefaultNfs41GracePeriodSeconds;
            bool enableNfs42 = false;
            int nfs42Port = 5049;
            string? mappingPath = null;
            string? configPath = null;
            string? kerberosTargetSpn = null;
            string? kerberosKeytab = null;
            List<string> kerberosManagedKeytabs = new List<string>();
            SampleTelemetrySettings telemetry = new SampleTelemetrySettings();

            for (int index = 0; index < args.Length; index++)
            {
                if (string.Equals(args[index], "--config", StringComparison.Ordinal))
                {
                    configPath = ReadRequiredValue(args, ref index, "--config");
                }
            }

            if (!string.IsNullOrWhiteSpace(configPath))
            {
                string normalizedConfigPath = Path.GetFullPath(configPath);
                string configDirectory = Path.GetDirectoryName(normalizedConfigPath) ?? Environment.CurrentDirectory;
                SampleServerConfigurationFile fileConfiguration = LoadFileConfiguration(normalizedConfigPath);

                serverName = ReadConfiguredText(fileConfiguration.ServerName, serverName, nameof(fileConfiguration.ServerName));
                exportPath = ReadConfiguredText(fileConfiguration.ExportPath, exportPath, nameof(fileConfiguration.ExportPath));
                sourcePath = ResolveConfiguredPath(fileConfiguration.SourcePath, configDirectory) ?? sourcePath;
                owner = ReadConfiguredText(fileConfiguration.Owner, owner, nameof(fileConfiguration.Owner));
                ownerGroup = ReadConfiguredText(fileConfiguration.OwnerGroup, ownerGroup, nameof(fileConfiguration.OwnerGroup));
                listenerAddress = ReadConfiguredText(fileConfiguration.ListenerAddress, listenerAddress, nameof(fileConfiguration.ListenerAddress));
                mountPort = ReadConfiguredPort(fileConfiguration.MountPort, mountPort, "mountPort");
                nfsPort = ReadConfiguredPort(fileConfiguration.NfsPort, nfsPort, "nfsPort");
                nfs40Port = ReadConfiguredPort(fileConfiguration.Nfs40Port, nfs40Port, "nfs40Port");
                enableNfs41 = fileConfiguration.EnableNfs41 ?? enableNfs41;
                nfs41Port = ReadConfiguredPort(fileConfiguration.Nfs41Port, nfs41Port, "nfs41Port");
                nfs41LeaseTimeSeconds = fileConfiguration.Nfs41LeaseTimeSeconds ?? nfs41LeaseTimeSeconds;
                nfs41GracePeriodSeconds = fileConfiguration.Nfs41GracePeriodSeconds ?? nfs41GracePeriodSeconds;
                enableNfs42 = fileConfiguration.EnableNfs42 ?? enableNfs42;
                nfs42Port = ReadConfiguredPort(fileConfiguration.Nfs42Port, nfs42Port, "nfs42Port");
                mappingPath = ResolveConfiguredPath(fileConfiguration.MappingPath, configDirectory) ?? mappingPath;
                denyMounts = fileConfiguration.DenyMounts ?? denyMounts;
                enableDelegations = fileConfiguration.EnableDelegations ?? enableDelegations;
                kerberosTargetSpn = fileConfiguration.KerberosTargetSpn ?? kerberosTargetSpn;
                kerberosKeytab = ResolveConfiguredPath(fileConfiguration.KerberosKeytab, configDirectory) ?? kerberosKeytab;
                telemetry = fileConfiguration.Telemetry ?? telemetry;
            }

            for (int index = 0; index < args.Length; index++)
            {
                switch (args[index])
                {
                    case "--help":
                    case "-h":
                    case "/?":
                        showHelp = true;
                        break;

                    case "--deny-mounts":
                        denyMounts = true;
                        break;

                    case "--enable-delegations":
                        enableDelegations = true;
                        break;

                    case "--server-name":
                        serverName = ReadRequiredValue(args, ref index, "--server-name");
                        break;

                    case "--config":
                        _ = ReadRequiredValue(args, ref index, "--config");
                        break;

                    case "--export-path":
                        exportPath = ReadRequiredValue(args, ref index, "--export-path");
                        break;

                    case "--source-path":
                        sourcePath = ReadRequiredValue(args, ref index, "--source-path");
                        break;

                    case "--owner":
                        owner = ReadRequiredValue(args, ref index, "--owner");
                        break;

                    case "--owner-group":
                        ownerGroup = ReadRequiredValue(args, ref index, "--owner-group");
                        break;

                    case "--listener-address":
                        listenerAddress = ReadRequiredValue(args, ref index, "--listener-address");
                        break;

                    case "--mount-port":
                        mountPort = ParsePort(ReadRequiredValue(args, ref index, "--mount-port"), "--mount-port");
                        break;

                    case "--nfs-port":
                        nfsPort = ParsePort(ReadRequiredValue(args, ref index, "--nfs-port"), "--nfs-port");
                        break;

                    case "--nfs40-port":
                        nfs40Port = ParsePort(ReadRequiredValue(args, ref index, "--nfs40-port"), "--nfs40-port");
                        break;

                    case "--enable-nfs41":
                        enableNfs41 = true;
                        break;

                    case "--nfs41-port":
                        nfs41Port = ParsePort(ReadRequiredValue(args, ref index, "--nfs41-port"), "--nfs41-port");
                        break;

                    case "--nfs41-lease-seconds":
                        nfs41LeaseTimeSeconds = ParseSeconds(ReadRequiredValue(args, ref index, "--nfs41-lease-seconds"), "--nfs41-lease-seconds");
                        break;

                    case "--enable-nfs42":
                        enableNfs42 = true;
                        break;

                    case "--nfs42-port":
                        nfs42Port = ParsePort(ReadRequiredValue(args, ref index, "--nfs42-port"), "--nfs42-port");
                        break;

                    case "--nfs41-grace-seconds":
                        nfs41GracePeriodSeconds = ParseSeconds(ReadRequiredValue(args, ref index, "--nfs41-grace-seconds"), "--nfs41-grace-seconds");
                        break;

                    case "--mapping-path":
                        mappingPath = ReadRequiredValue(args, ref index, "--mapping-path");
                        break;

                    case "--kerberos-spn":
                        kerberosTargetSpn = ReadRequiredValue(args, ref index, "--kerberos-spn");
                        break;

                    case "--kerberos-keytab":
                        kerberosKeytab = ReadRequiredValue(args, ref index, "--kerberos-keytab");
                        break;

                    case "--kerberos-managed-keytab":
                        kerberosManagedKeytabs.Add(Path.GetFullPath(ReadRequiredValue(args, ref index, "--kerberos-managed-keytab")));
                        break;

                    case "--no-telemetry":
                        telemetry.Enabled = false;
                        break;

                    case "--otlp-endpoint":
                        telemetry.OtlpEndpoint = ReadRequiredValue(args, ref index, "--otlp-endpoint");
                        break;

                    case "--prometheus-port":
                        telemetry.PrometheusEnabled = true;
                        telemetry.PrometheusPort = ParsePort(ReadRequiredValue(args, ref index, "--prometheus-port"), "--prometheus-port");
                        break;

                    case "--prometheus-host":
                        telemetry.PrometheusHostname = ReadRequiredValue(args, ref index, "--prometheus-host");
                        break;

                    default:
                        throw new ArgumentException("Unknown Sample.OpenNfsServer argument '" + args[index] + "'.");
                }
            }

            string normalizedSourcePath = Path.GetFullPath(sourcePath);
            string normalizedMappingPath = Path.GetFullPath(
                mappingPath
                ?? (normalizedSourcePath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ".handles.json"));

            string? normalizedKerberosKeytab = kerberosKeytab is null ? null : Path.GetFullPath(kerberosKeytab);

            return new SampleServerConfiguration(
                showHelp,
                serverName,
                exportPath,
                normalizedSourcePath,
                owner,
                ownerGroup,
                listenerAddress,
                mountPort,
                nfsPort,
                nfs40Port,
                enableNfs41,
                nfs41Port,
                nfs41LeaseTimeSeconds,
                nfs41GracePeriodSeconds,
                enableNfs42,
                nfs42Port,
                normalizedMappingPath,
                denyMounts,
                enableDelegations,
                kerberosTargetSpn,
                normalizedKerberosKeytab,
                telemetry,
                kerberosManagedKeytabs);
        }

        internal static string GetUsage()
        {
            return string.Join(
                Environment.NewLine,
                "Sample.OpenNfsServer options:",
                "  --config <path>            Optional JSON config file. Relative paths resolve from the config file directory.",
                "  --server-name <name>       Friendly server name. Default: OpenNFS Sample",
                "  --export-path <path>       Export path to advertise. Default: /exports/sample",
                "  --source-path <path>       Host source directory to export. Default: %TEMP%\\OpenNFS.Sample\\Export",
                "  --owner <value>            Advertised owner identity for NFSv4 owner attributes. Default: sample-owner@example.test",
                "  --owner-group <value>      Advertised owner-group identity for NFSv4 owner_group attributes. Default: sample-group@example.test",
                "  --listener-address <addr>  Listener bind address. Default: 0.0.0.0",
                "  --mount-port <port>        MOUNT v3 TCP port. Use 0 for an ephemeral port. Default: 20048",
                "  --nfs-port <port>          NFSv3 TCP port. Use 0 for an ephemeral port. Default: 2049",
                "  --nfs40-port <port>        NFSv4.0 TCP port. Use 0 for an ephemeral port. Default: 3049",
                "  --enable-nfs41             Also start the NFSv4.1 (RFC 8881) listener. Default: off",
                "  --nfs41-port <port>        NFSv4.1 TCP port. Use 0 for an ephemeral port. Default: 4049",
                "  --nfs41-lease-seconds <n>  NFSv4.1 lease time in seconds (10 to 3600). Default: 90",
                "  --nfs41-grace-seconds <n>  NFSv4.1 grace period after start, in seconds (0 to 3600). Default: 0",
                "  --enable-nfs42             Also start the NFSv4.2 (RFC 7862) listener. Default: off",
                "  --nfs42-port <port>        NFSv4.2 TCP port. Use 0 for an ephemeral port. Default: 5049",
                "  --mapping-path <path>      Persistent filehandle mapping path. Default: <source-path>.handles.json",
                "  --deny-mounts              Deny all mount requests while still starting the sample host.",
                "  --enable-delegations       Grant NFSv4 read and write delegations (off by default).",
                "  --kerberos-spn <spn>       Optional RPCSEC_GSS Kerberos target SPN (e.g. nfs/sample.example.test@EXAMPLE.TEST).",
                "  --kerberos-keytab <path>   Optional path to a server keytab. Sets KRB5_KTNAME for the process.",
                "  --kerberos-managed-keytab <path>  Serve RPCSEC_GSS with the managed Kerberos acceptor and the keys of this keytab;",
                "                             repeat once per realm. Needs no system GSSAPI. Overrides --kerberos-spn.",
                "  --no-telemetry             Do not start the Radiant telemetry host (OTLP export and Prometheus endpoint).",
                "  --otlp-endpoint <url>      OTLP collector endpoint for traces and metrics. Default: http://127.0.0.1:4317",
                "  --prometheus-port <port>   Serve Prometheus metrics in-process on this port (enables the endpoint).",
                "  --prometheus-host <host>   Prometheus endpoint bind host. Default: 127.0.0.1 (use + for all interfaces)",
                "  --help                     Show this help text.");
        }

        private static SampleServerConfigurationFile LoadFileConfiguration(string configPath)
        {
            try
            {
                using FileStream stream = File.OpenRead(configPath);
                SampleServerConfigurationFile? configuration = JsonSerializer.Deserialize<SampleServerConfigurationFile>(
                    stream,
                    new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                    });

                return configuration ?? new SampleServerConfigurationFile();
            }
            catch (JsonException exception)
            {
                throw new InvalidOperationException(
                    "The sample configuration file '" + configPath + "' is not valid JSON.",
                    exception);
            }
        }

        private static int ParsePort(string value, string argumentName)
        {
            if (!int.TryParse(value, out int parsedPort) || parsedPort < 0 || parsedPort > 65535)
            {
                throw new ArgumentOutOfRangeException(argumentName, value, "The port value must be between 0 and 65535.");
            }

            return parsedPort;
        }

        private static int ParseSeconds(string value, string argumentName)
        {
            if (!int.TryParse(value, out int seconds) || seconds < 0)
            {
                throw new ArgumentOutOfRangeException(argumentName, value, "The value must be a non-negative number of seconds.");
            }

            return seconds;
        }

        private static string ReadRequiredValue(string[] args, ref int index, string argumentName)
        {
            if (index + 1 >= args.Length)
            {
                throw new ArgumentException("The argument '" + argumentName + "' requires a following value.");
            }

            string value = args[++index];
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("The argument '" + argumentName + "' must contain a non-empty value.");
            }

            return value;
        }

        private static int ReadConfiguredPort(int? configuredPort, int fallbackPort, string fieldName)
        {
            if (!configuredPort.HasValue)
            {
                return fallbackPort;
            }

            int port = configuredPort.Value;
            if (port < 0 || port > 65535)
            {
                throw new ArgumentOutOfRangeException(fieldName, port, "The configured port value must be between 0 and 65535.");
            }

            return port;
        }

        private static string ReadConfiguredText(string? configuredValue, string fallbackValue, string fieldName)
        {
            if (configuredValue is null)
            {
                return fallbackValue;
            }

            if (string.IsNullOrWhiteSpace(configuredValue))
            {
                throw new ArgumentException("The configured field '" + fieldName + "' must contain a non-empty value.", fieldName);
            }

            return configuredValue;
        }

        private static string? ResolveConfiguredPath(string? configuredPath, string configDirectory)
        {
            if (configuredPath is null)
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(configuredPath))
            {
                throw new ArgumentException("Configured path values must contain a non-empty value.", nameof(configuredPath));
            }

            return Path.IsPathRooted(configuredPath)
                ? Path.GetFullPath(configuredPath)
                : Path.GetFullPath(Path.Combine(configDirectory, configuredPath));
        }
    }
}
