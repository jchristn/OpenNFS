namespace Sample.OpenNfsServer
{
    internal sealed class SampleServerConfigurationFile
    {
        public bool? DenyMounts { get; set; }

        public bool? EnableDelegations { get; set; }

        public string? ExportPath { get; set; }

        public string? ListenerAddress { get; set; }

        public string? MappingPath { get; set; }

        public int? MountPort { get; set; }

        public int? NfsPort { get; set; }

        public int? Nfs40Port { get; set; }

        public bool? EnableNfs41 { get; set; }

        public int? Nfs41Port { get; set; }

        public int? Nfs41LeaseTimeSeconds { get; set; }

        public int? Nfs41GracePeriodSeconds { get; set; }

        public bool? EnableNfs42 { get; set; }

        public int? Nfs42Port { get; set; }

        public string? Owner { get; set; }

        public string? OwnerGroup { get; set; }

        public string? ServerName { get; set; }

        public string? SourcePath { get; set; }

        public string? KerberosTargetSpn { get; set; }

        public string? KerberosKeytab { get; set; }

        public SampleTelemetrySettings? Telemetry { get; set; }
    }
}
