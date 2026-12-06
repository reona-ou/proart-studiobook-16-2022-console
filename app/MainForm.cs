using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AsusFanStudio;

internal sealed class MainForm : Form
{
    readonly Engine _engine = new();
    readonly System.Windows.Forms.Timer _timer = new();
    readonly ToolTip _toolTip = new() { AutoPopDelay = 12000, InitialDelay = 400, ReshowDelay = 200 };

    M3Theme _theme;
    bool _allowShow;
    bool _syncing;
    bool _reallyExit;
    bool _dirty;
    bool _polling;
    bool _layoutBusy;

    // 顶部提示与状态条（Client 内）
    readonly Panel _headerStrip = new();
    readonly Label _headerTitle = new();
    readonly M3Chip _titleDirtyBadge = new();

    // 滚动主容器
    readonly Panel _mainScroll = new();
    readonly Panel _mainContent = new();

    // 卡 1：Hero 实时监测 + 一键切档
    readonly M3Card _heroCard = new();
    readonly Label _cpuTitle = new(), _cpuText = new(), _cpuLoadText = new();
    readonly Label _gpuTitle = new(), _gpuText = new(), _gpuPowerText = new();
    readonly Label _fanLabel = new(), _fanText = new(), _fanSubText = new();
    readonly Label _modeTitle = new();
    readonly M3Chip _modeChip = new();
    readonly Panel _heroDivider = new();
    readonly Label _gearTitle = new(), _gearShortcut = new();
    readonly M3Button _gearQuiet = new(), _gearBalanced = new(), _gearTurbo = new();

    // 卡 2：温度区间编辑器
    readonly M3Card _bandCard = new();
    readonly Label _cpuBandTitle = new(), _legendCpu = new();
    BandEditor _cpuBand;
    readonly Panel _gpuBandDivider = new();
    readonly Label _gpuBandTitle = new(), _gpuBandSub = new(), _legendGpu = new();
    BandEditor _gpuBand;

    // 卡 3：策略与数值设定
    readonly M3Card _strategyCard = new();
    readonly Label _strategyTitle = new();
    readonly M3Chip _dirtyHint = new();
    readonly Label _autoLbl = new(), _turboLbl = new(), _gpuLbl = new(), _acLbl = new(), _bootLbl = new(), _bootHint = new();
    readonly M3Switch _autoSwitch = new(), _turboSwitch = new(), _gpuSwitch = new(), _acSwitch = new(), _bootSwitch = new();
    readonly Panel _strategyDivider = new();
    readonly Label _gpuEngageLbl = new(), _confirmUpLbl = new(), _confirmDownLbl = new(), _dwellLbl = new();
    readonly M3NumberBox _gpuEngageBox = new(), _confirmUpBox = new(), _confirmDownBox = new(), _dwellBox = new();
    readonly Label _strategyTip = new();
    readonly M3Button _saveBtn = new(), _resetBtn = new(), _discardBtn = new();

    // 卡 4：临时全速
    readonly M3Card _timedCard = new();
    readonly Label _timedTitle = new();
    readonly M3Chip _countdownBadge = new();
    readonly M3Button _quick30 = new(), _quick60 = new(), _quick120 = new(), _quick300 = new();
    readonly Label _timedBoxLbl = new();
    readonly M3NumberBox _timedBox = new();
    readonly M3Button _startTimedBtn = new(), _cancelTimedBtn = new();
    readonly Label _timedHintText = new();

    // 卡 5：本机配置
    readonly M3Card _hardwareCard = new();
    readonly Label _hardwareTitle = new();
    readonly List<(Label k, Label v)> _hwRows = new();

    // 底部常驻状态栏
    readonly Panel _footerPanel = new();
    readonly M3Dot _statusDot = new();
    readonly Label _statusText = new();
    readonly Label _batteryText = new();
    readonly M3Button _exitBtn = new();

    // Win32 托盘与热键
    IntPtr _trayWnd = IntPtr.Zero;
    IntPtr _hIcon = IntPtr.Zero;
    IntPtr _iconSmall = IntPtr.Zero, _iconBig = IntPtr.Zero;
    uint _wmTaskbarCreated;
    bool _trayAdded;
    bool _promoted;
    string _trayError;
    string _lastTip;
    WndProcDelegate _wndProcKeepAlive;

    public event EventHandler ExitRequested;

    public MainForm(bool startInTray)
    {
        Hardware.Probe();
        _allowShow = !startInTray;
        _theme = M3Theme.Current(Palette.IsSystemDark());

        Text = "ProArt Studiobook 16（H7600ZM）性能控制台";
        Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
        DoubleBuffered = true;
        KeyPreview = false;

        string[] ca = Environment.GetCommandLineArgs();
        for (int i = 0; i < ca.Length - 1; i++)
        {
            if (string.Equals(ca[i], "--timed", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(ca[i + 1], out int sec))
            {
                _engine.StartTimed(Math.Clamp(sec, 10, 900));
                break;
            }
        }

        BuildControls();
        SizeAndPlaceWindow();
        ApplyTheme();

        _cpuBand.Rebuild();
        _gpuBand?.Rebuild();
        ApplyGpuPresence();
        ShowHardware();
        SyncSwitches();
        RefreshNumericBoxes();
        SetDirty(false);
        LayoutContent();

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _timer.Interval = 2000;
        _timer.Tick += (_, _) => Poll();
        _timer.Start();
        Poll();
    }

    protected override void SetVisibleCore(bool value)
    {
        if (!_allowShow && value) value = false;
        base.SetVisibleCore(value);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetWindowIcon();
        ApplyDwmChrome();
        if (_trayWnd == IntPtr.Zero) BeginInvoke(InitTray);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized) return;
        LayoutContent();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyDwmChrome();
        LayoutContent();
        _cpuBand?.Rebuild();
        _gpuBand?.Rebuild();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_reallyExit && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            RememberWindow();
            Config.Save();
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try
        {
            BeginInvoke(() =>
            {
                bool dark = Palette.IsSystemDark();
                if (_theme.Dark == dark) return;
                _theme = M3Theme.Current(dark);
                ApplyTheme();
                ApplyDwmChrome();
            });
        }
        catch { }
    }

    void ApplyDwmChrome()
    {
        try
        {
            int dark = _theme.Dark ? 1 : 0;
            DwmSetWindowAttribute(Handle, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, ref dark, sizeof(int));
            int corner = 2 /*DWMWCP_ROUND*/;
            DwmSetWindowAttribute(Handle, 33 /*DWMWA_WINDOW_CORNER_PREFERENCE*/, ref corner, sizeof(int));
        }
        catch { }
    }

    void BuildControls()
    {
        // Header strip（展示简洁 M3 副标 + 未保存徽章，兼容原有 TitleDirtyBadge）
        _headerTitle.Text = "ProArt Studiobook 16 温控面板";
        _headerTitle.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        _headerTitle.AutoSize = true;

        _titleDirtyBadge.Text = "未保存改动";
        _titleDirtyBadge.AccessibleName = "未保存改动";
        _titleDirtyBadge.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        _titleDirtyBadge.HorizontalPadDp = 10;
        _titleDirtyBadge.Visible = false;
        _headerStrip.Controls.AddRange(new Control[] { _headerTitle, _titleDirtyBadge });
        Controls.Add(_headerStrip);

        // 主滚动容器
        _mainScroll.AutoScroll = true;
        _mainScroll.Controls.Add(_mainContent);
        Controls.Add(_mainScroll);

        // --- 卡 1: Hero ---
        _cpuTitle.Text = "CPU 温度";
        _cpuTitle.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
        _cpuText.Text = "--";
        _cpuText.Font = new Font("Microsoft YaHei UI", 19f, FontStyle.Bold);
        _cpuLoadText.Text = "占用 --";
        _cpuLoadText.Font = new Font("Microsoft YaHei UI", 9.25f, FontStyle.Regular);

        _gpuTitle.Text = "GPU 温度";
        _gpuTitle.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
        _gpuText.Text = "--";
        _gpuText.Font = new Font("Microsoft YaHei UI", 19f, FontStyle.Bold);
        _gpuPowerText.Text = "功耗 --";
        _gpuPowerText.Font = new Font("Microsoft YaHei UI", 9.25f, FontStyle.Regular);

        _fanLabel.Text = "风扇转速（CPU / GPU）";
        _fanLabel.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
        _fanText.Text = "--";
        _fanText.Font = new Font("Microsoft YaHei UI", 17f, FontStyle.Bold);
        _fanSubText.Text = "ATKACPI EC";
        _fanSubText.Font = new Font("Microsoft YaHei UI", 9.25f, FontStyle.Regular);

        _modeTitle.Text = "当前档位";
        _modeTitle.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
        _modeChip.Text = "--";
        _modeChip.AccessibleName = "--";
        _modeChip.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
        _modeChip.HorizontalPadDp = 16;

        _gearTitle.Text = "一键切档";
        _gearTitle.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        _gearShortcut.Text = "Ctrl+Alt+1/2/3";
        _gearShortcut.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);

