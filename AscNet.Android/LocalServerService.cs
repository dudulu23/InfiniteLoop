using Android.App;
using Android.Content;
using Android.OS;

namespace AscNet.LocalServer
{
    /// <summary>
    /// Foreground service that keeps the server alive while the game client is in front. Android kills plain
    /// background work, and the whole point of hosting on the phone is that the server outlives this UI.
    /// </summary>
    /// <remarks>
    /// The ongoing notification is the only place the state is visible while the app is in the background, so it
    /// is refreshed by <see cref="Tick"/> instead of freezing on the text captured when the service started.
    /// Tapping it opens the activity.
    /// </remarks>
    [Service(Exported = false, ForegroundServiceType = global::Android.Content.PM.ForegroundService.TypeDataSync)]
    public class LocalServerService : Service
    {
        private const int NotificationId = 1001;
        private const string ChannelId = "ascnet-server-status";

        /// <summary>Port probes cost up to ~750 ms, so the notification refreshes slower than the activity's 1 s tick.</summary>
        private const int RefreshMillis = 3000;

        private Thread? worker;
        private Thread? ticker;
        private volatile bool running;
        private string lastTitle = "";
        private string lastText = "";

        public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
        {
            // StartForeground must happen within 5 s; the first frame says 启动中, the ticker replaces it.
            StartForeground(NotificationId, BuildNotification(StateTitle(), StateText(), StateDetail()));

            // A Thread cannot be started twice, and Android may deliver OnStartCommand again after the first
            // worker has finished (sticky re-delivery, a second start while the server is already up), so a
            // fresh instance is required each time — reusing the finished one throws ThreadStateException
            // and takes the whole process down.
            if (worker is null || !worker.IsAlive)
            {
                worker = new Thread(() =>
                {
                    try
                    {
                        ServerHost.Start(this);
                    }
                    catch (Exception ex)
                    {
                        global::Android.Util.Log.Error("AscNet", "Server start failed: " + ex);
                    }
                })
                { IsBackground = true };
                worker.Start();
            }

            if (ticker is null || !ticker.IsAlive)
            {
                running = true;
                ticker = new Thread(Tick) { IsBackground = true };
                ticker.Start();
            }

            return StartCommandResult.Sticky;
        }

        /// <summary>Re-posts the notification when the visible state changes (probes the real ports, not Status).</summary>
        private void Tick()
        {
            while (running)
            {
                try
                {
                    string title = StateTitle();
                    string text = StateText();
                    if (title != lastTitle || text != lastText)
                    {
                        lastTitle = title;
                        lastText = text;
                        Notify(title, text, StateDetail());
                    }
                }
                catch (Exception ex)
                {
                    global::Android.Util.Log.Warn("AscNet", "Notification refresh failed: " + ex.Message);
                }

                Thread.Sleep(RefreshMillis);
            }
        }

        private static string Dot(bool up) => up ? "●" : "○";

        private string StateTitle()
        {
            if (ServerHost.Starting)
                return "AscNet 服务端 · 启动中";
            if (ServerHost.Ready)
                return "AscNet 服务端 · 运行中";
            return "AscNet 服务端 · 未运行";
        }

        private string StateText()
        {
            (bool tcp, bool http, bool bridge) = ServerHost.Probe();
            if (!ServerHost.Starting && (tcp || http))
                return $"TCP {ServerHost.GamePort} {Dot(tcp)}   " +
                       $"HTTP {ServerHost.HttpPort} {Dot(http)}   " +
                       $"桥 {ClientBridge.Port} {Dot(bridge)}";

            // While starting this is the unpack/progress text; when stopped it is the reason (启动失败：…).
            return ServerHost.Status;
        }

        private string StateDetail()
        {
            int online = 0;
            try
            {
                // Only after a successful start: Server's constructor reads Common.config, and Common's static
                // constructor caches the storage backend from ASCNET_CONFIG — reading it before Prepare() ran
                // would pin the process to the default Configs/config.json save.
                if (ServerHost.Ready)
                    online = AscNet.GameServer.Server.Instance.Sessions.Count;
            }
            catch (Exception)
            {
                // Server not constructed yet (before the first start) — 0 is the honest answer.
            }

            return $"在线 {online} 人\n" +
                   $"存档：{ServerHost.DatabasePath(this)}\n" +
                   $"客户端连 127.0.0.1:{ServerHost.GamePort}，登录走 {ServerHost.HttpPort}";
        }

#pragma warning disable CA1422
        /// <summary>Builds the ongoing notification; also creates the channel on first use.</summary>
        private Notification BuildNotification(string title, string text, string detail)
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            {
                var manager = (NotificationManager?)GetSystemService(NotificationService);
                if (manager?.GetNotificationChannel(ChannelId) is null)
                {
                    // Default rather than Low: MIUI/HyperOS folds low-importance notifications into the collapsed
                    // "更多通知" group, which hides the status the notification exists for. Silent instead.
                    var channel = new NotificationChannel(ChannelId, "AscNet 服务端状态", NotificationImportance.Default)
                    {
                        Description = "本地服务端运行状态（常驻）"
                    };
                    channel.SetSound(null, null);
                    channel.EnableVibration(false);
                    channel.SetShowBadge(false);
                    manager?.CreateNotificationChannel(channel);
                }

                // Channel importance can only be lowered by the app, so the earlier Low channel is replaced by a
                // new id instead of being edited in place.
                manager?.DeleteNotificationChannel("ascnet-server");
            }

            var builder = Build.VERSION.SdkInt >= BuildVersionCodes.O
                ? new Notification.Builder(this, ChannelId)
                : new Notification.Builder(this);

            var open = new Intent(this, typeof(MainActivity));
            open.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
            PendingIntent content = PendingIntent.GetActivity(
                this, 0, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable)!;

            return builder
                .SetContentTitle(title)
                .SetContentText(text)
                .SetStyle(new Notification.BigTextStyle().BigText($"{text}\n{detail}"))
                .SetSmallIcon(global::Android.Resource.Drawable.IcDialogInfo)
                .SetContentIntent(content)
                .SetOngoing(true)
                .SetOnlyAlertOnce(true)
                .SetShowWhen(false)
                .SetCategory("service")
                .Build();
        }
#pragma warning restore CA1422

        private void Notify(string title, string text, string detail)
        {
            try
            {
                var manager = (NotificationManager?)GetSystemService(NotificationService);
                manager?.Notify(NotificationId, BuildNotification(title, text, detail));
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("AscNet", "Notification update failed: " + ex.Message);
            }
        }

        public override IBinder? OnBind(Intent? intent) => null;

        public override void OnDestroy()
        {
            running = false;

            try
            {
                // Resets ServerHost too: without that the next start no-ops and the UI stays "未运行" with the
                // start button still enabled.
                ServerHost.Stop();
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("AscNet", "Server stop failed: " + ex.Message);
            }

            // StartForeground's notification outlives the service otherwise, leaving a stale "运行中" in the shade.
            try
            {
                var manager = (NotificationManager?)GetSystemService(NotificationService);
                manager?.Cancel(NotificationId);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("AscNet", "Notification cancel failed: " + ex.Message);
            }

            base.OnDestroy();
        }
    }
}
