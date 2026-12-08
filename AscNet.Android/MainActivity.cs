using Android.App;
using Android.Content;
using Android.Net;
using Android.OS;
using Android.Views;
using Android.Widget;

namespace AscNet.LocalServer
{
    /// <summary>
    /// Minimal control surface: start/stop the foreground service that runs the server, and show where the
    /// save and the packaged resources live.
    /// </summary>
    /// <remarks>
    /// The status text is polled from <see cref="ServerHost.Status"/> because the first start spends several
    /// seconds unpacking resources; a frozen button made the app look hung.
    /// </remarks>
    // NoActionBar: the platform ActionBar overlapped the first button on MIUI/HyperOS 16.
    [Activity(Label = "AscNet 本地服务端", MainLauncher = true, Exported = true,
        Theme = "@android:style/Theme.Material.Light.NoActionBar")]
    public class MainActivity : Activity
    {
        private const int PickSaveRequest = 1001;
        private const int LegacyStorageRequest = 1002;
        private const int NotificationRequest = 1003;

        private TextView? status;
        private TextView? paths;
        private Button? startButton;
        private Button? stopButton;
        private Button? exportButton;
        private Button? importButton;
        private Button? accessButton;
        private Button? modsButton;
        private bool saveAccess;
        private Handler? handler;
        private Action? tick;
        private bool ticking;
        private volatile bool probing;
        private int ticks;
        private bool lastUp;

        protected override void OnCreate(Bundle? savedInstanceState)
        {
            base.OnCreate(savedInstanceState);

            // ScrollView so nothing is unreachable on short screens; fitsSystemWindows keeps the content below
            // the status bar instead of under it.
            var scroll = new ScrollView(this);
            scroll.SetFitsSystemWindows(true);

            var layout = new LinearLayout(this) { Orientation = Orientation.Vertical };
            layout.SetPadding(48, 48, 48, 48);
            scroll.AddView(layout, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var title = new TextView(this) { Text = "AscNet 本地服务端" };
            title.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 22);
            layout.AddView(title);

            startButton = Button("启动服务端", (_, _) => StartServer());

            stopButton = Button("停止服务端", (_, _) => StopServer());
            layout.AddView(startButton);
            layout.AddView(stopButton);

            exportButton = Button("导出存档", (_, _) => ExportSave());
            importButton = Button("载入存档", (_, _) => PickSave());
            layout.AddView(exportButton);
            layout.AddView(importButton);

            // The save sits in the public 下载/ascNet存档 folder, which needs "all files access" on Android 11+.
            accessButton = Button("授权「下载/acsNet存档」", (_, _) => RequestSaveAccess());
            accessButton.SetAllCaps(false);   // the material button style would turn acsNet into ACSNET
            layout.AddView(accessButton);

            // Server-side mods (ServerMods/) are shipped in the APK; this lists them and writes mod.json,
            // so a switch does not need adb on the device.
            modsButton = Button("服务器 Mod", (_, _) => ShowMods());
            layout.AddView(modsButton);

            paths = new TextView(this) { TextSize = 12 };
            layout.AddView(paths, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = 32 });

            // Status sits at the bottom of the page: it is the thing you glance at, not the thing you press.
            status = new TextView(this) { Text = "服务端：未运行 ○\n检测中…" };
            status.SetPadding(0, 32, 0, 0);
            status.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 15);
            layout.AddView(status);

            SetContentView(scroll);

            // The service's status notification is invisible on Android 13+ unless this is granted.
            RequestNotificationPermission();