        _gearQuiet.Text = "安静"; _gearQuiet.AccessibleName = "安静"; _gearQuiet.Kind = M3ButtonKind.Tonal;
        _gearQuiet.Click += (_, _) => _engine.ManualSet(1);
        _gearBalanced.Text = "高效"; _gearBalanced.AccessibleName = "高效"; _gearBalanced.Kind = M3ButtonKind.Tonal;
        _gearBalanced.Click += (_, _) => _engine.ManualSet(2);
        _gearTurbo.Text = "全速"; _gearTurbo.AccessibleName = "全速"; _gearTurbo.Kind = M3ButtonKind.Tonal;
        _gearTurbo.Click += (_, _) => _engine.ManualSet(3);

        _heroCard.Controls.AddRange(new Control[]
        {
            _cpuTitle, _cpuText, _cpuLoadText,
            _gpuTitle, _gpuText, _gpuPowerText,
            _fanLabel, _fanText, _fanSubText,
            _modeTitle, _modeChip,
            _heroDivider,
            _gearTitle, _gearShortcut, _gearQuiet, _gearBalanced, _gearTurbo
        });
        _mainContent.Controls.Add(_heroCard);

        // --- 卡 2: 温度区间 ---
        string[] names = { "安静进入", "安静退出", "全速退出", "全速进入" };
        _cpuBandTitle.Text = "CPU 切换温度区间";
        _cpuBandTitle.Font = new Font("Microsoft YaHei UI", 10.75f, FontStyle.Bold);
        _legendCpu.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
        _cpuBand = new BandEditor(_legendCpu,
            () => new[] { Config.QuietEnter, Config.QuietExit, Config.TurboExit, Config.TurboEnter },
            new Action<int>[]
            {
                v => Config.QuietEnter = v, v => Config.QuietExit = v,
                v => Config.TurboExit = v, v => Config.TurboEnter = v
            },
            names, MarkDirty);

        _gpuBandTitle.Text = "GPU 切换温度区间";
        _gpuBandTitle.Font = new Font("Microsoft YaHei UI", 10.75f, FontStyle.Bold);
        _gpuBandSub.Text = "达纳入阈值后参与，否则仅按 CPU";
        _gpuBandSub.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
        _legendGpu.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
        _gpuBand = new BandEditor(_legendGpu,
            () => new[] { Config.GpuQuietEnter, Config.GpuQuietExit, Config.GpuTurboExit, Config.GpuTurboEnter },
            new Action<int>[]
            {
                v => Config.GpuQuietEnter = v, v => Config.GpuQuietExit = v,
                v => Config.GpuTurboExit = v, v => Config.GpuTurboEnter = v
            },
            names, MarkDirty);

        _bandCard.Controls.AddRange(new Control[]
        {
            _cpuBandTitle, _legendCpu, _cpuBand,
            _gpuBandDivider, _gpuBandTitle, _gpuBandSub, _legendGpu, _gpuBand
        });
        _mainContent.Controls.Add(_bandCard);

        // --- 卡 3: 策略与数值设定 ---
        _strategyTitle.Text = "策略与数值设定";
        _strategyTitle.Font = new Font("Microsoft YaHei UI", 10.75f, FontStyle.Bold);
        _dirtyHint.Text = "改动需点保存生效";
        _dirtyHint.AccessibleName = "改动需点保存生效";
        _dirtyHint.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        _dirtyHint.HorizontalPadDp = 10;
        _dirtyHint.Visible = false;

