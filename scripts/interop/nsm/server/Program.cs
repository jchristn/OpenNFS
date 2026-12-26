namespace OpenNFS.Interop.Nsm
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using OpenNFS.Server;
    using OpenNFS.Server.FileHandles;
    using OpenNFS.Server.State;

    /// <summary>
    /// One server process of the lab. Usage:
    /// <c>nsm-lab-server &lt;instance&gt; &lt;state directory&gt; &lt;export directory&gt; [--takeover &lt;instance&gt; &lt;grace seconds&gt;] [--no-notify]</c>
    /// </summary>
    internal static class Program
    {
        private static async Task Main(string[] args)
        {
            string instance = args[0];
            string stateDirectory = args[1];
            string? failed = null;
            TimeSpan grace = TimeSpan.Zero;
            bool notify = true;
            for (int index = 3; index < args.Length; index++)
            {
                if (args[index] == "--takeover")
                {
                    failed = args[++index];
                    grace = TimeSpan.FromSeconds(int.Parse(args[++index], CultureInfo.InvariantCulture));
                }
                else if (args[index] == "--no-notify")
                {
                    notify = false;
                }
            }

            JournalStateStore store = await JournalStateStore.OpenAsync(Path.Combine(stateDirectory, "journal")).ConfigureAwait(false);
            using DurableFileHandleProvider handles = new DurableFileHandleProvider(Path.Combine(stateDirectory, "handles"));
            OpenNfsServerApplicationOptions options = new OpenNfsServerApplicationOptions
            {
                EnableNfs40 = false,
                NlmPort = 4045,
                NsmPort = 4046,
                EnableNsmUdp = true,
                EnableRpcBind = true,
            };
            await using OpenNfsServerApplication application = new OpenNfsServerBuilder()
                .UseLocalFileSystem()
                .UseFileHandleProvider(handles)
                .UseLocking(new GrantingLocking())
                .UseStateSettings(new NfsStateSettings
                {
                    Store = store,
                    InstanceId = instance,
                    LockConflictScope = NfsStateConflictScope.AllInstances,
                })
                .AddExport("/", args[2])
                .BuildApplication(options);
            if (failed is not null)
            {
                NfsClusterGraceCoordinator coordinator = new NfsClusterGraceCoordinator(store);
                _ = await coordinator.ReportInstanceFailedAsync(failed, grace).ConfigureAwait(false);
                Log("grace began for " + failed);
            }

            await application.StartAsync().ConfigureAwait(false);
            Log("started " + instance);
            if (failed is not null && notify)
            {
                IReadOnlyList<NfsStatusNotificationResult> results = await new NfsStatusNotifier(store).SendPendingAsync().ConfigureAwait(false);
                foreach (NfsStatusNotificationResult result in results)
                {
                    Log("notified " + result.Notification.Client.ClientName + " state " + result.Notification.State + " delivered " + result.Delivered + " attempts " + result.Attempts + " " + result.LastError);
                }
            }

            int locks = -1;
            while (true)
            {
                if (store.LockCount != locks)
                {
                    locks = store.LockCount;
                    Log("locks " + locks);
                }

                await Task.Delay(200).ConfigureAwait(false);
            }
        }

        private static void Log(string text)
        {
            Console.WriteLine("LAB " + DateTimeOffset.UtcNow.ToString("HH:mm:ss.f", CultureInfo.InvariantCulture) + " " + text);
        }
    }
}