            handler = new Handler(Looper.MainLooper!);
            tick = () =>
            {
                Refresh();
                if (handler is not null && ticking)
                    handler.PostDelayed(tick, 300);
            };
        }

        protected override void OnResume()
        {
            base.OnResume();
            // Permission changes happen in the system settings, i.e. while this activity is paused.
            RefreshSaveAccess();
            Refresh();
            if (!ticking)
            {
                ticking = true;
                if (handler is not null && tick is not null)
                    handler.Post(tick);
            }
        }

        /// <summary>Cached because the 300 ms UI tick must not probe the filesystem; refreshed on resume.</summary>
        private void RefreshSaveAccess() => saveAccess = ServerHost.HasSaveAccess(this);

        /// <summary>Android 13+ hides the foreground service notification until POST_NOTIFICATIONS is granted.</summary>
        private void RequestNotificationPermission()
        {
            const int Tiramisu = 33;

            if ((int)Build.VERSION.SdkInt < Tiramisu)
                return;

            try
            {
                if (CheckSelfPermission("android.permission.POST_NOTIFICATIONS")
                    == global::Android.Content.PM.Permission.Granted)
                    return;

                RequestPermissions(["android.permission.POST_NOTIFICATIONS"], NotificationRequest);
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("AscNet", "Notification permission request failed: " + ex.Message);
            }
        }

        /// <summary>
        /// Opens the "all files access" page the public save folder needs. Android 10 and below use the legacy
        /// WRITE_EXTERNAL_STORAGE runtime permission instead.
        /// </summary>
        private void RequestSaveAccess()
        {
            try
            {
                if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                {
#pragma warning disable CA1422 // IsExternalStorageManager / the settings action are API 30+
                    if (Android.OS.Environment.IsExternalStorageManager)
                    {
                        Alert("已授权", $"「下载/{ServerHost.SaveFolderName}」可以读写。\n重新启动服务端后存档会搬过去。");
                        return;
                    }

                    var intent = new Intent(
                        global::Android.Provider.Settings.ActionManageAppAllFilesAccessPermission,
                        global::Android.Net.Uri.Parse("package:" + PackageName));
#pragma warning restore CA1422
                    StartActivity(intent);
                    return;
                }

                if (CheckSelfPermission(global::Android.Manifest.Permission.WriteExternalStorage)
                    == global::Android.Content.PM.Permission.Granted)
                {
                    Alert("已授权", $"「Download/{ServerHost.SaveFolderName}」可以读写。");
                    return;
                }

                RequestPermissions([global::Android.Manifest.Permission.WriteExternalStorage], LegacyStorageRequest);
            }
            catch (Exception ex)
            {
                Alert("无法打开授权页面",
                    ex.Message + "\n\n请到 设置 → 应用 → AscNet 本地服务端 → 权限 里手动授予「所有文件访问权限」。");
            }
        }

        protected override void OnPause()
        {
            ticking = false;
            base.OnPause();
        }

        private void Refresh()
        {
            // Port state every ~1 s: the UI must reflect reality, not a cached status string.
            if (++ticks % 3 == 0)
                ProbeAsync();

            UpdateButtons();

            if (accessButton is not null)
            {
                accessButton.Enabled = !saveAccess;
                accessButton.Text = saveAccess
                    ? $"存档目录已授权（下载/{ServerHost.SaveFolderName}）"
                    : $"授权「下载/{ServerHost.SaveFolderName}」";
            }

            if (paths is not null)
                paths.Text = $"存档：{ServerHost.DatabasePath(this)}\n" +
                             $"资源：{Path.Combine(ServerHost.Root(this), "Resources")}\n" +
                             (saveAccess
                                 ? "存档目录：已授权，文件管理器里在「下载/" + ServerHost.SaveFolderName + "」\n"
                                 : "存档目录：未授权，暂时放在应用私有目录（点上方按钮授权，重启服务端后搬过去）\n") +
                             "\n首次启动会把 APK 内的资源解包（约 5–15 秒，之后不再重复）。\n" +
                             "服务端就绪后，客户端连 127.0.0.1:2335（登录走 8080）。";
        }

        /// <summary>Copies the save out (WAL merged) into the app's external dir, so adb pull can take it.</summary>
        private void ExportSave()
        {
            try
            {
                string path = ServerHost.ExportSave(this);
                Alert("存档已导出", path + "\n\n可用文件管理器或 adb pull 取走该文件。");
            }
            catch (Exception ex)
            {
                Alert("导出失败", ex.Message);
            }
        }

        private void PickSave()
        {
            try
            {
                var intent = new Intent(Intent.ActionOpenDocument);
                intent.AddCategory(Intent.CategoryOpenable);
                intent.SetType("*/*");
                StartActivityForResult(intent, PickSaveRequest);
            }
            catch (Exception ex)
            {
                Alert("无法打开文件选择器", ex.Message);
            }
        }

        protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
        {
            base.OnActivityResult(requestCode, resultCode, data);

            if (requestCode != PickSaveRequest || resultCode != Result.Ok || data?.Data is null)
                return;

            try
            {
                using Stream? input = ContentResolver?.OpenInputStream(data.Data);
                if (input is null)
                {
                    Alert("导入失败", "无法读取所选文件。");
                    return;
                }

                // Staged rather than swapped in place: the running server keeps the save in memory, so the file
                // is replaced on the next start — which the restart below triggers.
                ServerHost.StageSaveImport(this, input);
                Alert("已载入存档", "存档已暂存，应用将重启以生效。", Restart);
            }
            catch (Exception ex)
            {
                Alert("导入失败", ex.Message);
            }
        }

        private void Restart()
        {
            var intent = new Intent(this, typeof(MainActivity));
            intent.AddFlags(ActivityFlags.NewTask);
            StartActivity(intent);
            global::Android.OS.Process.KillProcess(global::Android.OS.Process.MyPid());
        }

        private void ShowMods()
        {
            List<ServerHost.ServerModInfo> mods = ServerHost.ReadMods(this);
            var scroll = new ScrollView(this);
            var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
            int pad = (int)(16 * (Resources?.DisplayMetrics?.Density ?? 1f));
            list.SetPadding(pad, pad, pad, pad);

            if (mods.Count == 0)
            {
                var empty = new TextView(this) { Text = "这个 APK 里没有打包 ServerMods/。" };
                list.AddView(empty);
            }

            foreach (ServerHost.ServerModInfo mod in mods)
            {
                var check = new CheckBox(this) { Checked = mod.Enabled };
                check.Text = string.IsNullOrEmpty(mod.Description) ? mod.Name : mod.Name + "\n" + mod.Description;
                check.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 14);
                check.CheckedChange += (_, args) =>
                {
                    try
                    {
                        ServerHost.SetModEnabled(this, mod.Id, args.IsChecked);
                        Toast.MakeText(this, $"{(args.IsChecked ? "已开启" : "已关闭")} {mod.Id}，重启服务端生效",
                            ToastLength.Short)?.Show();
                    }
                    catch (Exception error)
                    {
                        Alert("写入失败", $"{mod.Id}/mod.json：{error.Message}");
                    }
                };
                list.AddView(check);
            }

            var note = new TextView(this)
            {
                Text = "切换后重启服务端生效；卡池与商店目录在启动时构建，纯数据也可在游戏内用 /mod reload。",
            };
            note.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 12);
            note.SetPadding(0, pad, 0, 0);
            list.AddView(note);

            scroll.AddView(list);
            var builder = new AlertDialog.Builder(this);
            builder.SetTitle("服务器 Mod");
            builder.SetView(scroll);
            builder.SetPositiveButton("关闭", (_, _) => { });
            builder.Show();
        }

        private void Alert(string title, string message, Action? afterOk = null)
        {
            var builder = new AlertDialog.Builder(this);
            builder.SetTitle(title);
            builder.SetMessage(message);
            builder.SetPositiveButton("好", (_, _) => afterOk?.Invoke());
            builder.Show();
        }

        private void ProbeAsync()
        {
            if (probing)
                return;

            probing = true;
            Task.Run(() =>
            {
                (bool Tcp, bool Http, bool Bridge) state = ServerHost.Probe();
                RunOnUiThread(() => ApplyState(state));
                probing = false;
            });
        }

        /// <summary>True when any VpnService is active (sing-box). Without it the game never reaches the bridge.</summary>
        private bool HasVpnTransport()
        {
            try
            {
                var manager = (ConnectivityManager?)GetSystemService(ConnectivityService);
                if (manager is null)
                    return false;

                foreach (Network network in manager.GetAllNetworks())
                {
                    NetworkCapabilities? capabilities = manager.GetNetworkCapabilities(network);
                    if (capabilities is not null && capabilities.HasTransport(TransportType.Vpn))
                        return true;
                }
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Warn("AscNet", "VPN probe failed: " + ex.Message);
            }

            return false;
        }

        /// <summary>Start is only offered while stopped, stop only while running — no double starts.</summary>
        private void UpdateButtons()
        {
            bool starting = ServerHost.Starting;

            if (startButton is not null)
                startButton.Enabled = !starting && !lastUp;
            if (stopButton is not null)
                stopButton.Enabled = !starting && lastUp;
            if (exportButton is not null)
                exportButton.Enabled = !starting;
            if (importButton is not null)
                importButton.Enabled = !starting;
        }

        private void ApplyState((bool Tcp, bool Http, bool Bridge) state)
        {
            if (status is null)
                return;

            bool up = state.Tcp && state.Http;
            lastUp = up;
            UpdateButtons();

            // Android allows a single VpnService at a time: with no VPN transport the game bypasses the bridge
            // and quietly logs into the retail server, which is what "sometimes官方 sometimes本地" looked like.
            bool vpn = HasVpnTransport();

            string detail = ServerHost.Starting
                ? ServerHost.Status
                : up ? "客户端连 127.0.0.1:2335，登录走 8080" : "点「启动服务端」开始";

            status.Text = (up ? "服务端：运行中 ●" : "服务端：未运行 ○") + "\n" +
                          $"TCP {ServerHost.GamePort} {(state.Tcp ? "●" : "○")}    " +
                          $"HTTP {ServerHost.HttpPort} {(state.Http ? "●" : "○")}    " +
                          $"桥 {ClientBridge.Port} {(state.Bridge ? "●" : "○")}" + "\n" +
                          (vpn
                              ? "通道：VPN 已启用 ●（游戏走本地桥）"
                              : "通道：VPN 未启用 ○（游戏会直连官服，请打开 sing-box）") + "\n" +
                          detail;

            status.SetTextColor(up
                ? global::Android.Graphics.Color.ParseColor("#15803d")
                : global::Android.Graphics.Color.ParseColor("#374151"));
        }

        private Button Button(string text, EventHandler onClick)
        {
            var button = new Button(this) { Text = text };
            button.Click += onClick;
            return button;
        }

        private void StartServer()
        {
            var intent = new Intent(this, typeof(LocalServerService));
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
                StartForegroundService(intent);
            else
                StartService(intent);

            Refresh();
        }

        private void StopServer()
        {
            StopService(new Intent(this, typeof(LocalServerService)));
            Refresh();
        }
    }
}