        SetupSwitchRow(_autoLbl, _autoSwitch, "启用自动切档", (_, _) =>
        {
            if (_syncing) return;
            Config.AutoEnabled = _autoSwitch.Checked;
            Config.Save();
        });
        SetupSwitchRow(_turboLbl, _turboSwitch, "允许自动进入全速档", (_, _) =>
        {
            if (_syncing) return;
            Config.AllowTurbo = _turboSwitch.Checked;
            Config.Save();
            _cpuBand.Rebuild();
            _gpuBand?.Rebuild();
        });
        SetupSwitchRow(_gpuLbl, _gpuSwitch, "启用 GPU 独立判断", (_, _) =>
        {
            if (_syncing) return;
            Config.UseGpu = _gpuSwitch.Checked;
            Config.Save();
        });
        SetupSwitchRow(_acLbl, _acSwitch, "仅接电源时允许升档", (_, _) =>
        {
            if (_syncing) return;
            Config.OnlyOnAc = _acSwitch.Checked;
            Config.Save();
        });
        SetupSwitchRow(_bootLbl, _bootSwitch, "开机自动运行", (_, _) =>
        {
            if (_syncing) return;
            try { Autostart.Set(_bootSwitch.Checked); }
            catch
            {
                _syncing = true;
                _bootSwitch.Checked = false;
                _syncing = false;
            }
        });
        _bootHint.Text = "开机后自动缩到右下角托盘";
        _bootHint.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);

        SetupNum(_gpuEngageLbl, _gpuEngageBox, "GPU 纳入 °C", 30, 95, 1, v => Config.GpuEngageC = v);
        SetupNum(_confirmUpLbl, _confirmUpBox, "升档确认 秒", 0, 300, 1, v => Config.ConfirmUpSec = v);
        SetupNum(_confirmDownLbl, _confirmDownBox, "降档确认 秒", 0, 600, 5, v => Config.ConfirmDownSec = v);
        SetupNum(_dwellLbl, _dwellBox, "最小停留 秒", 0, 600, 5, v => Config.MinDwellSec = v);

        _strategyTip.Text = "提示：拖拽上方色条把手可调整阈值；相邻把手自动保留 ≥1°C 间距，防止临界点反复切换。";
        _strategyTip.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);

        _saveBtn.Text = "保存设定"; _saveBtn.AccessibleName = "保存设定"; _saveBtn.Kind = M3ButtonKind.Filled;
        _saveBtn.Click += Save_Click;
        _resetBtn.Text = "还原默认"; _resetBtn.AccessibleName = "还原默认"; _resetBtn.Kind = M3ButtonKind.Tonal;
        _resetBtn.Click += ResetDefaults;
        _discardBtn.Text = "放弃未保存改动"; _discardBtn.AccessibleName = "放弃未保存改动"; _discardBtn.Kind = M3ButtonKind.Outlined;
        _discardBtn.Enabled = false;
        _discardBtn.Click += Discard_Click;

        _strategyCard.Controls.AddRange(new Control[]
        {
            _strategyTitle, _dirtyHint,
            _autoLbl, _autoSwitch, _turboLbl, _turboSwitch,
            _gpuLbl, _gpuSwitch, _acLbl, _acSwitch,
            _bootLbl, _bootHint, _bootSwitch,
            _strategyDivider,
            _gpuEngageLbl, _gpuEngageBox, _confirmUpLbl, _confirmUpBox,
            _confirmDownLbl, _confirmDownBox, _dwellLbl, _dwellBox,
            _strategyTip, _saveBtn, _resetBtn, _discardBtn
        });
        _mainContent.Controls.Add(_strategyCard);

        // --- 卡 4: 临时全速 ---
        _timedTitle.Text = "临时全速（快速降温）";
        _timedTitle.Font = new Font("Microsoft YaHei UI", 10.75f, FontStyle.Bold);
        _countdownBadge.Text = "未启用";
        _countdownBadge.AccessibleName = "未启用";
        _countdownBadge.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Bold);
        _countdownBadge.HorizontalPadDp = 10;

        SetupQuick(_quick30, "30s", 30);
        SetupQuick(_quick60, "60s", 60);
        SetupQuick(_quick120, "2min", 120);
        SetupQuick(_quick300, "5min", 300);

        SetupNum(_timedBoxLbl, _timedBox, "自定义时长 秒", 10, 3600, 30, v => Config.TimedTurboSec = v);
        _startTimedBtn.Text = "开始全速"; _startTimedBtn.AccessibleName = "开始全速"; _startTimedBtn.Kind = M3ButtonKind.Filled;
        _startTimedBtn.Click += (_, _) => _engine.StartTimed(Config.TimedTurboSec);
        _cancelTimedBtn.Text = "取消"; _cancelTimedBtn.AccessibleName = "取消"; _cancelTimedBtn.Kind = M3ButtonKind.Outlined;
        _cancelTimedBtn.Click += (_, _) => _engine.CancelTimed();

        _timedHintText.Text = "到期或点取消后立即回落当前温控档位，跳过降档确认与最小停留。";
        _timedHintText.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);

        _timedCard.Controls.AddRange(new Control[]
        {
            _timedTitle, _countdownBadge,
            _quick30, _quick60, _quick120, _quick300,
            _timedBoxLbl, _timedBox, _startTimedBtn, _cancelTimedBtn,
            _timedHintText
        });
        _mainContent.Controls.Add(_timedCard);

        // --- 卡 5: 本机配置 ---
        _hardwareTitle.Text = "本机配置";
        _hardwareTitle.Font = new Font("Microsoft YaHei UI", 10.75f, FontStyle.Bold);
        _hardwareCard.Controls.Add(_hardwareTitle);
        _mainContent.Controls.Add(_hardwareCard);

        // --- 底部状态栏 ---
        _footerPanel.Dock = DockStyle.Bottom;
        _footerPanel.Paint += (_, e) =>
        {
            using var pen = new Pen(_theme.OutlineVariant, 1f);
            e.Graphics.DrawLine(pen, 0, 0, _footerPanel.Width, 0);
        };
        _statusText.Text = "初始化…";
        _statusText.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
        _statusText.AutoEllipsis = true;
        _batteryText.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
        _batteryText.TextAlign = ContentAlignment.MiddleRight;
        _exitBtn.Text = "退出程序"; _exitBtn.AccessibleName = "退出程序"; _exitBtn.Kind = M3ButtonKind.Outlined;
        _exitBtn.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Bold);
        _exitBtn.Click += (_, _) => ExitAppNow();

        _footerPanel.Controls.AddRange(new Control[] { _statusDot, _statusText, _batteryText, _exitBtn });
        Controls.Add(_footerPanel);
    }

    void SetupSwitchRow(Label lbl, M3Switch sw, string text, EventHandler onChecked)
    {
        lbl.Text = text;
        lbl.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
        sw.AccessibleName = text;
        sw.CheckedChanged += onChecked;
    }

    void SetupNum(Label lbl, M3NumberBox box, string header, int min, int max, int step, Action<int> setter)
    {
        lbl.Text = header;
        lbl.Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular);
        box.Minimum = min;
        box.Maximum = max;
        box.Step = step;
        box.SetAccessibleName(header);
        box.ValueChanged += (_, _) =>
        {
            if (_syncing) return;
            setter(box.Value);
            MarkDirty();
        };
    }

    void SetupQuick(M3Button btn, string text, int sec)
    {
        btn.Text = text;
        btn.AccessibleName = text;
        btn.Kind = M3ButtonKind.Tonal;
        btn.Click += (_, _) => Start(sec);
    }

    void ApplyTheme()
    {
        var t = _theme;
        BackColor = t.Surface;
        ForeColor = t.OnSurface;
        _headerStrip.BackColor = t.Surface;
        _mainScroll.BackColor = t.Surface;
        _mainContent.BackColor = t.Surface;
        _footerPanel.BackColor = t.SurfaceContainerLow;

        _headerTitle.ForeColor = t.OnSurface;
        _titleDirtyBadge.SetColors(t.WarnBg, t.WarnFg);
        _dirtyHint.SetColors(t.WarnBg, t.WarnFg);

        ApplyThemeRecursive(this, t);

        _cpuTitle.ForeColor = t.OnSurfaceVariant;
        _cpuLoadText.ForeColor = t.OnSurfaceVariant;
        _gpuTitle.ForeColor = t.OnSurfaceVariant;
        _gpuPowerText.ForeColor = t.OnSurfaceVariant;
        _fanLabel.ForeColor = t.OnSurfaceVariant;
        _fanSubText.ForeColor = t.OnSurfaceVariant;
        _modeTitle.ForeColor = t.OnSurfaceVariant;
        _gearShortcut.ForeColor = t.OnSurfaceVariant;
        _heroDivider.BackColor = t.OutlineVariant;

        _legendCpu.ForeColor = t.OnSurfaceVariant;
        _gpuBandDivider.BackColor = t.OutlineVariant;
        _gpuBandSub.ForeColor = t.OnSurfaceVariant;
        _legendGpu.ForeColor = t.OnSurfaceVariant;

        _bootHint.ForeColor = t.OnSurfaceVariant;
        _strategyDivider.BackColor = t.OutlineVariant;
        _gpuEngageLbl.ForeColor = t.OnSurfaceVariant;
        _confirmUpLbl.ForeColor = t.OnSurfaceVariant;
        _confirmDownLbl.ForeColor = t.OnSurfaceVariant;
        _dwellLbl.ForeColor = t.OnSurfaceVariant;
        _strategyTip.ForeColor = t.OnSurfaceVariant;

        _timedBoxLbl.ForeColor = t.OnSurfaceVariant;
        _timedHintText.ForeColor = t.OnSurfaceVariant;

        foreach (var (k, v) in _hwRows)
        {
            k.ForeColor = t.OnSurfaceVariant;
            v.ForeColor = t.OnSurface;
        }

        _statusText.ForeColor = t.OnSurface;
        _batteryText.ForeColor = t.OnSurfaceVariant;
        if (!_engine.Forced) _countdownBadge.SetColors(t.SurfaceContainerHigh, t.OnSurfaceVariant);
    }

    static void ApplyThemeRecursive(Control root, M3Theme theme)
    {
        foreach (Control c in root.Controls)
        {
            if (c is IM3Themeable th) th.ApplyTheme(theme);
            if (c is Label l) l.ForeColor = theme.OnSurface;
            if (c.HasChildren) ApplyThemeRecursive(c, theme);
        }
    }

    void LayoutContent()
    {
        if (_layoutBusy || ClientSize.Width < 120 || ClientSize.Height < 120) return;
        _layoutBusy = true;
        try
        {
            float s = M3Draw.Scale(this);
            int Dip(float dp) => (int)Math.Round(dp * s);

            SuspendLayout();
            _mainContent.SuspendLayout();

            int cw = ClientSize.Width;
            double wDip = cw / s;
            int bucket = wDip < 640 ? 0 : (wDip < 1000 ? 1 : (wDip < 1560 ? 2 : 3));

            // 1. 顶部条
            int padX = bucket == 0 ? Dip(12) : (bucket == 3 ? Dip(24) : Dip(18));
            int headerH = Dip(34);
            _headerStrip.SetBounds(0, 0, cw, headerH);
            _headerTitle.Location = new Point(padX, (headerH - _headerTitle.Height) / 2);
            _titleDirtyBadge.Height = Dip(24);
            _titleDirtyBadge.FitWidth();
            _titleDirtyBadge.Location = new Point(cw - padX - _titleDirtyBadge.Width, (headerH - _titleDirtyBadge.Height) / 2);

            // 2. 底部状态栏
            int footerPadY = Dip(7);
            _exitBtn.Size = new Size(Dip(86), Dip(28));
            int footerH = bucket == 0 ? Dip(56) : Dip(40);
            _footerPanel.Height = footerH;
            _footerPanel.Invalidate();
            _statusDot.Size = new Size(Dip(9), Dip(9));
            _exitBtn.Location = new Point(cw - padX - _exitBtn.Width, (bucket == 0 ? footerPadY : (footerH - _exitBtn.Height) / 2));
            if (bucket == 0)
            {
                _statusDot.Location = new Point(padX, footerPadY + Dip(9));
                _statusText.SetBounds(padX + Dip(16), footerPadY + Dip(3), Math.Max(60, _exitBtn.Left - padX - Dip(24)), Dip(20));
                _batteryText.TextAlign = ContentAlignment.MiddleLeft;
                _batteryText.SetBounds(padX, footerPadY + Dip(25), Math.Max(80, cw - padX * 2), Dip(20));
            }
            else
            {
                int battW = Dip(240);
                _statusDot.Location = new Point(padX, (footerH - _statusDot.Height) / 2);
                _batteryText.TextAlign = ContentAlignment.MiddleRight;
                _batteryText.SetBounds(_exitBtn.Left - Dip(12) - battW, (footerH - Dip(22)) / 2, battW, Dip(22));
                _statusText.SetBounds(padX + Dip(16), (footerH - Dip(22)) / 2,
                    Math.Max(80, _batteryText.Left - padX - Dip(24)), Dip(22));
            }

            // 3. 主滚动区域
            int scrollTop = headerH;
            int scrollH = Math.Max(100, ClientSize.Height - headerH - footerH);
            _mainScroll.SetBounds(0, scrollTop, cw, scrollH);

            // 预留纵向滚动条空间估算
            int innerAvailW = Math.Max(Dip(320), cw - padX * 2);
            bool needScrollLater = scrollH < Dip(700);
            int contentW = innerAvailW - (needScrollLater ? SystemInformation.VerticalScrollBarWidth : 0);

            int gap = Dip(10);
            int cardPadX = Dip(16), cardPadY = Dip(12);
            int y = Dip(4);

            // ---------- 卡 1: Hero ----------
            int heroW = contentW;
            int heroInnerW = heroW - cardPadX * 2;
            bool stackedHero = bucket <= 1;
            int quickW = stackedHero ? heroInnerW : Dip(248);
            int telW = stackedHero ? heroInnerW : Math.Max(Dip(360), heroInnerW - quickW - Dip(28));

            int telH;
            if (bucket == 0)
            {
                int colW = (telW - Dip(12)) / 2;
                int x0 = cardPadX, x1 = cardPadX + colW + Dip(12);
                int r0 = cardPadY, r1 = cardPadY + Dip(72);
                PlaceMetric(_cpuTitle, _cpuText, _cpuLoadText, x0, r0, colW, s);
                if (Hardware.HasDgpu)
                    PlaceMetric(_gpuTitle, _gpuText, _gpuPowerText, x1, r0, colW, s);
                PlaceMetric(_fanLabel, _fanText, _fanSubText, x0, r1, colW, s);
                PlaceMode(x1, r1, colW, s);
                telH = Dip(140);
            }
            else
            {
                int c0W = (int)(telW * 0.24), c1W = Hardware.HasDgpu ? (int)(telW * 0.24) : 0;
                int c2W = (int)(telW * (Hardware.HasDgpu ? 0.30 : 0.44));
                int c3W = Math.Max(Dip(90), telW - c0W - c1W - c2W - Dip(24));
                int cx = cardPadX;
                PlaceMetric(_cpuTitle, _cpuText, _cpuLoadText, cx, cardPadY, c0W, s);
                cx += c0W + Dip(8);
                if (Hardware.HasDgpu)
                {
                    PlaceMetric(_gpuTitle, _gpuText, _gpuPowerText, cx, cardPadY, c1W, s);
                    cx += c1W + Dip(8);
                }
                PlaceMetric(_fanLabel, _fanText, _fanSubText, cx, cardPadY, c2W, s);
                cx += c2W + Dip(8);
                PlaceMode(cx, cardPadY, c3W, s);
                telH = Dip(72);
            }

            if (stackedHero)
            {
                _heroDivider.SetBounds(cardPadX, cardPadY + telH + Dip(6), heroInnerW, 1);
                int qy = _heroDivider.Bottom + Dip(10);
                _gearTitle.SetBounds(cardPadX, qy, Dip(72), Dip(20));
                _gearShortcut.SetBounds(cardPadX + Dip(74), qy + Dip(1), Dip(130), Dip(18));
                int bw = (heroInnerW - Dip(12)) / 3;
                int by = qy + Dip(26);
                _gearQuiet.SetBounds(cardPadX, by, bw, Dip(34));
                _gearBalanced.SetBounds(cardPadX + bw + Dip(6), by, bw, Dip(34));
                _gearTurbo.SetBounds(cardPadX + (bw + Dip(6)) * 2, by, bw, Dip(34));
                _heroCard.SetBounds(padX, y, heroW, by + Dip(34) + cardPadY);
            }
            else
            {
                int divX = cardPadX + telW + Dip(14);
                _heroDivider.SetBounds(divX, cardPadY + Dip(2), 1, telH - Dip(4));
                int qx = divX + Dip(14);
                int qy = cardPadY + Dip(4);
                _gearTitle.SetBounds(qx, qy, Dip(72), Dip(20));
                _gearShortcut.SetBounds(qx + Dip(74), qy + Dip(1), Dip(130), Dip(18));
                int bw = (quickW - Dip(12)) / 3;
                int by = qy + Dip(28);
                _gearQuiet.SetBounds(qx, by, bw, Dip(34));
                _gearBalanced.SetBounds(qx + bw + Dip(6), by, bw, Dip(34));
                _gearTurbo.SetBounds(qx + (bw + Dip(6)) * 2, by, bw, Dip(34));
                _heroCard.SetBounds(padX, y, heroW, telH + cardPadY * 2);
            }
            y = _heroCard.Bottom + gap;

            // ---------- 卡 2: 温度区间 ----------
            double scrollDipH = scrollH / s;
            bool fillHeight = wDip >= 1560 ? scrollDipH >= 780 : (wDip >= 1000 && scrollDipH >= 900);
            int bandInnerW = contentW - cardPadX * 2;
            int byTop = cardPadY;
            _cpuBandTitle.SetBounds(cardPadX, byTop, Dip(155), Dip(22));
            if (stackedHero)
            {
                _legendCpu.TextAlign = ContentAlignment.TopLeft;
                _legendCpu.SetBounds(cardPadX, byTop + Dip(24), bandInnerW, Dip(32));
                byTop += Dip(56);
            }
            else
            {
                _legendCpu.TextAlign = ContentAlignment.MiddleRight;
                _legendCpu.SetBounds(cardPadX + Dip(160), byTop, Math.Max(Dip(200), bandInnerW - Dip(160)), Dip(22));
                byTop += Dip(26);
            }

            int bandH = fillHeight ? Dip(118) : Dip(104);
            _cpuBand.SetBounds(cardPadX, byTop, bandInnerW, bandH);
            byTop = _cpuBand.Bottom + Dip(6);

            if (Hardware.HasDgpu)
            {
                _gpuBandDivider.SetBounds(cardPadX, byTop, bandInnerW, 1);
                byTop += Dip(9);
                _gpuBandTitle.SetBounds(cardPadX, byTop, Dip(155), Dip(22));
                if (bucket == 0)
                {
                    _gpuBandSub.SetBounds(cardPadX, byTop + Dip(22), bandInnerW, Dip(18));
                    _legendGpu.TextAlign = ContentAlignment.TopLeft;
                    _legendGpu.SetBounds(cardPadX, byTop + Dip(42), bandInnerW, Dip(32));
                    byTop += Dip(76);
                }
                else if (bucket == 1)
                {
                    _gpuBandSub.SetBounds(cardPadX + Dip(158), byTop + Dip(2), bandInnerW - Dip(158), Dip(18));
                    _legendGpu.TextAlign = ContentAlignment.TopLeft;
                    _legendGpu.SetBounds(cardPadX, byTop + Dip(24), bandInnerW, Dip(32));
                    byTop += Dip(56);
                }
                else
                {
                    _gpuBandSub.SetBounds(cardPadX + Dip(158), byTop + Dip(2), Dip(210), Dip(18));
                    _legendGpu.TextAlign = ContentAlignment.MiddleRight;
                    _legendGpu.SetBounds(cardPadX + Dip(372), byTop, Math.Max(Dip(180), bandInnerW - Dip(372)), Dip(22));
                    byTop += Dip(26);
                }
                _gpuBand.SetBounds(cardPadX, byTop, bandInnerW, bandH);
                byTop = _gpuBand.Bottom;
            }
            _bandCard.SetBounds(padX, y, contentW, byTop + cardPadY);
            y = _bandCard.Bottom + gap;

            // ---------- 下方卡片区：3 栏 / 2 栏 / 1 栏 ----------
            if (bucket <= 1)
            {
                int swH = LayoutStrategyCard(padX, y, contentW, bucket, s);
                _strategyCard.Height = swH;
                int ny = _strategyCard.Bottom + gap;
                if (bucket == 1)
                {
                    int halfW = (contentW - gap) / 2;
                    int th = LayoutTimedCard(padX, ny, halfW, false, s);
                    int hh = LayoutHardwareCard(padX + halfW + gap, ny, contentW - halfW - gap, s);
                    int rowH = Math.Max(th, hh);
                    _timedCard.Height = rowH;
                    _hardwareCard.Height = rowH;
                    y = ny + rowH + Dip(10);
                }
                else
                {
                    int th = LayoutTimedCard(padX, ny, contentW, false, s);
                    _timedCard.Height = th;
                    int hh = LayoutHardwareCard(padX, ny + th + gap, contentW, s);
                    _hardwareCard.Height = hh;
                    y = ny + th + gap + hh + Dip(10);
                }
            }
            else if (bucket == 2)
            {
                int leftW = (int)(contentW * 0.585);
                int rightW = contentW - leftW - gap;
                int rx = padX + leftW + gap;
                int swH = LayoutStrategyCard(padX, y, leftW, bucket, s);
                int th = LayoutTimedCard(rx, y, rightW, false, s);
                int hh = LayoutHardwareCard(rx, y + th + gap, rightW, s);
                int totalH = Math.Max(swH, th + gap + hh);
                _strategyCard.Height = totalH;
                _hardwareCard.Height = Math.Max(hh, totalH - th - gap);
                y = y + totalH + Dip(10);
            }
            else // bucket == 3 (>= 1560dp: 3 列并排)
            {
                int c0W = (int)(contentW * 0.39);
                int c1W = (int)(contentW * 0.27);
                int c2W = contentW - c0W - c1W - gap * 2;
                int swH = LayoutStrategyCard(padX, y, c0W, bucket, s);
                int th = LayoutTimedCard(padX + c0W + gap, y, c1W, true, s);
                int hh = LayoutHardwareCard(padX + c0W + gap + c1W + gap, y, c2W, s);
                int rowH = Math.Max(swH, Math.Max(th, hh));
                if (fillHeight) rowH = Math.Max(rowH, scrollH - y - Dip(10));
                _strategyCard.Height = rowH;
                _timedCard.Height = rowH;
                _hardwareCard.Height = rowH;
                y = y + rowH + Dip(10);
            }

            _mainContent.SetBounds(0, 0, cw - (_mainScroll.VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0), y);
            _mainScroll.AutoScrollMinSize = new Size(0, y);

            _mainContent.ResumeLayout(true);
            ResumeLayout(true);
        }
        finally { _layoutBusy = false; }
    }

    void PlaceMetric(Label title, Label val, Label sub, int x, int y, int w, float s)
    {
        int Dip(float dp) => (int)Math.Round(dp * s);
        title.SetBounds(x, y, w, Dip(18));
        val.SetBounds(x, y + Dip(19), w, Dip(32));
        sub.SetBounds(x, y + Dip(52), w, Dip(18));
    }

    void PlaceMode(int x, int y, int w, float s)
    {
        int Dip(float dp) => (int)Math.Round(dp * s);
        _modeTitle.SetBounds(x, y, w, Dip(18));
        _modeChip.Height = Dip(32);
        _modeChip.FitWidth();
        _modeChip.Location = new Point(x, y + Dip(24));
    }

    int LayoutStrategyCard(int x, int y, int w, int bucket, float s)
    {
        int Dip(float dp) => (int)Math.Round(dp * s);
        int px = Dip(16), py = Dip(12);
        int innerW = w - px * 2;
        _strategyCard.Location = new Point(x, y);
        _strategyCard.Width = w;

        int cy = py;
        _strategyTitle.SetBounds(px, cy, Dip(150), Dip(24));
        _dirtyHint.Height = Dip(22);
        _dirtyHint.FitWidth();
        _dirtyHint.Location = new Point(w - px - _dirtyHint.Width, cy + Dip(1));
        cy += Dip(30);

        int swW = Dip(50), swH = Dip(28);
        if (bucket == 0)
        {
            var rows = new List<(Label l, M3Switch sw)>
            {
                (_autoLbl, _autoSwitch),
                (_turboLbl, _turboSwitch),
            };
            if (Hardware.HasDgpu) rows.Add((_gpuLbl, _gpuSwitch));
            rows.Add((_acLbl, _acSwitch));
            rows.Add((_bootLbl, _bootSwitch));
            _bootHint.Visible = false;
            foreach (var (l, sw) in rows)
            {
                l.SetBounds(px, cy + Dip(3), innerW - swW - Dip(8), Dip(22));
                sw.SetBounds(w - px - swW, cy, swW, swH);
                cy += Dip(32);
            }
        }
        else
        {
            _bootHint.Visible = true;
            int colW = (innerW - Dip(20)) / 2;
            int c1X = px + colW + Dip(20);
            PlaceSwitch(_autoLbl, _autoSwitch, px, cy, colW, swW, swH);
            PlaceSwitch(_turboLbl, _turboSwitch, c1X, cy, colW, swW, swH);
            cy += Dip(32);
            if (Hardware.HasDgpu)
            {
                PlaceSwitch(_gpuLbl, _gpuSwitch, px, cy, colW, swW, swH);
                PlaceSwitch(_acLbl, _acSwitch, c1X, cy, colW, swW, swH);
            }
            else
            {
                PlaceSwitch(_acLbl, _acSwitch, px, cy, colW, swW, swH);
            }
            cy += Dip(32);
            _bootLbl.SetBounds(px, cy + Dip(3), Dip(98), Dip(22));
            _bootHint.SetBounds(px + Dip(102), cy + Dip(4), innerW - Dip(108) - swW, Dip(20));
            _bootSwitch.SetBounds(w - px - swW, cy, swW, swH);
            cy += Dip(32);
        }

        cy += Dip(4);
        _strategyDivider.SetBounds(px, cy, innerW, 1);
        cy += Dip(10);

        // 数值格
        var boxes = new List<(Label l, M3NumberBox b)>();
        if (Hardware.HasDgpu) boxes.Add((_gpuEngageLbl, _gpuEngageBox));
        boxes.Add((_confirmUpLbl, _confirmUpBox));
        boxes.Add((_confirmDownLbl, _confirmDownBox));
        boxes.Add((_dwellLbl, _dwellBox));

        if (bucket == 0)
        {
            int colW = (innerW - Dip(10)) / 2;
            for (int i = 0; i < boxes.Count; i++)
            {
                int r = i / 2, c = i % 2;
                int bx = px + c * (colW + Dip(10));
                int by = cy + r * Dip(60);
                boxes[i].l.SetBounds(bx, by, colW, Dip(18));
                boxes[i].b.SetBounds(bx, by + Dip(20), colW, Dip(34));
            }
            cy += ((boxes.Count + 1) / 2) * Dip(60);
        }
        else
        {
            int colW = (innerW - Dip(10) * (boxes.Count - 1)) / boxes.Count;
            for (int i = 0; i < boxes.Count; i++)
            {
                int bx = px + i * (colW + Dip(10));
                boxes[i].l.SetBounds(bx, cy, colW, Dip(18));
                boxes[i].b.SetBounds(bx, cy + Dip(20), colW, Dip(34));
            }
            cy += Dip(60);
        }

        _strategyTip.SetBounds(px, cy + Dip(2), innerW, Dip(34));
        cy += Dip(40);

        _saveBtn.SetBounds(px, cy, Dip(96), Dip(34));
        _resetBtn.SetBounds(_saveBtn.Right + Dip(8), cy, Dip(92), Dip(34));
        _discardBtn.SetBounds(_resetBtn.Right + Dip(8), cy, Dip(124), Dip(34));
        return cy + Dip(34) + py;

        void PlaceSwitch(Label l, M3Switch sw, int rx, int ry, int rw, int sW, int sH)
        {
            l.SetBounds(rx, ry + Dip(3), rw - sW - Dip(6), Dip(22));
            sw.SetBounds(rx + rw - sW, ry, sW, sH);
        }
    }

    int LayoutTimedCard(int x, int y, int w, bool showHint, float s)
    {
        int Dip(float dp) => (int)Math.Round(dp * s);
        int px = Dip(16), py = Dip(12);
        int innerW = w - px * 2;
        _timedCard.Location = new Point(x, y);
        _timedCard.Width = w;

        int cy = py;
        _timedTitle.SetBounds(px, cy, Dip(170), Dip(24));
        _countdownBadge.Height = Dip(24);
        _countdownBadge.FitWidth();
        _countdownBadge.Location = new Point(w - px - _countdownBadge.Width, cy);
        cy += Dip(34);

        int qbw = (innerW - Dip(18)) / 4;
        _quick30.SetBounds(px, cy, qbw, Dip(32));
        _quick60.SetBounds(px + qbw + Dip(6), cy, qbw, Dip(32));
        _quick120.SetBounds(px + (qbw + Dip(6)) * 2, cy, qbw, Dip(32));
        _quick300.SetBounds(px + (qbw + Dip(6)) * 3, cy, qbw, Dip(32));
        cy += Dip(42);

        int cancelW = Dip(64), startW = Dip(88);
        int boxW = Math.Max(Dip(90), innerW - cancelW - startW - Dip(14));
        _timedBoxLbl.SetBounds(px, cy, boxW, Dip(18));
        _timedBox.SetBounds(px, cy + Dip(20), boxW, Dip(34));
        _startTimedBtn.SetBounds(px + boxW + Dip(7), cy + Dip(20), startW, Dip(34));
        _cancelTimedBtn.SetBounds(_startTimedBtn.Right + Dip(7), cy + Dip(20), cancelW, Dip(34));
        cy += Dip(62);

        _timedHintText.Visible = showHint;
        if (showHint)
        {
            _timedHintText.SetBounds(px, cy, innerW, Dip(36));
            cy += Dip(40);
        }
        return cy + py;
    }

    int LayoutHardwareCard(int x, int y, int w, float s)
    {
        int Dip(float dp) => (int)Math.Round(dp * s);
        int px = Dip(16), py = Dip(12);
        int innerW = w - px * 2;
        _hardwareCard.Location = new Point(x, y);
        _hardwareCard.Width = w;

        int cy = py;
        _hardwareTitle.SetBounds(px, cy, innerW, Dip(24));
        cy += Dip(28);

        int keyW = Dip(44);
        int valW = Math.Max(Dip(100), innerW - keyW - Dip(8));
        foreach (var (k, v) in _hwRows)
        {
            var sz = TextRenderer.MeasureText(v.Text, v.Font, new Size(valW, 400),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            int rh = Math.Max(Dip(20), sz.Height + Dip(2));
            k.SetBounds(px, cy, keyW, rh);
            v.SetBounds(px + keyW + Dip(8), cy, valW, rh);
            cy += rh + Dip(2);
        }
        return cy + py;
    }

    void SyncSwitches()
    {
        _syncing = true;
        _autoSwitch.Checked = Config.AutoEnabled;
        _turboSwitch.Checked = Config.AllowTurbo;
        _gpuSwitch.Checked = Config.UseGpu;
        _acSwitch.Checked = Config.OnlyOnAc;
        _bootSwitch.Checked = Autostart.Enabled();
        _syncing = false;
    }

    void ApplyGpuPresence()
    {
        if (Hardware.HasDgpu) return;
        _gpuTitle.Visible = _gpuText.Visible = _gpuPowerText.Visible = false;
        _gpuBandDivider.Visible = _gpuBandTitle.Visible = _gpuBandSub.Visible = _legendGpu.Visible = false;
        _gpuBand.Visible = false;
        _gpuLbl.Visible = _gpuSwitch.Visible = false;
        _gpuEngageLbl.Visible = _gpuEngageBox.Visible = false;
        _fanLabel.Text = "风扇转速（CPU）";
    }

    void ShowHardware()
    {
        foreach (var (k, v) in _hwRows)
        {
            _hardwareCard.Controls.Remove(k);
            _hardwareCard.Controls.Remove(v);
            k.Dispose();
            v.Dispose();
        }
        _hwRows.Clear();

        foreach (var (label, value) in Hardware.Items())
        {
            var k = new Label
            {
                Text = label,
                Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular),
                ForeColor = _theme.OnSurfaceVariant
            };
            var v = new Label
            {
                Text = value,
                Font = new Font("Microsoft YaHei UI", 8.75f, FontStyle.Regular),
                ForeColor = _theme.OnSurface
            };
            _toolTip.SetToolTip(v, value);
            _hardwareCard.Controls.Add(k);
            _hardwareCard.Controls.Add(v);
            _hwRows.Add((k, v));
        }

        string sourceTip = "读数来源：CPU 温度与占用 = 性能计数器，风扇转速 = ATKACPI EC"
            + (Hardware.HasDgpu ? "，GPU 温度与功耗 = NVML。" : "。");
        _toolTip.SetToolTip(_statusText, sourceTip);
    }

    async void Poll()
    {
        if (_polling || IsDisposed) return;
        _polling = true;
        try
        {
            var snap = await Task.Run(() => (
                cpu: Ec.CpuTemp(), gpu: Ec.GpuTemp(), gp: Ec.GpuPower(),
                usage: Ec.CpuUsage(), cf: Ec.CpuFan(), gf: Ec.GpuFan(),
                mode: Ec.ReadMode(), batt: Ec.BatteryText()));
            if (IsDisposed) return;

            var cpu = snap.cpu; var gpu = snap.gpu; var cf = snap.cf; var gf = snap.gf; var mode = snap.mode;
            bool gpuAsleep = !gpu.HasValue || gf == 0;

            _engine.ExpireIfDue();
            _engine.Tick(cpu, gpu, gpuAsleep, mode);

            _cpuText.Text = cpu.HasValue ? ((int)Math.Round(cpu.Value)) + "°C" : "N/A";
            _cpuLoadText.Text = "占用 " + (snap.usage.HasValue ? (int)Math.Round(snap.usage.Value) + "%" : "N/A");
            _gpuText.Text = gpuAsleep ? "GPU 休眠" : ((int)Math.Round(gpu.Value)) + "°C";
            _gpuPowerText.Text = "功耗 " + (snap.gp.HasValue ? snap.gp.Value.ToString("F1") + " W" : "休眠中");
            _fanText.Text = (cf.HasValue ? cf + "" : "N/A")
                + (Hardware.HasDgpu ? " / " + (gpuAsleep ? "休眠" : gf + "") : "") + " RPM";

            string modeName = mode.HasValue ? Ec.ModeName(mode) : "接口占用";
            _modeTextUpdate(mode, modeName);

            ApplyGearButtonState(_gearQuiet, mode == 1, Palette.Soft(Palette.Quiet, 225));
            ApplyGearButtonState(_gearBalanced, mode == 2, Palette.Soft(Palette.Balanced, 225));
            ApplyGearButtonState(_gearTurbo, mode == 3, Palette.Soft(Palette.Turbo, 225));

            var gpuGear = Engine.GpuGear(gpu, mode, gpuAsleep);
            string gpuState = !Hardware.HasDgpu ? "未检测到独显"
                : gpuAsleep ? "独显休眠"
                : gpuGear.HasValue ? "GPU 参与判断（≥" + Config.GpuEngageC + "°）"
                                   : "GPU 未参与（<" + Config.GpuEngageC + "°）";
            _statusDot.DotColor = mode.HasValue && _trayError is null ? _theme.OkDot : _theme.WarnDot;
            _statusText.Text = _engine.Status
                + (mode.HasValue ? " · EC 就绪" : " · EC 被占用，稍后自动重试")
                + " · " + gpuState
                + (_trayError is null ? "" : " · 托盘失败：" + _trayError);
            _batteryText.Text = snap.batt + (_trayError is null ? (_promoted ? " · 托盘常驻" : " · 托盘在溢出区，关窗不退出") : " · 托盘不可用");

            string cdText = _engine.Forced ? "剩余 " + _engine.ForcedLeftSec + " 秒" : "未启用";
            _countdownBadge.Text = cdText;
            _countdownBadge.AccessibleName = cdText;
            if (_engine.Forced)
                _countdownBadge.SetColors(Palette.Soft(Palette.Turbo, 48), Palette.Turbo);
            else
                _countdownBadge.SetColors(_theme.SurfaceContainerHigh, _theme.OnSurfaceVariant);

            _cpuBand.SetMarker(cpu, "CPU");
            _gpuBand?.SetMarker(gpuAsleep ? null : gpu, "GPU");

            if (_trayWnd != IntPtr.Zero)
                TraySetTip("ProArt 性能控制台 CPU " + _cpuText.Text + " " + modeName);
        }
        finally { _polling = false; }
    }

    void _modeTextUpdate(int? mode, string name)
    {
        _modeChip.Text = name;
        _modeChip.AccessibleName = name;
        Color c = mode switch
        {
            1 => Palette.Quiet,
            2 => Palette.Balanced,
            3 => Palette.Turbo,
            _ => Palette.Neutral
        };
        _modeChip.SetColors(c, Color.White);
    }

    static void ApplyGearButtonState(M3Button btn, bool active, Color activeBg)
    {
        if (active)
        {
            btn.CustomFill = activeBg;
            btn.CustomFg = Color.White;
        }
        else
        {
            btn.CustomFill = null;
            btn.CustomFg = null;
        }
    }

    void Start(int sec)
    {
        _syncing = true;
        _timedBox.Value = sec;
        _syncing = false;
        Config.TimedTurboSec = sec;
        Config.Save();
        _engine.StartTimed(sec);
    }

    void ResetDefaults(object sender, EventArgs e)
    {
        Config.QuietEnter = 65; Config.QuietExit = 75; Config.TurboExit = 85; Config.TurboEnter = 90;
        Config.GpuQuietEnter = 50; Config.GpuQuietExit = 60; Config.GpuTurboExit = 70; Config.GpuTurboEnter = 80;
        Config.MinDwellSec = 25; Config.AllowTurbo = true; Config.AutoEnabled = true; Config.GpuEngageC = 60;
        Config.ConfirmUpSec = 3; Config.ConfirmDownSec = 15;
        SyncSwitches();
        RefreshNumericBoxes();
        SetDirty(true);
        _cpuBand.Rebuild();
        _gpuBand?.Rebuild();
        _statusText.Text = "已填入默认值，点“保存设定”写入配置";
    }

    void SetDirty(bool dirty)
    {
        _dirty = dirty;
        _dirtyHint.Visible = dirty;
        _titleDirtyBadge.Visible = dirty;
        _discardBtn.Enabled = dirty;
    }

    void MarkDirty() => SetDirty(true);

    void RefreshNumericBoxes()
    {
        _syncing = true;
        _gpuEngageBox.Value = Config.GpuEngageC;
        _confirmUpBox.Value = Config.ConfirmUpSec;
        _confirmDownBox.Value = Config.ConfirmDownSec;
        _dwellBox.Value = Config.MinDwellSec;
        _timedBox.Value = Config.TimedTurboSec;
        _syncing = false;
    }

    void Save_Click(object sender, EventArgs e)
    {
        Config.Save();
        SetDirty(false);
        _statusText.Text = "设定已保存";
    }

    void Discard_Click(object sender, EventArgs e)
    {
        Config.Load();
        SetDirty(false);
        SyncSwitches();
        RefreshNumericBoxes();
        _cpuBand.Rebuild();
        _gpuBand?.Rebuild();
        _statusText.Text = "已放弃未保存的改动";
    }

    public void ShowWindow()
    {
        _allowShow = true;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        ShowWindowAsync(Handle, 9 /*SW_RESTORE*/);
        Activate();
        SetForegroundWindow(Handle);
        _cpuBand.Rebuild();
        _gpuBand?.Rebuild();
        LayoutContent();
    }

    void ExitAppNow()
    {
        _reallyExit = true;
        _timer.Stop();
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        RememberWindow();
        Config.Save();
        TrayRemove();
        FreeIcons();
        ExitRequested?.Invoke(this, EventArgs.Empty);
        Close();
    }

    void RememberWindow()
    {
        try
        {
            if (WindowState != FormWindowState.Normal) return;
            if (Width > 500 && Height > 400)
            {
                Config.WinW = Width;
                Config.WinH = Height;
                Config.WinX = Left;
                Config.WinY = Top;
            }
        }
        catch { }
    }

    void SizeAndPlaceWindow()
    {
        IntPtr hwnd = Handle;
        double scale = 1.0;
        try
        {
            uint dpi = GetDpiForWindow(hwnd);
            if (dpi > 0) scale = dpi / 96.0;
        }
        catch { }

        MinimumSize = new Size((int)Math.Round(540 * scale), (int)Math.Round(520 * scale));

        int workL = 0, workT = 0, workW = 1920, workH = 1040;
        try
        {
            var mon = MonitorFromWindow(hwnd, 2 /*MONITOR_DEFAULTTONEAREST*/);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(mon, ref mi))
            {
                workL = mi.rcWork.Left; workT = mi.rcWork.Top;
                workW = mi.rcWork.Right - mi.rcWork.Left;
                workH = mi.rcWork.Bottom - mi.rcWork.Top;
            }
        }
        catch { }

        int w, h, x, y;
        if (Config.WinW > 500 && Config.WinH > 400)
        {
            w = Math.Min(Config.WinW, workW - 24);
            h = Math.Min(Config.WinH, workH - 24);
            x = Math.Clamp(Config.WinX, workL, workL + Math.Max(0, workW - w));
            y = Math.Clamp(Config.WinY, workT, workT + Math.Max(0, workH - h));
        }
        else
        {
            w = Math.Min((int)Math.Round(1240 * scale), workW - 36);
            h = Math.Min((int)Math.Round(890 * scale), workH - 36);
            x = workL + (workW - w) / 2;
            y = workT + (workH - h) / 2;
        }

        StartPosition = FormStartPosition.Manual;
        SetBounds(x, y, w, h);
    }

    void SetWindowIcon()
    {
        try
        {
            string ico = Path.Combine(AppContext.BaseDirectory, "Assets", "tray.ico");
            _iconSmall = LoadImageW(IntPtr.Zero, ico, 1 /*IMAGE_ICON*/, 16, 16, 0x10 /*LR_LOADFROMFILE*/);
            _iconBig = LoadImageW(IntPtr.Zero, ico, 1, 32, 32, 0x10);
            if (_iconSmall == IntPtr.Zero) _iconSmall = _iconBig;
            if (_iconBig == IntPtr.Zero) _iconBig = _iconSmall;
            if (_iconBig == IntPtr.Zero) return;

            SendMessageW(Handle, WM_SETICON, new IntPtr(1 /*ICON_SMALL*/), _iconSmall);
            SendMessageW(Handle, WM_SETICON, new IntPtr(2 /*ICON_BIG*/), _iconBig);
        }
        catch { }
    }

    void FreeIcons()
    {
        try
        {
            if (_iconSmall != IntPtr.Zero) DestroyIcon(_iconSmall);
            if (_iconBig != IntPtr.Zero && _iconBig != _iconSmall) DestroyIcon(_iconBig);
            if (_hIcon != IntPtr.Zero) DestroyIcon(_hIcon);
            _iconSmall = _iconBig = _hIcon = IntPtr.Zero;
        }
        catch { }
    }

    // ---------- 系统托盘（保留原生 Win32 宿主窗口以兼容 Win11 常驻与 tray_menu_check.ps1） ----------
    void InitTray()
    {
        try
        {
            IntPtr hInst = GetModuleHandleW(null);
            _wndProcKeepAlive = TrayWndProc;
            string ico = Path.Combine(AppContext.BaseDirectory, "Assets", "tray.ico");
            _hIcon = LoadImageW(IntPtr.Zero, ico, 1 /*IMAGE_ICON*/, 0, 0, 0x10 /*LR_LOADFROMFILE*/);
            if (_hIcon == IntPtr.Zero) throw new Exception("加载 tray.ico 失败 err=" + Marshal.GetLastWin32Error());

            var wc = new WNDCLASSEXW
            {
                cbSize = Marshal.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = _wndProcKeepAlive,
                hInstance = hInst,
                hIcon = _hIcon,
                hIconSm = _hIcon,
                lpszClassName = "AsusFanStudioTrayWnd"
            };
            if (RegisterClassExW(ref wc) == 0) throw new Exception("注册托盘窗口类失败");

            _trayWnd = CreateWindowExW(0, "AsusFanStudioTrayWnd", "AsusFanStudioTray",
                0x80000000 /*WS_POPUP*/, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
            if (_trayWnd == IntPtr.Zero) throw new Exception("创建托盘宿主窗口失败 err=" + Marshal.GetLastWin32Error());

            _wmTaskbarCreated = RegisterWindowMessageW("TaskbarCreated");
            RegisterHotKey(_trayWnd, 1, 0x0002 | 0x0008 /*CTRL|ALT*/, 0x31);
            RegisterHotKey(_trayWnd, 2, 0x0002 | 0x0008, 0x32);
            RegisterHotKey(_trayWnd, 3, 0x0002 | 0x0008, 0x33);

            if (!TryAddTrayIcon()) RetryAddTrayIconAsync();
        }
        catch (Exception ex)
        {
            _trayError = ex.Message;
        }
    }

    bool TryAddTrayIcon()
    {
        if (_trayWnd == IntPtr.Zero || _hIcon == IntPtr.Zero) return false;
        var n = BuildNid(_hIcon, "ProArt Studiobook 16 性能控制台");
        if (!Shell_NotifyIconW(0 /*NIM_ADD*/, ref n))
        {
            _trayError = "Shell_NotifyIcon 添加失败";
            return false;
        }
        _trayAdded = true;
        _trayError = null;
        _lastTip = null;
        PromoteTrayIcon();
        return true;
    }

    async void RetryAddTrayIconAsync()
    {
        int[] delays = { 500, 1500, 3000, 5000 };
        foreach (int ms in delays)
        {
            await Task.Delay(ms);
            if (_reallyExit || _trayAdded || _trayWnd == IntPtr.Zero || IsDisposed) return;
            if (TryAddTrayIcon()) return;
        }
    }

    void PromoteTrayIcon()
    {
        _ = Task.Delay(2000).ContinueWith(_ =>
        {
            try
            {
                using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings", true);
                if (root is null) return;
                foreach (string name in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(name, true);
                    if (k?.GetValue("Hwnd") is not byte[] hw || hw.Length < 8) continue;
                    if (BitConverter.ToInt64(hw, 0) != _trayWnd.ToInt64()) continue;
                    k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                    _promoted = true;
                    break;
                }
            }
            catch { }
        });
    }

    NID BuildNid(IntPtr hIcon, string tip) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NID>(),
        hwnd = _trayWnd,
        uID = 1,
        uFlags = 0x1 | 0x2 | 0x4,
        uCallbackMessage = WM_TRAY,
        hIcon = hIcon,
        szTip = tip
    };

    void TraySetTip(string tip)
    {
        if (!_trayAdded) return;
        try
        {
            if (tip != null && tip.Length > 120) tip = tip.Substring(0, 120);
            if (tip == _lastTip) return;
            _lastTip = tip;
            var n = BuildNid(_hIcon, tip);
            Shell_NotifyIconW(1 /*NIM_MODIFY*/, ref n);
        }
        catch { }
    }

    void TrayRemove()
    {
        try
        {
            if (_trayWnd == IntPtr.Zero) return;
            UnregisterHotKey(_trayWnd, 1);
            UnregisterHotKey(_trayWnd, 2);
            UnregisterHotKey(_trayWnd, 3);
            var n = new NID { cbSize = (uint)Marshal.SizeOf<NID>(), hwnd = _trayWnd, uID = 1 };
            Shell_NotifyIconW(2 /*NIM_DELETE*/, ref n);
            DestroyWindow(_trayWnd);
            _trayWnd = IntPtr.Zero;
        }
        catch { }
    }

    IntPtr TrayWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (_wmTaskbarCreated != 0 && msg == _wmTaskbarCreated)
        {
            _trayAdded = false;
            if (!IsDisposed && IsHandleCreated) BeginInvoke(TryAddTrayIcon);
            return IntPtr.Zero;
        }
        if (msg == WM_HOTKEY)
        {
            int id = (int)(long)wParam;
            if (id >= 1 && id <= 3 && !IsDisposed && IsHandleCreated)
                BeginInvoke(() => _engine.ManualSet(id));
            return IntPtr.Zero;
        }
        if (msg == WM_TRAY)
        {
            uint ev = unchecked((uint)(long)lParam);
            if ((ev == WM_LBUTTONUP || ev == WM_LBUTTONDBLCLK) && !IsDisposed && IsHandleCreated)
                BeginInvoke(ShowWindow);
            else if (ev == WM_RBUTTONUP && !IsDisposed && IsHandleCreated)
                BeginInvoke(ShowTrayMenu);
            return IntPtr.Zero;
        }
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    void ShowTrayMenu()
    {
        if (_trayWnd == IntPtr.Zero) return;
        try
        {
            GetCursorPos(out POINT p);
            IntPtr menu = CreatePopupMenu();
            const uint MF_STRING = 0x0, MF_SEPARATOR = 0x800, MF_CHECKED = 0x8;
            AppendMenuW(menu, MF_STRING, new IntPtr(1), "显示主界面");
            AppendMenuW(menu, MF_STRING, new IntPtr(2), "启用自动切档");
            if (Config.AutoEnabled) CheckMenuItem(menu, 2, MF_CHECKED);
            AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
            int cur = Ec.ReadMode() ?? -1;
            AppendMenuW(menu, MF_STRING, new IntPtr(11), "切到 安静");
            AppendMenuW(menu, MF_STRING, new IntPtr(12), "切到 高效");
            AppendMenuW(menu, MF_STRING, new IntPtr(13), "切到 全速");
            if (cur >= 1 && cur <= 3) CheckMenuItem(menu, (uint)(10 + cur), MF_CHECKED);
            AppendMenuW(menu, MF_SEPARATOR, IntPtr.Zero, null);
            AppendMenuW(menu, MF_STRING, new IntPtr(3), "退出程序");

            SetForegroundWindow(_trayWnd);
            int cmd = TrackPopupMenuEx(menu, 0x2 | 0x100 /*RIGHTBUTTON|RETURNCMD*/, p.X, p.Y, _trayWnd, IntPtr.Zero);
            DestroyMenu(menu);
            PostMessageW(_trayWnd, 0, IntPtr.Zero, IntPtr.Zero);

            switch (cmd)
            {
                case 1: ShowWindow(); break;
                case 2:
                    Config.AutoEnabled = !Config.AutoEnabled;
                    Config.Save();
                    SyncSwitches();
                    break;
                case 3: ExitAppNow(); break;
                case 11: _engine.ManualSet(1); break;
                case 12: _engine.ManualSet(2); break;
                case 13: _engine.ManualSet(3); break;
            }
        }
        catch { }
    }

    sealed class M3Dot : Control
    {
        Color _dotColor = Color.FromArgb(255, 78, 154, 111);
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color DotColor { get => _dotColor; set { _dotColor = value; Invalidate(); } }
        public M3Dot()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            using var clear = new SolidBrush(Parent?.BackColor ?? Color.White);
            e.Graphics.FillRectangle(clear, ClientRectangle);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(_dotColor);
            e.Graphics.FillEllipse(b, 0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        }
    }

    // ---------- P/Invoke ----------
    const uint WM_TRAY = 0x0400 + 1;
    const uint WM_SETICON = 0x0080;
    const uint WM_HOTKEY = 0x0312;
    const uint WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203, WM_RBUTTONUP = 0x0205;

    delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NID
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEXW
    {
        public int cbSize;
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string lpszMenuName, lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string mod);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(uint ex, string cls, string title, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int nCmdShow);
    [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool AppendMenuW(IntPtr m, uint flags, IntPtr id, string text);
    [DllImport("user32.dll")] static extern uint CheckMenuItem(IntPtr m, uint id, uint check);
    [DllImport("user32.dll")] static extern int TrackPopupMenuEx(IntPtr m, uint flags, int x, int y, IntPtr hwnd, IntPtr tpm);
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr m);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint load);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool Shell_NotifyIconW(uint msg, ref NID nid);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);
}
