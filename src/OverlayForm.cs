using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace GSOverlay
{
    /// <summary>
    /// 无边框置顶悬浮浏览器。
    ///
    /// 外观原则：细边框 + 扁平工具条，尽量避免视觉噪音
    /// —— 不画描边、不画分隔线、按钮平时无底色（仅悬停时出现）。
    /// 4px 外框既是视觉边框，也是鼠标缩放热区。
    /// </summary>
    internal sealed class OverlayForm : Form
    {
        // ---- 配色 ----
        private static readonly Color Chrome = Color.FromArgb(22, 22, 28);     // 外框 + 工具条
        private static readonly Color Field = Color.FromArgb(38, 38, 48);      // 地址栏
        private static readonly Color Hover = Color.FromArgb(50, 50, 62);      // 悬停底色
        private static readonly Color TextColor = Color.FromArgb(236, 236, 242);
        private static readonly Color Muted = Color.FromArgb(140, 140, 152);

        // ---- 布局 ----
        private const int ToolbarH = 30;
        private const int Frame = 4;           // 缩放热区宽度

        // ---- 快捷键 ID ----
        private const int HK_SHOW = 1;
        private const int HK_PLAY = 2;
        private const int HK_UP = 3;
        private const int HK_DOWN = 4;
        private const int HK_MOVE = 5;

        // ---- WM_NCHITTEST 返回值 ----
        private const int HTCLIENT_ = 1;
        private const int HTCAPTION_ = 2;
        private const int HTLEFT_ = 10;
        private const int HTRIGHT_ = 11;
        private const int HTTOP_ = 12;
        private const int HTTOPLEFT_ = 13;
        private const int HTTOPRIGHT_ = 14;
        private const int HTBOTTOM_ = 15;
        private const int HTBOTTOMLEFT_ = 16;
        private const int HTBOTTOMRIGHT_ = 17;

        private readonly Settings _cfg;
        private readonly WebView2 _web = new WebView2();
        private readonly Panel _bar = new Panel();
        private readonly Panel _urlPanel = new Panel();
        private readonly TextBox _url = new TextBox();
        private readonly Label _drag = new Label();
        private readonly Label _back = new Label();
        private readonly Label _reload = new Label();
        private readonly Label _play = new Label();
        private readonly Label _spdDown = new Label();
        private readonly Label _spdLabel = new Label();
        private readonly Label _spdUp = new Label();
        private readonly Label _hide = new Label();
        private readonly Label _close = new Label();
        private readonly System.Windows.Forms.Timer _poll = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _moveTimer = new System.Windows.Forms.Timer();

        private readonly List<int[]> _pendingHotkeys = new List<int[]>();
        private readonly Dictionary<int, string> _hotkeyLabels = new Dictionary<int, string>();

        private bool _coreReady;
        private bool _pollBusy;
        private bool _firstRunShown;
        private bool _gameWasRunning;
        private bool _hotkeysOk;
        private double _speed = 1.0;
        private Point _savedLocation;

        private bool _moving;
        private Point _moveCursorStart;
        private Point _moveWinStart;
        private bool _dragging;
        private Point _dragCursor;
        private Point _dragWin;

        internal OverlayForm()
        {
            _cfg = Settings.Load();
            _speed = _cfg.Speed;

            Text = "GSBrowserOverlay";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Chrome;
            Padding = new Padding(Frame);
            MinimumSize = new Size(420, 260);
            KeyPreview = true;
            DoubleBuffered = true;

            Rectangle b = _cfg.Bounds;
            if (b.Width < 420 || b.Height < 260) b = new Rectangle(80, 80, 960, 560);
            Bounds = b;
            _savedLocation = b.Location;

            BuildToolbar();

            _web.Dock = DockStyle.None;
            _web.BackColor = Color.Black;
            Controls.Add(_web);
            Controls.Add(_bar);
            _web.Bounds = WebBounds();

            _poll.Interval = 1000;
            _poll.Tick += OnPollTick;

            _moveTimer.Interval = 20;
            _moveTimer.Tick += OnMoveTick;

            Resize += delegate { LayoutChildren(); };
            FormClosing += OnFormClosing;
            KeyDown += OnKeyDown;
        }

        // ================= 初始化 =================

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RegisterHotkeys();
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Native.DisablePowerThrottling();
            _gameWasRunning = GameRunning();
            // 被游戏拉起时不弹窗（只等快捷键）；用户手动双击（便携版）时显示窗口，确认程序跑起来了
            _firstRunShown = !_gameWasRunning;
            Location = new Point(-32000, -32000);   // 先挪到屏幕外建窗口，避免开机闪一下
            Show();
            LayoutChildren();
            Log.Write("悬浮窗启动，插件目录=" + AppPaths.PluginDir);
            WatchParentProcess();
            BeginInit();

            // 测试钩子：设置环境变量 GS_AUTOCLOSE=5 时，5 秒后自动关闭，用于验证退出清理流程
            string auto = Environment.GetEnvironmentVariable("GS_AUTOCLOSE");
            int sec;
            if (!string.IsNullOrEmpty(auto) && int.TryParse(auto, out sec) && sec > 0)
            {
                Log.Write("测试：将在 " + sec + " 秒后自动关闭");
                System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                t.Interval = sec * 1000;
                t.Tick += delegate { t.Stop(); t.Dispose(); Close(); };
                t.Start();
            }
        }

        private void RegisterHotkeys()
        {
            uint mod = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;
            _pendingHotkeys.Clear();
            _hotkeysOk = true;
            TryHotkey(HK_SHOW, _cfg.HotkeyShow, mod, "呼出/隐藏");
            TryHotkey(HK_PLAY, _cfg.HotkeyPlay, mod, "播放/暂停");
            TryHotkey(HK_UP, _cfg.HotkeySpeedUp, mod, "加速");
            TryHotkey(HK_DOWN, _cfg.HotkeySpeedDown, mod, "减速");
            TryHotkey(HK_MOVE, _cfg.HotkeyMove, mod, "移动窗口");
            if (!_hotkeysOk) StartHotkeyRetry();
        }

        private void TryHotkey(int id, int vk, uint mod, string label)
        {
            if (Native.RegisterHotKey(Handle, id, mod, (uint)vk)) return;
            _hotkeysOk = false;
            _hotkeyLabels[id] = label;
            _pendingHotkeys.Add(new int[] { id, vk });
            Log.Write("快捷键注册失败：" + label + "（VK=" + vk + "），3 秒后重试");
        }

        private void StartHotkeyRetry()
        {
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            t.Interval = 3000;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                uint mod = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT;
                List<int[]> still = new List<int[]>();
                foreach (int[] item in _pendingHotkeys)
                {
                    if (Native.RegisterHotKey(Handle, item[0], mod, (uint)item[1]))
                        Log.Write("快捷键重试成功：" + _hotkeyLabels[item[0]]);
                    else
                        still.Add(item);
                }
                _pendingHotkeys.Clear();
                _pendingHotkeys.AddRange(still);
                _hotkeysOk = _pendingHotkeys.Count == 0;
                if (!_hotkeysOk) Log.Write("仍有 " + _pendingHotkeys.Count + " 个快捷键被占用");
            };
            t.Start();
        }

        private async void BeginInit()
        {
            try
            {
                string dataDir = Path.Combine(AppPaths.DataDir, "WebView2");
                // 关键：游戏拿到焦点时，Chromium 会把"非活动窗口"当后台降频，导致视频卡顿。
                // 这里把各类节流全部关掉，让悬浮窗无论焦点在哪都全速渲染。
                string browserArgs = string.Join(" ", new string[]
                {
                    "--autoplay-policy=no-user-gesture-required",
                    "--disable-background-timer-throttling",
                    "--disable-backgrounding-occluded-windows",
                    "--disable-renderer-backgrounding",
                    "--disable-features=CalculateNativeWinOcclusion,IntensiveWakeUpThrottling,UseEcoQoSForBackgroundProcess",
                    "--disable-ipc-flooding-protection",
                    "--disable-gpu-compositing"
                });
                if (!string.IsNullOrEmpty(_cfg.ExtraArgs))
                {
                    browserArgs += " " + _cfg.ExtraArgs;
                    Log.Write("附加内核参数: " + _cfg.ExtraArgs);
                }
                CoreWebView2EnvironmentOptions opt = new CoreWebView2EnvironmentOptions(browserArgs);
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, dataDir, opt);
                await _web.EnsureCoreWebView2Async(env);

                CoreWebView2 core = _web.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.NavigationCompleted += OnNavigationCompleted;
                core.NewWindowRequested += OnNewWindowRequested;

                _coreReady = true;
                Log.Write("浏览器内核就绪：" + core.Environment.BrowserVersionString);

                // 帧率探针：每秒统计一次 requestAnimationFrame 次数，判断卡顿是"掉帧"还是"没卡"
                core.WebMessageReceived += OnWebMessage;
                try
                {
                    await core.AddScriptToExecuteOnDocumentCreatedAsync(@"
(function () {
  var n = 0, last = performance.now();
  function tick(t) {
    n++;
    if (t - last >= 5000) {
      try {
        window.chrome.webview.postMessage('fps:' + Math.round(n * 1000 / (t - last)));
        window.chrome.webview.postMessage('vis:' + document.visibilityState + ':' + document.hidden);
      } catch (e) { }
      n = 0; last = t;
    }
    requestAnimationFrame(tick);
  }
  requestAnimationFrame(tick);

  // 每 10 秒上报一次视频丢帧统计
  setInterval(function () {
    var v = document.querySelector('video');
    if (!v || v.paused || !v.getVideoPlaybackQuality) return;
    try {
      var q = v.getVideoPlaybackQuality();
      window.chrome.webview.postMessage('vq:' + q.droppedVideoFrames + '/' + q.totalVideoFrames);
    } catch (e) { }
  }, 10000);
})();");
                }
                catch { }

                // 定时把 WebView2 渲染进程优先级拉高（游戏在前台时系统会压低它）
                _memTimer.Interval = 10000;
                _memTimer.Tick += delegate
                {
                    try
                    {
                        var me = System.Diagnostics.Process.GetCurrentProcess();
                        long ws = me.WorkingSet64 / (1024 * 1024);
                        long priv = me.PrivateMemorySize64 / (1024 * 1024);
                        int handles = me.HandleCount;
                        Log.Write("内存 工作集=" + ws + "MB 私有=" + priv + "MB 句柄=" + handles);
                    }
                    catch { }
                };
                _memTimer.Start();

                _boostTimer.Interval = 2000;
                _boostTimer.Tick += delegate
                {
                    Native.KeepMemoryResident();
                    int n = Native.BoostRendererChildren();
                    if (n > 0 && !_boostLogged) { _boostLogged = true; Log.Write("已提升渲染进程优先级（" + n + " 个）"); }
                };
                _boostTimer.Start();
                Log.Write("配置目录=" + dataDir);
                try
                {
                    var cookies = await core.CookieManager.GetCookiesAsync("https://www.bilibili.com/");
                    Log.Write("bilibili cookie 数=" + cookies.Count);
                }
                catch (Exception ex) { Log.Write("读取 cookie 失败：" + ex.Message); }

                Navigate(_cfg.Url);
                Hide();
                Location = _savedLocation;
                if (_firstRunShown) ShowOverlay();
                _poll.Start();
            }
            catch (Exception ex)
            {
                Log.Error("初始化浏览器", ex);
                Hide();
                MessageBox.Show("浏览器内核初始化失败：\n" + ex.Message +
                                "\n\n请确认已安装 WebView2 运行时（Win11 默认自带）。",
                                "GSBrowserOverlay", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>原神是否在运行（按进程名判断，不依赖父进程关系，管理员权限下也适用）。</summary>
        private static bool GameRunning()
        {
            return Native.IsProcessRunning("YuanShen.exe", "GenshinImpact.exe", "YuanShen_global.exe");
        }

        /// <summary>
        /// 跟随游戏生命周期：
        ///   · 启动时游戏已在跑 → 等它退出后关闭
        ///   · 启动时游戏没跑   → 先等它出现，再等它退出后关闭
        /// 这样不管先开游戏还是先开悬浮窗，都能在关游戏后自动收掉。
        /// </summary>
        private void WatchParentProcess()
        {
            Thread t = new Thread(delegate ()
            {
                bool seen = _gameWasRunning;
                if (seen) Log.Write("游戏正在运行，关闭游戏时将自动退出");
                else Log.Write("等待游戏启动…");

                int waited = 0;
                while (!seen && waited < 3600)          // 最多等 1 小时
                {
                    Thread.Sleep(2000);
                    waited += 2;
                    seen = GameRunning();
                }
                if (!seen)
                {
                    Log.Write("一直没等到游戏，放弃跟随（悬浮窗保持运行）");
                    return;
                }
                Log.Write("检测到游戏，关闭游戏时将自动退出");

                while (true)
                {
                    Thread.Sleep(2000);
                    if (GameRunning()) continue;
                    Log.Write("游戏已退出，悬浮窗退出");
                    try { BeginInvoke(new Action(delegate { Close(); })); }
                    catch { }
                    return;
                }
            });
            t.IsBackground = true;
            t.Start();
        }
        // ================= 外观 =================

        private void BuildToolbar()
        {
            _bar.Dock = DockStyle.Top;
            _bar.Height = ToolbarH;
            _bar.BackColor = Chrome;

            _drag.Text = "⠿";
            _drag.Font = new Font("Segoe UI Symbol", 10f);
            _drag.ForeColor = Muted;
            _drag.TextAlign = ContentAlignment.MiddleCenter;
            _drag.Cursor = Cursors.SizeAll;
            AttachDrag(_drag);

            MakeButton(_back, "◀", delegate { GoBack(); });
            MakeButton(_reload, "⟳", delegate { Reload(); });
            MakeButton(_play, "▶", delegate { TogglePlay(); });
            MakeButton(_spdDown, "－", delegate { SetSpeed(_speed - 0.25); });
            MakeButton(_spdUp, "＋", delegate { SetSpeed(_speed + 0.25); });
            MakeButton(_hide, "▁", delegate { HideOverlay(); });
            MakeButton(_close, "✕", delegate { Close(); });

            _spdLabel.Text = "1.00×";
            _spdLabel.ForeColor = TextColor;
            _spdLabel.TextAlign = ContentAlignment.MiddleCenter;
            _spdLabel.BackColor = Color.Transparent;
            _spdLabel.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            _spdLabel.Cursor = Cursors.Hand;
            _spdLabel.Click += delegate { CycleSpeedPreset(); };
            AttachHover(_spdLabel);

            _urlPanel.BackColor = Field;
            _url.BorderStyle = BorderStyle.None;
            _url.BackColor = Field;
            _url.ForeColor = TextColor;
            _url.Font = new Font("Segoe UI", 9f);
            _url.KeyDown += OnUrlKeyDown;
            _urlPanel.Controls.Add(_url);

            AttachDrag(_bar);
            _bar.Controls.AddRange(new Control[]
            {
                _drag, _back, _reload, _urlPanel, _play, _spdDown, _spdLabel, _spdUp, _hide, _close
            });

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("显示 / 隐藏", null, delegate { ToggleOverlay(); });
            menu.Items.Add("播放 / 暂停", null, delegate { TogglePlay(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("把窗口移到屏幕中央", null, delegate { CenterOnScreen(); });
            menu.Items.Add("贴合 16:9（去掉视频黑边）", null, delegate { FitAspect(16.0 / 9.0); });

            ToolStripMenuItem sizes = new ToolStripMenuItem("窗口尺寸");
            sizes.DropDownItems.Add("小窗 640×360", null, delegate { SetWindowSize(640, 360); });
            sizes.DropDownItems.Add("中窗 960×540", null, delegate { SetWindowSize(960, 540); });
            sizes.DropDownItems.Add("大窗 1280×720", null, delegate { SetWindowSize(1280, 720); });
            sizes.DropDownItems.Add("铺满屏幕（留 40px 边）", null, delegate { FillScreen(); });
            menu.Items.Add(sizes);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem clearCache = new ToolStripMenuItem("退出时清理缓存（保留登录）");
            clearCache.CheckOnClick = true;
            clearCache.Checked = _cfg.ClearCacheOnExit;
            clearCache.Click += delegate
            {
                _cfg.ClearCacheOnExit = clearCache.Checked;
                _cfg.Save(new Rectangle(_savedLocation, Size));
                Log.Write("退出清理缓存=" + clearCache.Checked);
            };
            menu.Items.Add(clearCache);
            menu.Items.Add("清除登录状态（退出所有网站账号）", null, delegate { LogoutAll(); });

            ToolStripMenuItem compat = new ToolStripMenuItem("兼容渲染（软件合成，重启生效）");
            compat.CheckOnClick = true;
            compat.Checked = _cfg.SoftwareCompositing;
            compat.Click += delegate
            {
                _cfg.SoftwareCompositing = compat.Checked;
                _cfg.Save(new Rectangle(_savedLocation, Size));
                Log.Write("软件合成=" + compat.Checked);
                compat.Text = "兼容渲染（软件合成，重启生效）";
            };
            menu.Items.Add(compat);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { Close(); });
            _bar.ContextMenuStrip = menu;

            UpdateSpeedLabel();
        }

        private void MakeButton(Label l, string text, EventHandler onClick)
        {
            l.Text = text;
            l.ForeColor = TextColor;
            l.TextAlign = ContentAlignment.MiddleCenter;
            l.BackColor = Color.Transparent;
            l.Font = new Font("Segoe UI", 9f);
            l.Cursor = Cursors.Hand;
            l.Click += onClick;
            AttachHover(l);
        }

        /// <summary>悬停时才出现底色，平时保持干净（不加任何分隔线）。</summary>
        private void AttachHover(Label l)
        {
            l.MouseEnter += delegate { if (l.BackColor != Hover) l.BackColor = Hover; };
            l.MouseLeave += delegate { l.BackColor = Color.Transparent; };
        }

        private void AttachDrag(Control c)
        {
            c.MouseDown += OnBarMouseDown;
            c.MouseMove += OnBarMouseMove;
            c.MouseUp += OnBarMouseUp;
        }

        private void LayoutChildren()
        {
            if (_bar == null || _web == null) return;

            int h = ToolbarH;
            int y = 2;
            int bh = h - 4;
            int x = 2;                       // 坐标是相对工具条 _bar 的

            _drag.SetBounds(x, y, 24, bh); x += 26;
            _back.SetBounds(x, y, 24, bh); x += 26;
            _reload.SetBounds(x, y, 24, bh); x += 28;

            int right = _bar.Width - 2;
            _close.SetBounds(right - 24, y, 24, bh); right -= 26;
            _hide.SetBounds(right - 24, y, 24, bh); right -= 26;
            _spdUp.SetBounds(right - 22, y, 22, bh); right -= 24;
            _spdLabel.SetBounds(right - 46, y, 46, bh); right -= 48;
            _spdDown.SetBounds(right - 22, y, 22, bh); right -= 26;
            _play.SetBounds(right - 26, y, 26, bh); right -= 32;

            int fieldW = Math.Max(60, right - x);
            _urlPanel.SetBounds(x, y + 1, fieldW, bh - 2);
            _url.SetBounds(8, Math.Max(0, (_urlPanel.Height - _url.Height) / 2),
                           Math.Max(20, _urlPanel.Width - 14), _url.Height);

            _web.Bounds = WebBounds();
        }

        private Rectangle WebBounds()
        {
            int w = Math.Max(1, ClientSize.Width - Frame * 2);
            int h = Math.Max(1, ClientSize.Height - ToolbarH - Frame * 2);
            return new Rectangle(Frame, Frame + ToolbarH, w, h);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutChildren();
            if (Visible && WindowState == FormWindowState.Normal) _savedLocation = Location;
        }

        // ================= 窗口行为 =================

        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84;
            const int WM_HOTKEY = 0x312;

            if (m.Msg == WM_HOTKEY)
            {
                OnHotkey(m.WParam.ToInt32());
                return;
            }

            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if ((int)m.Result == HTCLIENT_)
                {
                    int lp = m.LParam.ToInt32();
                    Point p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                    int w = ClientSize.Width, h = ClientSize.Height;
                    bool left = p.X < Frame, right = p.X >= w - Frame;
                    bool top = p.Y < Frame, bottom = p.Y >= h - Frame;

                    if (top && left) m.Result = (IntPtr)HTTOPLEFT_;
                    else if (top && right) m.Result = (IntPtr)HTTOPRIGHT_;
                    else if (bottom && left) m.Result = (IntPtr)HTBOTTOMLEFT_;
                    else if (bottom && right) m.Result = (IntPtr)HTBOTTOMRIGHT_;
                    else if (left) m.Result = (IntPtr)HTLEFT_;
                    else if (right) m.Result = (IntPtr)HTRIGHT_;
                    else if (top) m.Result = (IntPtr)HTTOP_;
                    else if (bottom) m.Result = (IntPtr)HTBOTTOM_;
                    else if (p.Y <= Frame + ToolbarH)
                    {
                        Control c = GetChildAtPoint(p);
                        if (c == null || c == _bar) m.Result = (IntPtr)HTCAPTION_;
                    }
                }
                return;
            }

            base.WndProc(ref m);
        }

        private void OnHotkey(int id)
        {
            switch (id)
            {
                case HK_SHOW: ToggleOverlay(); break;
                case HK_PLAY: TogglePlay(); break;
                case HK_UP: SetSpeed(_speed + 0.25); break;
                case HK_DOWN: SetSpeed(_speed - 0.25); break;
                case HK_MOVE: ToggleMoveMode(); break;
            }
        }

        private void ShowOverlay()
        {
            try
            {
                if (!Visible)
                {
                    Location = ClampToScreen(_savedLocation);
                    _savedLocation = Location;
                    Show();
                }
                Native.ForceShow(Handle);
                TopMost = true;
                _web.Focus();
            }
            catch (Exception ex) { Log.Error("显示悬浮窗", ex); }
        }

        private void HideOverlay()
        {
            SaveState();
            Hide();
        }

        private void ToggleOverlay()
        {
            if (Visible) HideOverlay();
            else ShowOverlay();
        }

        private Point ClampToScreen(Point p)
        {
            Rectangle wa = Screen.FromPoint(p).Bounds;
            int x = Math.Max(wa.Left, Math.Min(p.X, wa.Right - Width));
            int y = Math.Max(wa.Top, Math.Min(p.Y, wa.Bottom - Height));
            return new Point(x, y);
        }

        private void CenterOnScreen()
        {
            Rectangle wa = Screen.FromControl(this).Bounds;
            Location = ClampToScreen(new Point(wa.Left + (wa.Width - Width) / 2,
                                               wa.Top + (wa.Height - Height) / 2));
            _savedLocation = Location;
        }

        private void SetWindowSize(int w, int h)
        {
            Size = new Size(w, h);
            Location = ClampToScreen(Location);
            _savedLocation = Location;
        }

        /// <summary>按视频比例贴合：宽不变，高度 = 宽 * 比例 + 工具条 + 边框，消掉上下黑边。</summary>
        private void FitAspect(double aspect)
        {
            int w = Width;
            int contentH = (int)Math.Round((w - Frame * 2) / aspect);
            int h = contentH + ToolbarH + Frame * 2;
            SetWindowSize(w, h);
        }

        private void FillScreen()
        {
            Rectangle wa = Screen.FromControl(this).Bounds;
            Size = new Size(Math.Max(420, wa.Width - 80), Math.Max(260, wa.Height - 80));
            CenterOnScreen();
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                if (_moving) EndMoveMode(); else HideOverlay();
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.L)
            {
                _url.Focus();
                _url.SelectAll();
                e.Handled = true;
            }
        }

        private void OnUrlKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _cfg.Url = _url.Text;
                Navigate(_url.Text);
                _web.Focus();
            }
        }

        private bool _shuttingDown;
        private readonly System.Windows.Forms.Timer _boostTimer = new System.Windows.Forms.Timer();
        private bool _boostLogged;
        private int _lastFps = -1;
        private int _lastDropped;
        private string _lastVis = "";
        private readonly System.Windows.Forms.Timer _memTimer = new System.Windows.Forms.Timer();

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            // 第一次关闭请求：先做异步善后（清缓存、让 cookie 落盘），完成后再真正关闭
            if (!_shuttingDown && _coreReady)
            {
                _shuttingDown = true;
                e.Cancel = true;
                ShutdownAsync();
                return;
            }
            SaveState();
            if (_hotkeysOk)
            {
                Native.UnregisterHotKey(Handle, HK_SHOW);
                Native.UnregisterHotKey(Handle, HK_PLAY);
                Native.UnregisterHotKey(Handle, HK_UP);
                Native.UnregisterHotKey(Handle, HK_DOWN);
                Native.UnregisterHotKey(Handle, HK_MOVE);
            }
            _poll.Stop();
            try { _boostTimer.Stop(); _boostTimer.Dispose(); } catch { }
            Log.Write("退出");
        }

        private void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                string m = e.TryGetWebMessageAsString();
                if (m == null) return;
                if (m.StartsWith("vq:"))
                {
                    string[] parts = m.Substring(3).Split('/');
                    int dropped, total;
                    if (parts.Length == 2 && int.TryParse(parts[0], out dropped) && int.TryParse(parts[1], out total))
                    {
                        int delta = dropped - _lastDropped;
                        _lastDropped = dropped;
                        Log.Write("视频丢帧 累计=" + dropped + " 总数=" + total + " 近10秒新增=" + (delta < 0 ? 0 : delta));
                    }
                    return;
                }
                if (m.StartsWith("vis:"))
                {
                    if (m != _lastVis) { _lastVis = m; Log.Write("页面状态 " + m.Substring(4)); }
                    return;
                }
                if (!m.StartsWith("fps:")) return;
                int fps;
                if (!int.TryParse(m.Substring(4), out fps)) return;
                // 只在帧率明显变化时记录，避免日志膨胀
                if (_lastFps < 0 || Math.Abs(fps - _lastFps) >= 5)
                {
                    Log.Write("渲染帧率=" + fps + " fps");
                    _lastFps = fps;
                }
            }
            catch { }
        }
        private async void ShutdownAsync()
        {
            try
            {
                if (_cfg.ClearCacheOnExit)
                {
                    Task clear = _web.CoreWebView2.Profile.ClearBrowsingDataAsync(
                        CoreWebView2BrowsingDataKinds.DiskCache |
                        CoreWebView2BrowsingDataKinds.CacheStorage);
                    await Task.WhenAny(clear, Task.Delay(4000));
                    Log.Write("已清理缓存（cookie / 登录状态保留）");
                }
            }
            catch (Exception ex) { Log.Error("清理缓存", ex); }

            try { _web.Dispose(); } catch { }    // 释放内核，确保 cookie 写回磁盘
            try { BeginInvoke(new Action(delegate { Close(); })); } catch { }
        }

        private async void LogoutAll()
        {
            if (!_coreReady) return;
            try
            {
                await _web.CoreWebView2.Profile.ClearBrowsingDataAsync(
                    CoreWebView2BrowsingDataKinds.Cookies |
                    CoreWebView2BrowsingDataKinds.AllDomStorage |
                    CoreWebView2BrowsingDataKinds.IndexedDb |
                    CoreWebView2BrowsingDataKinds.ServiceWorkers);
                Log.Write("已清除登录状态");
                Reload();
            }
            catch (Exception ex) { Log.Error("清除登录状态", ex); }
        }
        private void SaveState()
        {
            _cfg.Speed = _speed;
            _cfg.Save(new Rectangle(_savedLocation, Size));
        }

        // ================= 拖动 / 移动模式 =================

        private void OnBarMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            _dragging = true;
            _dragCursor = Cursor.Position;
            _dragWin = Location;
            Control c = sender as Control;
            if (c != null) c.Capture = true; else Capture = true;
        }

        private void OnBarMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            Point cur = Cursor.Position;
            Location = ClampToScreen(new Point(_dragWin.X + cur.X - _dragCursor.X,
                                               _dragWin.Y + cur.Y - _dragCursor.Y));
        }

        private void OnBarMouseUp(object sender, MouseEventArgs e)
        {
            if (!_dragging || e.Button != MouseButtons.Left) return;
            _dragging = false;
            Control c = sender as Control;
            if (c != null) c.Capture = false; else Capture = false;
            _savedLocation = Location;
        }

        private void ToggleMoveMode()
        {
            if (_moving) { EndMoveMode(); return; }
            if (!Visible) ShowOverlay();
            _moving = true;
            _moveCursorStart = Cursor.Position;
            _moveWinStart = Location;
            _drag.Text = "↔";
            _drag.ForeColor = Color.FromArgb(120, 170, 255);
            _moveTimer.Start();
            Log.Write("进入移动模式");
        }

        private void EndMoveMode()
        {
            if (!_moving) return;
            _moving = false;
            _moveTimer.Stop();
            _drag.Text = "⠿";
            _drag.ForeColor = Muted;
            _savedLocation = Location;
            Log.Write("结束移动模式，位置 " + Location.X + "," + Location.Y);
        }

        private void OnMoveTick(object sender, EventArgs e)
        {
            if (!_moving) return;
            Point cur = Cursor.Position;
            Location = ClampToScreen(new Point(_moveWinStart.X + cur.X - _moveCursorStart.X,
                                               _moveWinStart.Y + cur.Y - _moveCursorStart.Y));
            if ((Native.GetAsyncKeyState(0x01) & 0x8000) != 0) EndMoveMode();
        }

        // ================= 浏览与视频控制 =================

        private void Navigate(string url)
        {
            if (!_coreReady) return;
            url = (url ?? "").Trim();
            if (url.Length == 0) return;
            if (url.IndexOf("://") < 0) url = "https://" + url;
            try { _web.CoreWebView2.Navigate(url); }
            catch (Exception ex) { Log.Error("导航 " + url, ex); }
        }

        private void GoBack()
        {
            try { if (_coreReady && _web.CoreWebView2.CanGoBack) _web.CoreWebView2.GoBack(); }
            catch { }
        }

        private void Reload()
        {
            try { if (_coreReady) _web.CoreWebView2.Reload(); } catch { }
        }

        private void OnNewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            try { _web.CoreWebView2.Navigate(e.Uri); } catch { }
        }

        private async void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            try
            {
                _url.Text = _web.CoreWebView2.Source;
                if (!e.IsSuccess) Log.Write("页面加载失败：" + e.WebErrorStatus);
                await InjectBridgeAsync();
                await ApplySpeedAsync();
            }
            catch (Exception ex) { Log.Error("页面加载完成", ex); }
        }

        private async Task<bool> InjectBridgeAsync()
        {
            const string js =
                "(function(){" +
                "if(window.__gs){return 'exists';}" +
                "var want=1.0;" +
                "function vids(){return document.querySelectorAll('video');}" +
                "function pick(){var v=vids();return v.length?v[v.length-1]:null;}" +
                "window.__gs={" +
                "  setRate:function(r){want=r;vids().forEach(function(v){try{v.playbackRate=r;}catch(e){}});return String(want);}," +
                "  toggle:function(){var v=pick();if(!v){return 'none';}" +
                "    try{if(v.paused){v.play();return 'playing';}else{v.pause();return 'paused';}}catch(e){return 'error';}}," +
                "  status:function(){var v=pick();if(!v){return 'none';}" +
                "    return (v.paused?'paused':'playing')+'|'+v.playbackRate;}" +
                "};" +
                "document.addEventListener('ratechange',function(e){" +
                "  if(e&&e.target&&e.target.playbackRate&&Math.abs(e.target.playbackRate-want)>0.01){" +
                "    try{e.target.playbackRate=want;}catch(err){}}" +
                "},true);" +
                "return 'ok';})()";
            string r = await ExecAsync(js);
            return r != null;
        }

        private async Task<string> ExecAsync(string js)
        {
            if (!_coreReady || _shuttingDown) return null;   // 退出过程中不再访问内核
            try
            {
                string raw = await _web.CoreWebView2.ExecuteScriptAsync(js);
                return Unquote(raw);
            }
            catch (Exception ex)
            {
                Log.Error("执行脚本", ex);
                return null;
            }
        }

        private static string Unquote(string raw)
        {
            if (string.IsNullOrEmpty(raw) || raw == "null") return null;
            string s = raw;
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2);
            return s.Replace("\\\"", "\"").Replace("\\\\", "\\").Replace("\\n", "\n").Replace("\\r", "\r");
        }

        private async Task ApplySpeedAsync()
        {
            if (!_coreReady) return;
            await ExecAsync("(function(){if(!window.__gs){return 'no-bridge';}" +
                            "return window.__gs.setRate(" +
                            _speed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ");})()");
        }

        private async void TogglePlay()
        {
            if (!_coreReady) return;
            string r = await ExecAsync("(function(){if(!window.__gs){return 'no-bridge';}return window.__gs.toggle();})()");
            if (r == "paused") _play.Text = "▶";
            else if (r == "playing") _play.Text = "⏸";
        }

        private async void SetSpeed(double v)
        {
            if (v < 0.25) v = 0.25;
            if (v > 4.0) v = 4.0;
            _speed = Math.Round(v * 100) / 100;
            UpdateSpeedLabel();
            await ApplySpeedAsync();
        }

        private void CycleSpeedPreset()
        {
            double[] presets = { 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 2.5, 3.0 };
            double next = presets[0];
            for (int i = 0; i < presets.Length; i++)
            {
                if (presets[i] > _speed + 0.001) { next = presets[i]; break; }
            }
            SetSpeed(next);
        }

        private void UpdateSpeedLabel()
        {
            _spdLabel.Text = _speed.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "×";
        }

        private async void OnPollTick(object sender, EventArgs e)
        {
            if (_pollBusy || !_coreReady || !Visible) return;
            _pollBusy = true;
            try
            {
                string st = await ExecAsync("(function(){if(!window.__gs){return 'none';}return window.__gs.status();})()");
                if (!string.IsNullOrEmpty(st) && st.IndexOf('|') > 0)
                {
                    string[] parts = st.Split('|');
                    _play.Text = parts[0] == "paused" ? "▶" : "⏸";
                }
                else if (st == "none")
                {
                    _play.Text = "▶";
                }
            }
            finally { _pollBusy = false; }
        }
    }
}
