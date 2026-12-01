using System.Drawing.Drawing2D;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace changetime
{
    /// <summary>
    /// Tray icon and the logic that decides when to sync.
    /// </summary>
    public class TrayApp : ApplicationContext
    {
        private enum State { Working, Ok, Error }

        private static readonly string SettingsDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChangeTime");
        private static readonly string LocationModeFile = Path.Combine(SettingsDir, "use-ip-location");

        private readonly NotifyIcon _tray;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _startupItem;
        private readonly ToolStripMenuItem _capitalItem;
        private readonly System.Windows.Forms.Timer _periodicTimer;
        private readonly System.Windows.Forms.Timer _debounceTimer;
        private readonly SynchronizationContext _ui;
        private readonly SemaphoreSlim _syncLock = new(1, 1);
        private Icon? _currentIcon;

        public TrayApp()
        {
            _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

            _statusItem = new ToolStripMenuItem("Starting...") { Enabled = false };
            _capitalItem = new ToolStripMenuItem("Use capital city time zone", null, (_, _) => ToggleCapitalMode())
            {
                Checked = !File.Exists(LocationModeFile),
            };
            _startupItem = new ToolStripMenuItem("Run at startup", null, (_, _) => ToggleStartup());

            var menu = new ContextMenuStrip();
            menu.Items.Add(_statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Sync now", null, async (_, _) => await SyncAsync(showBalloon: true));
            menu.Items.Add(_capitalItem);
            menu.Items.Add(_startupItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Exit", null, (_, _) => ExitThread());
            menu.Opening += (_, _) => _startupItem.Checked = StartupManager.IsEnabled();

            _tray = new NotifyIcon
            {
                ContextMenuStrip = menu,
                Visible = true,
                Text = "ChangeTime",
            };
            _tray.DoubleClick += async (_, _) => await SyncAsync(showBalloon: true);
            SetState(State.Working, "Starting...");

            // First run: register for startup automatically.
            try
            {
                if (!Directory.Exists(SettingsDir))
                {
                    Directory.CreateDirectory(SettingsDir);
                    StartupManager.Enable();
                }
            }
            catch { /* user can enable it from the menu */ }

            // Re-sync every hour, when the network changes and after waking from sleep.
            _periodicTimer = new System.Windows.Forms.Timer { Interval = (int)TimeSpan.FromHours(1).TotalMilliseconds };
            _periodicTimer.Tick += async (_, _) => await SyncAsync(showBalloon: false);
            _periodicTimer.Start();

            _debounceTimer = new System.Windows.Forms.Timer { Interval = 10_000 };
            _debounceTimer.Tick += async (_, _) =>
            {
                _debounceTimer.Stop();
                await SyncAsync(showBalloon: false);
            };
            NetworkChange.NetworkAddressChanged += (_, _) => _ui.Post(_ => RestartDebounce(), null);
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            _ = StartupSyncAsync();
        }

        /// <summary>At logon the network may not be up yet, so retry for a few minutes.</summary>
        private async Task StartupSyncAsync()
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                if (await SyncAsync(showBalloon: false)) return;
                await Task.Delay(TimeSpan.FromSeconds(15));
            }
        }

        private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
                _ui.Post(_ => RestartDebounce(), null);
        }

        private void RestartDebounce()
        {
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }

        private async Task<bool> SyncAsync(bool showBalloon)
        {
            if (!await _syncLock.WaitAsync(0)) return false; // already syncing
            try
            {
                SetState(State.Working, "Looking up location...");

                var geo = await GeoLocator.LookupAsync(_capitalItem.Checked);
                string windowsZone = TimeSync.ApplyTimeZone(geo.IanaTimeZone);
                var offset = await TimeSync.SyncClockAsync();

                string place = geo.Capital != "?" ? $"{geo.Country} ({geo.Capital})" : geo.Country;
                string summary =
                    $"{place}\n{windowsZone}\n" +
                    $"Clock corrected by {offset.TotalSeconds:+0.0;-0.0;0}s\n" +
                    $"Synced {DateTime.Now:HH:mm}  (IP {geo.Ip})";

                SetState(State.Ok, summary);
                if (showBalloon)
                    _tray.ShowBalloonTip(4000, "Time updated", summary, ToolTipIcon.Info);
                return true;
            }
            catch (Exception ex)
            {
                SetState(State.Error, "Error: " + ex.Message);
                if (showBalloon)
                    _tray.ShowBalloonTip(4000, "ChangeTime failed", ex.Message, ToolTipIcon.Error);
                return false;
            }
            finally
            {
                _syncLock.Release();
            }
        }

        private void ToggleCapitalMode()
        {
            _capitalItem.Checked = !_capitalItem.Checked;
            Directory.CreateDirectory(SettingsDir);
            if (_capitalItem.Checked) File.Delete(LocationModeFile);
            else File.WriteAllText(LocationModeFile, "");
            _ = SyncAsync(showBalloon: true);
        }

        private void ToggleStartup()
        {
            try
            {
                if (StartupManager.IsEnabled()) StartupManager.Disable();
                else StartupManager.Enable();
                _startupItem.Checked = StartupManager.IsEnabled();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "ChangeTime", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SetState(State state, string status)
        {
            _statusItem.Text = status.Split('\n')[0];
            _statusItem.ToolTipText = status;

            // NotifyIcon tooltip is limited to 127 characters.
            string tip = "ChangeTime\n" + status;
            _tray.Text = tip.Length > 127 ? tip[..127] : tip;

            var old = _currentIcon;
            _currentIcon = CreateClockIcon(state switch
            {
                State.Ok => Color.FromArgb(46, 160, 67),
                State.Error => Color.FromArgb(218, 54, 51),
                _ => Color.FromArgb(210, 153, 34),
            });
            _tray.Icon = _currentIcon;
            if (old != null) DestroyIconHandle(old);
        }

        /// <summary>Draws a small clock icon: green = synced, amber = working, red = error.</summary>
        private static Icon CreateClockIcon(Color color)
        {
            using var bmp = new Bitmap(32, 32);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using var fill = new SolidBrush(color);
                using var rim = new Pen(Color.White, 2.5f);
                using var hands = new Pen(Color.White, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.FillEllipse(fill, 1, 1, 30, 30);
                g.DrawEllipse(rim, 2.5f, 2.5f, 27, 27);
                g.DrawLine(hands, 16, 16, 16, 7);   // minute hand
                g.DrawLine(hands, 16, 16, 22, 19);  // hour hand
            }
            return Icon.FromHandle(bmp.GetHicon());
        }

        private static void DestroyIconHandle(Icon icon)
        {
            DestroyIcon(icon.Handle);
            icon.Dispose();
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        protected override void ExitThreadCore()
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _periodicTimer.Stop();
            _debounceTimer.Stop();
            _tray.Visible = false;
            _tray.Dispose();
            if (_currentIcon != null) DestroyIconHandle(_currentIcon);
            base.ExitThreadCore();
        }
    }
}
