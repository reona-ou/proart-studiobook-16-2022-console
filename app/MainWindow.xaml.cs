using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace AsusFanStudio;

public sealed partial class MainWindow : Window
{
    readonly Engine _engine = new();
    readonly DispatcherTimer _timer = new();
    readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();

    BandEditor _cpuBand, _gpuBand;
    bool _syncing;
    bool _reallyExit;

    static readonly SolidColorBrush ChipQuiet = new(Palette.Quiet), ChipBalanced = new(Palette.Balanced),
        ChipTurbo = new(Palette.Turbo), ChipNone = new(Palette.Neutral);
    static readonly SolidColorBrush GearQuietOn = new(Palette.Soft(Palette.Quiet, 215)),
        GearBalancedOn = new(Palette.Soft(Palette.Balanced, 215)), GearTurboOn = new(Palette.Soft(Palette.Turbo, 215));
    static readonly SolidColorBrush WhiteBrush = new(Color.FromArgb(255, 255, 255, 255));
    static readonly SolidColorBrush DotOk = new(Color.FromArgb(255, 78, 154, 111));
    static readonly SolidColorBrush DotWarn = new(Color.FromArgb(255, 200, 138, 46));
    static readonly SolidColorBrush ForcedBg = new(Palette.Soft(Palette.Turbo, 44));
    static readonly SolidColorBrush ForcedFg = new(Palette.Turbo);
    static SolidColorBrush ChipBrush(int? m) => m switch { 1 => ChipQuiet, 2 => ChipBalanced, 3 => ChipTurbo, _ => ChipNone };
    static SolidColorBrush GearBrush(int? m) => m switch { 1 => GearQuietOn, 2 => GearBalancedOn, 3 => GearTurboOn, _ => null };

    IntPtr _trayWnd = IntPtr.Zero;
    IntPtr _hIcon = IntPtr.Zero;
    WndProcDelegate _wndProcKeepAlive;
    uint _wmTaskbarCreated;
    bool _trayAdded;
    string _trayError;

    public MainWindow(bool startInTray = false)
    {
        Hardware.Probe();
        InitializeComponent();
        SetupBackdropAndTitleBar();
        SetWindowIcon();
        SizeAndPlaceWindow();
        ApplyGpuPresence();
        ShowHardware();
        RootGrid.SizeChanged += (_, e) => UpdateResponsiveLayout(e.NewSize.Width, MainScroll.ActualHeight);
        MainScroll.SizeChanged += (_, e) => UpdateResponsiveLayout(RootGrid.ActualWidth, e.NewSize.Height);

        _syncing = true;
        DwellBox.Value = Config.MinDwellSec;
        ConfirmUpBox.Value = Config.ConfirmUpSec;
        ConfirmDownBox.Value = Config.ConfirmDownSec;
        TimedBox.Value = Config.TimedTurboSec;
        GpuEngageBox.Value = Config.GpuEngageC;
        _syncing = false;
        SetDirty(false);
        SyncSwitches();
        InitTray();

        _cpuBand = new BandEditor(BandCpu, LegendCpu,
            () => new[] { Config.QuietEnter, Config.QuietExit, Config.TurboExit, Config.TurboEnter },
            new Action<int>[] { v => Config.QuietEnter = v, v => Config.QuietExit = v, v => Config.TurboExit = v, v => Config.TurboEnter = v },
            new[] { "安静进入", "安静退出", "全速退出", "全速进入" }, MarkDirty);

        if (Hardware.HasDgpu)
            _gpuBand = new BandEditor(BandGpu, LegendGpu,
                () => new[] { Config.GpuQuietEnter, Config.GpuQuietExit, Config.GpuTurboExit, Config.GpuTurboEnter },
                new Action<int>[] { v => Config.GpuQuietEnter = v, v => Config.GpuQuietExit = v, v => Config.GpuTurboExit = v, v => Config.GpuTurboEnter = v },
                new[] { "安静进入", "安静退出", "全速退出", "全速进入" }, MarkDirty);

        _cpuBand.Rebuild();
        _gpuBand?.Rebuild();

        _timer.Interval = TimeSpan.FromSeconds(2);
        _timer.Tick += (s, e) => Poll();
        _timer.Start();

        AppWindow.Closing += (s, e) =>
        {
            if (_reallyExit) { TrayRemove(); return; }
            e.Cancel = true;
            AppWindow.Hide();
        };

        if (startInTray)
        {
            try { AppWindow.Hide(); } catch { }
        }

        Poll();

        var ca = Environment.GetCommandLineArgs();
        int at = Array.FindIndex(ca, a => a == "--timed");
        if (at > 0 && at + 1 < ca.Length && int.TryParse(ca[at + 1], out int sec))
        {
            _engine.StartTimed(Math.Clamp(sec, 10, 900));
            StatusText.Text = _engine.Status;
        }
    }

    void SetupBackdropAndTitleBar()
    {
        try
        {
            if (Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported())
                SystemBackdrop = new MicaBackdrop();
        }
        catch { }
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
        }
        catch { }
        try
        {
            if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op)
            {
                op.PreferredMinimumWidth = 540;
                op.PreferredMinimumHeight = 520;
            }
        }
        catch { }
    }

    int _layoutBucket = -1;
    bool _lastFillHeight;

    // 响应式断点：窄屏(<640)、中窄屏(640~999)、常规宽屏(1000~1559)、超宽屏/最大化(>=1560)
    // 窗口高足够时让温度区间与下方卡片按实际视口宽高铺满，不留空洞也不强行居中小框
    void UpdateResponsiveLayout(double w, double scrollH)
    {
        if (w < 100) return;
        int bucket = w < 640 ? 0 : w < 1000 ? 1 : w < 1560 ? 2 : 3;
        bool fillHeight = w >= 1560 ? scrollH >= 780 : (w >= 1000 && scrollH >= 900);

        Thickness scrollPad = bucket == 0 ? new Thickness(10, 4, 10, 8)
            : bucket == 3 ? new Thickness(24, 8, 24, 14)
            : new Thickness(18, 4, 18, 10);

        if (fillHeight)
        {
            double targetH = Math.Max(660, scrollH - scrollPad.Top - scrollPad.Bottom - 2);
            if (Math.Abs(MainContent.Height - targetH) > 1) MainContent.Height = targetH;
        }
        else if (!double.IsNaN(MainContent.Height))
        {
            MainContent.Height = double.NaN;
        }

        if (bucket == _layoutBucket && fillHeight == _lastFillHeight) return;
        _layoutBucket = bucket;
        _lastFillHeight = fillHeight;

        bool narrow = bucket == 0;
        bool stackedHero = bucket <= 1;     // <1000：一键切档下移到第二行，避免与风扇转速互相挤压
        bool stackedLower = bucket <= 1;    // <1000：策略卡与临时全速/本机配置改为上下堆叠
        bool twoColSubRight = bucket == 1;  // 640~999：下方的临时全速与本机配置并排
        bool threeColLower = bucket == 3;   // >=1560：底部三栏（策略 | 临时全速 | 本机配置）

        MainScroll.Padding = scrollPad;
        FooterBorder.Padding = new Thickness(scrollPad.Left, 6, scrollPad.Right, 6);

        if (fillHeight)
        {
            BandOuterRow.Height = new GridLength(1.15, GridUnitType.Star);
            LowerOuterRow.Height = threeColLower ? new GridLength(0.85, GridUnitType.Star) : GridLength.Auto;
        }
        else
        {
            BandOuterRow.Height = GridLength.Auto;
            LowerOuterRow.Height = GridLength.Auto;
        }

        // 1) Hero 卡片：极窄屏(<640) 2×2 指标，其他 4 列一排
        if (narrow)
        {
            TelCol2.Width = new GridLength(0);
            TelCol3.Width = new GridLength(0);
            Grid.SetRow(FanReadout, 1); Grid.SetColumn(FanReadout, 0);
            Grid.SetRow(ModeReadout, 1); Grid.SetColumn(ModeReadout, 1);
        }
        else
        {
            TelCol2.Width = new GridLength(1.2, GridUnitType.Star);
            TelCol3.Width = new GridLength(0.9, GridUnitType.Star);
            Grid.SetRow(FanReadout, 0); Grid.SetColumn(FanReadout, 2);
            Grid.SetRow(ModeReadout, 0); Grid.SetColumn(ModeReadout, 3);
        }

        if (stackedHero)
        {
            HeroDividerCol.Width = new GridLength(0);
            HeroActionCol.Width = new GridLength(0);
            HeroDividerV.Visibility = Visibility.Collapsed;
            HeroDividerH.Visibility = Visibility.Visible;
            Grid.SetRow(QuickGearPanel, 2); Grid.SetColumn(QuickGearPanel, 0); Grid.SetColumnSpan(QuickGearPanel, 3);
            QuickGearPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
        }
        else
        {
            HeroDividerCol.Width = GridLength.Auto;
            HeroActionCol.Width = GridLength.Auto;
            HeroDividerV.Visibility = Visibility.Visible;
            HeroDividerH.Visibility = Visibility.Collapsed;
            Grid.SetRow(QuickGearPanel, 0); Grid.SetColumn(QuickGearPanel, 2); Grid.SetColumnSpan(QuickGearPanel, 1);
            QuickGearPanel.HorizontalAlignment = HorizontalAlignment.Right;
        }

        // 2) 温度区间标题与图例：>=1000 同行右对齐；<1000 换行左对齐完整显示
        if (stackedHero)
        {
            Grid.SetColumnSpan(CpuBandTitle, 2);
            Grid.SetRow(LegendCpu, 1); Grid.SetColumn(LegendCpu, 0); Grid.SetColumnSpan(LegendCpu, 2);
            LegendCpu.HorizontalAlignment = HorizontalAlignment.Left;

            Grid.SetColumnSpan(GpuBandTitle, 2);
            Grid.SetRow(LegendGpu, 1); Grid.SetColumn(LegendGpu, 0); Grid.SetColumnSpan(LegendGpu, 2);
            LegendGpu.HorizontalAlignment = HorizontalAlignment.Left;
            GpuBandTitle.Orientation = narrow ? Orientation.Vertical : Orientation.Horizontal;
            GpuBandTitle.Spacing = narrow ? 2 : 8;
        }
        else
        {
            Grid.SetColumnSpan(CpuBandTitle, 1);
            Grid.SetRow(LegendCpu, 0); Grid.SetColumn(LegendCpu, 1); Grid.SetColumnSpan(LegendCpu, 1);
            LegendCpu.HorizontalAlignment = HorizontalAlignment.Right;

            Grid.SetColumnSpan(GpuBandTitle, 1);
            Grid.SetRow(LegendGpu, 0); Grid.SetColumn(LegendGpu, 1); Grid.SetColumnSpan(LegendGpu, 1);
            LegendGpu.HorizontalAlignment = HorizontalAlignment.Right;
            GpuBandTitle.Orientation = Orientation.Horizontal;
            GpuBandTitle.Spacing = 8;
        }

        // 3) 下方主区域：>=1560 三栏（策略 | 临时全速 | 本机配置）；1000~1559 双栏；640~999 策略整行 + 下方左右；<640 全单栏
        if (threeColLower)
        {
            // 把 HardwareCard 移到 LowerGrid 第 3 列（从 RightColumn 挪出）
            if (HardwareCard.Parent == RightColumn)
            {
                RightColumn.Children.Remove(HardwareCard);
                LowerGrid.Children.Add(HardwareCard);
            }
            LowerCol0.Width = new GridLength(1.5, GridUnitType.Star);
            LowerCol1.Width = new GridLength(1.0, GridUnitType.Star);
            LowerCol2.Width = new GridLength(1.25, GridUnitType.Star);
            Grid.SetRow(StrategyCard, 0); Grid.SetColumn(StrategyCard, 0); Grid.SetColumnSpan(StrategyCard, 1);
            Grid.SetRow(RightColumn, 0); Grid.SetColumn(RightColumn, 1); Grid.SetColumnSpan(RightColumn, 1);
            Grid.SetRow(HardwareCard, 0); Grid.SetColumn(HardwareCard, 2); Grid.SetColumnSpan(HardwareCard, 1);

            RightCol1.Width = new GridLength(0);
            RightRow0.Height = new GridLength(1, GridUnitType.Star);
            RightRow1.Height = new GridLength(0);
            Grid.SetRow(TimedCard, 0); Grid.SetColumn(TimedCard, 0); Grid.SetColumnSpan(TimedCard, 2);
            TimedHintText.Visibility = Visibility.Visible;
        }
        else
        {
            // 确保 HardwareCard 回到 RightColumn
            if (HardwareCard.Parent == LowerGrid)
            {
                LowerGrid.Children.Remove(HardwareCard);
                RightColumn.Children.Add(HardwareCard);
            }
            LowerCol0.Width = new GridLength(1.45, GridUnitType.Star);
            LowerCol2.Width = new GridLength(0);
            RightRow0.Height = GridLength.Auto;
            RightRow1.Height = GridLength.Auto;
            TimedHintText.Visibility = Visibility.Collapsed;

            if (stackedLower)
            {
                LowerCol1.Width = new GridLength(0);
                Grid.SetRow(StrategyCard, 0); Grid.SetColumn(StrategyCard, 0); Grid.SetColumnSpan(StrategyCard, 2);
                Grid.SetRow(RightColumn, 1); Grid.SetColumn(RightColumn, 0); Grid.SetColumnSpan(RightColumn, 2);
            }
            else
            {
                LowerCol1.Width = new GridLength(1, GridUnitType.Star);
                Grid.SetRow(StrategyCard, 0); Grid.SetColumn(StrategyCard, 0); Grid.SetColumnSpan(StrategyCard, 1);
                Grid.SetRow(RightColumn, 0); Grid.SetColumn(RightColumn, 1); Grid.SetColumnSpan(RightColumn, 1);
            }

            if (twoColSubRight)
            {
                RightCol1.Width = new GridLength(1, GridUnitType.Star);
                Grid.SetRow(TimedCard, 0); Grid.SetColumn(TimedCard, 0); Grid.SetColumnSpan(TimedCard, 1);
                Grid.SetRow(HardwareCard, 0); Grid.SetColumn(HardwareCard, 1); Grid.SetColumnSpan(HardwareCard, 1);
            }
            else
            {
                RightCol1.Width = new GridLength(0);
                Grid.SetRow(TimedCard, 0); Grid.SetColumn(TimedCard, 0); Grid.SetColumnSpan(TimedCard, 2);
                Grid.SetRow(HardwareCard, 1); Grid.SetColumn(HardwareCard, 0); Grid.SetColumnSpan(HardwareCard, 2);
            }
        }

        // 4) 策略开关与数值格：极窄屏(<640) 改为单列开关 + 2×2 数值格
        if (narrow)
        {
            SwitchCol1.Width = new GridLength(0);
            Grid.SetRow(AutoSwitchRow, 0); Grid.SetColumn(AutoSwitchRow, 0);
            Grid.SetRow(TurboSwitchRow, 1); Grid.SetColumn(TurboSwitchRow, 0);
            Grid.SetRow(GpuSwitchRow, 2); Grid.SetColumn(GpuSwitchRow, 0);
            Grid.SetRow(AcSwitchRow, 3); Grid.SetColumn(AcSwitchRow, 0);
            Grid.SetRow(BootSwitchRow, 4); Grid.SetColumn(BootSwitchRow, 0); Grid.SetColumnSpan(BootSwitchRow, 1);
            BootHintText.Visibility = Visibility.Collapsed;

            ParamCol2.Width = new GridLength(0);
            ParamCol3.Width = new GridLength(0);
            Grid.SetRow(ConfirmDownBox, 1); Grid.SetColumn(ConfirmDownBox, 0);
            Grid.SetRow(DwellBox, 1); Grid.SetColumn(DwellBox, 1);
        }
        else
        {
            SwitchCol1.Width = new GridLength(1, GridUnitType.Star);
            Grid.SetRow(AutoSwitchRow, 0); Grid.SetColumn(AutoSwitchRow, 0);
            Grid.SetRow(TurboSwitchRow, 0); Grid.SetColumn(TurboSwitchRow, 1);
            Grid.SetRow(GpuSwitchRow, 1); Grid.SetColumn(GpuSwitchRow, 0);
            Grid.SetRow(AcSwitchRow, 1); Grid.SetColumn(AcSwitchRow, 1);
            Grid.SetRow(BootSwitchRow, 2); Grid.SetColumn(BootSwitchRow, 0); Grid.SetColumnSpan(BootSwitchRow, 2);
            BootHintText.Visibility = Visibility.Visible;

            ParamCol2.Width = new GridLength(1, GridUnitType.Star);
            ParamCol3.Width = new GridLength(1, GridUnitType.Star);
            Grid.SetRow(ConfirmDownBox, 0); Grid.SetColumn(ConfirmDownBox, 2);
            Grid.SetRow(DwellBox, 0); Grid.SetColumn(DwellBox, 3);
        }

        // 5) 底部状态栏：极窄屏两行显示，避免电源/托盘文本把状态截没
        if (narrow)
        {
            FooterBattCol.Width = new GridLength(0);
            Grid.SetColumnSpan(StatusText, 3);
            Grid.SetRow(BatteryText, 1); Grid.SetColumn(BatteryText, 0); Grid.SetColumnSpan(BatteryText, 3);
            BatteryText.HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetRow(ExitBtn, 1); Grid.SetColumn(ExitBtn, 3);
        }
        else
        {
            FooterBattCol.Width = GridLength.Auto;
            Grid.SetColumnSpan(StatusText, 1);
            Grid.SetRow(BatteryText, 0); Grid.SetColumn(BatteryText, 2); Grid.SetColumnSpan(BatteryText, 1);
            BatteryText.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetRow(ExitBtn, 0); Grid.SetColumn(ExitBtn, 3);
        }
    }

    void SyncSwitches()
    {
        _syncing = true;
        AutoSwitch.IsOn = Config.AutoEnabled;
        TurboSwitch.IsOn = Config.AllowTurbo;
        GpuSwitch.IsOn = Config.UseGpu;
        AcSwitch.IsOn = Config.OnlyOnAc;
        BootSwitch.IsOn = Autostart.Enabled();
        _syncing = false;
    }

    // 查不到独显就不该出现 GPU 的温度、功耗、转速、调节条和阈值项
    void ApplyGpuPresence()
    {
        if (Hardware.HasDgpu) return;
        GpuReadout.Visibility = Visibility.Collapsed;
        GpuBandCard.Visibility = Visibility.Collapsed;
        GpuBandDivider.Visibility = Visibility.Collapsed;
        BandGpu.Visibility = Visibility.Collapsed;
        GpuDividerRow.Height = new GridLength(0);
        GpuHeaderRow.Height = new GridLength(0);
        GpuCanvasRow.Height = new GridLength(0);
        GpuSwitchRow.Visibility = Visibility.Collapsed;
        GpuEngageBox.Visibility = Visibility.Collapsed;
        GpuEngageCol.Width = new GridLength(0);
        FanLabel.Text = "风扇转速（CPU）";
    }

    void ShowHardware()
    {
        HardwareGrid.Children.Clear();
        HardwareGrid.RowDefinitions.Clear();
        int row = 0;
        foreach (var (label, value) in Hardware.Items())
        {
            HardwareGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            };
            var v = new TextBlock
            {
                Text = value,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };
            ToolTipService.SetToolTip(v, value);
            Grid.SetRow(k, row);
            Grid.SetColumn(k, 0);
            Grid.SetRow(v, row);
            Grid.SetColumn(v, 1);
            HardwareGrid.Children.Add(k);
            HardwareGrid.Children.Add(v);
            row++;
        }

        string sourceTip = "读数来源：CPU 温度与占用 = 性能计数器，风扇转速 = ATKACPI EC"
            + (Hardware.HasDgpu ? "，GPU 温度与功耗 = NVML。" : "。");
        ToolTipService.SetToolTip(StatusText, sourceTip);
    }

    bool _polling;

    // EC 的 IOCTL、性能计数器和 NVML 都是同步阻塞调用，全部挪到线程池取快照，
    // 否则被华硕后台服务抢占时整扇窗口会跟着卡住
    async void Poll()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            var snap = await System.Threading.Tasks.Task.Run(() => (
                cpu: Ec.CpuTemp(), gpu: Ec.GpuTemp(), gp: Ec.GpuPower(),
                usage: Ec.CpuUsage(), cf: Ec.CpuFan(), gf: Ec.GpuFan(),
                mode: Ec.ReadMode(), batt: Ec.BatteryText()));
            var cpu = snap.cpu; var gpu = snap.gpu; var cf = snap.cf; var gf = snap.gf; var mode = snap.mode;
            bool gpuAsleep = !gpu.HasValue || gf == 0;

            _engine.ExpireIfDue();
            _engine.Tick(cpu, gpu, gpuAsleep, mode);

            CpuText.Text = cpu.HasValue ? ((int)Math.Round(cpu.Value)) + "°C" : "N/A";
            CpuLoadText.Text = "占用 " + (snap.usage.HasValue ? (int)Math.Round(snap.usage.Value) + "%" : "N/A");
            GpuText.Text = gpuAsleep ? "GPU 休眠" : ((int)Math.Round(gpu.Value)) + "°C";
            GpuPowerText.Text = "功耗 " + (snap.gp.HasValue ? snap.gp.Value.ToString("F1") + " W" : "休眠中");
            FanText.Text = (cf.HasValue ? cf + "" : "N/A")
                + (Hardware.HasDgpu ? " / " + (gpuAsleep ? "休眠" : gf + "") : "") + " RPM";
            ModeText.Text = mode.HasValue ? Ec.ModeName(mode) : "接口占用";
            ModeChip.Background = ChipBrush(mode);
            Brush active = GearBrush(mode);
            if (mode == 1) { GearQuiet.Background = active; GearQuiet.Foreground = WhiteBrush; }
            else { GearQuiet.ClearValue(Control.BackgroundProperty); GearQuiet.ClearValue(Control.ForegroundProperty); }
            if (mode == 2) { GearBalanced.Background = active; GearBalanced.Foreground = WhiteBrush; }
            else { GearBalanced.ClearValue(Control.BackgroundProperty); GearBalanced.ClearValue(Control.ForegroundProperty); }
            if (mode == 3) { GearTurbo.Background = active; GearTurbo.Foreground = WhiteBrush; }
            else { GearTurbo.ClearValue(Control.BackgroundProperty); GearTurbo.ClearValue(Control.ForegroundProperty); }

            var gpuGear = Engine.GpuGear(gpu, mode, gpuAsleep);
            string gpuState = !Hardware.HasDgpu ? "未检测到独显"
                : gpuAsleep ? "独显休眠"
                : gpuGear.HasValue ? "GPU 参与判断（≥" + Config.GpuEngageC + "°）"
                                   : "GPU 未参与（<" + Config.GpuEngageC + "°）";
            StatusDot.Fill = mode.HasValue && _trayError is null ? DotOk : DotWarn;
            StatusText.Text = _engine.Status
                + (mode.HasValue ? " · EC 就绪" : " · EC 被占用，稍后自动重试")
                + " · " + gpuState
                + (_trayError is null ? "" : " · 托盘失败：" + _trayError);
            BatteryText.Text = snap.batt + (_trayError is null ? (_promoted ? " · 托盘常驻" : " · 托盘在溢出区，关窗不退出") : " · 托盘不可用");
            CountdownText.Text = _engine.Forced ? "剩余 " + _engine.ForcedLeftSec + " 秒" : "未启用";
            CountdownBadge.Background = _engine.Forced ? ForcedBg : (Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"];
            CountdownText.Foreground = _engine.Forced ? ForcedFg : (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];

            _cpuBand.SetMarker(cpu, "CPU");
            _gpuBand?.SetMarker(gpuAsleep ? null : gpu, "GPU");

            if (_trayWnd != IntPtr.Zero)
                TraySetTip("ProArt 性能控制台 CPU " + CpuText.Text + " " + ModeText.Text);
        }
        finally { _polling = false; }
    }

    // ---------- 控件事件 ----------
    void AutoSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        Config.AutoEnabled = AutoSwitch.IsOn;
        Config.Save();
    }

    void TurboSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        Config.AllowTurbo = TurboSwitch.IsOn;
        Config.Save();
        _cpuBand.Rebuild();
        _gpuBand?.Rebuild();
    }

    void GpuSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        Config.UseGpu = GpuSwitch.IsOn;
        Config.Save();
    }

    void AcSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        Config.OnlyOnAc = AcSwitch.IsOn;
        Config.Save();
    }

    void BootSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        try { Autostart.Set(BootSwitch.IsOn); } catch { BootSwitch.IsOn = false; }
    }

    void DwellBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncing || double.IsNaN(args.NewValue)) return;
        Config.MinDwellSec = (int)args.NewValue;
        MarkDirty();
    }

    void ConfirmUpBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncing || double.IsNaN(args.NewValue)) return;
        Config.ConfirmUpSec = (int)args.NewValue;
        MarkDirty();
    }

    void ConfirmDownBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncing || double.IsNaN(args.NewValue)) return;
        Config.ConfirmDownSec = (int)args.NewValue;
        MarkDirty();
    }

    void TimedBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncing || double.IsNaN(args.NewValue)) return;
        Config.TimedTurboSec = (int)args.NewValue;
        MarkDirty();
    }

    void GpuEngageBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncing || double.IsNaN(args.NewValue)) return;
        Config.GpuEngageC = (int)args.NewValue;
        MarkDirty();
    }

    void Manual_Quiet(object sender, RoutedEventArgs e) => _engine.ManualSet(1);
    void Manual_Balanced(object sender, RoutedEventArgs e) => _engine.ManualSet(2);
    void Manual_Turbo(object sender, RoutedEventArgs e) => _engine.ManualSet(3);
    void StartTimed(object sender, RoutedEventArgs e) => _engine.StartTimed(Config.TimedTurboSec);
    void CancelTimed(object sender, RoutedEventArgs e) => _engine.CancelTimed();
    void Quick_30(object sender, RoutedEventArgs e) => Start(30);
    void Quick_60(object sender, RoutedEventArgs e) => Start(60);
    void Quick_120(object sender, RoutedEventArgs e) => Start(120);
    void Quick_300(object sender, RoutedEventArgs e) => Start(300);

    void Start(int sec)
    {
        _syncing = true;
        TimedBox.Value = sec;
        _syncing = false;
        Config.TimedTurboSec = sec;
        Config.Save();
        _engine.StartTimed(sec);
    }

    void ResetDefaults(object sender, RoutedEventArgs e)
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
        StatusText.Text = "已填入默认值，点“保存设定”写入配置";
    }

    bool _dirty;

    void SetDirty(bool dirty)
    {
        _dirty = dirty;
        if (DirtyHint is not null) DirtyHint.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        if (TitleDirtyBadge is not null) TitleDirtyBadge.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        if (DiscardBtn is not null) DiscardBtn.IsEnabled = dirty;
    }

    void MarkDirty() => SetDirty(true);

    void RefreshNumericBoxes()
    {
        _syncing = true;
        GpuEngageBox.Value = Config.GpuEngageC;
        ConfirmUpBox.Value = Config.ConfirmUpSec;
        ConfirmDownBox.Value = Config.ConfirmDownSec;
        DwellBox.Value = Config.MinDwellSec;
        TimedBox.Value = Config.TimedTurboSec;
        _syncing = false;
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        Config.Save();
        SetDirty(false);
        StatusText.Text = "设定已保存";
    }

    void Discard_Click(object sender, RoutedEventArgs e)
    {
        Config.Load();
        SetDirty(false);
        SyncSwitches();
        RefreshNumericBoxes();
        _cpuBand.Rebuild();
        _gpuBand?.Rebuild();
        StatusText.Text = "已放弃未保存的改动";
    }

    void ExitApp(object sender, RoutedEventArgs e) => ExitAppNow();

    public void ShowWindow()
    {
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.Show();
        ShowWindowAsync(hwnd, 9 /*SW_RESTORE*/);
        Activate();
        SetForegroundWindow(hwnd);
        _cpuBand.Rebuild();
        _gpuBand?.Rebuild();
    }

    void ExitAppNow()
    {
        _reallyExit = true;
        RememberWindow();
        Config.Save();
        TrayRemove();
        FreeIcons();
        Application.Current.Exit();
    }

    void RememberWindow()
    {
        try
        {
            var s = AppWindow.Size;
            var q = AppWindow.Position;
            if (s.Width > 500 && s.Height > 400)
            {
                Config.WinW = s.Width; Config.WinH = s.Height; Config.WinX = q.X; Config.WinY = q.Y;
            }
        }
        catch { }
    }

    // 按所在显示器工作区 + 实际 DPI 计算初始尺寸；有记忆则还原并夹回屏幕内
    void SizeAndPlaceWindow()
    {
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        double scale = 1.0;
        try
        {
            uint dpi = GetDpiForWindow(hwnd);
            if (dpi > 0) scale = dpi / 96.0;
        }
        catch { }

        int workL = 0, workT = 0, workW = 1920, workH = 1040;
        try
        {
            var mon = MonitorFromWindow(hwnd, 2 /*MONITOR_DEFAULTTONEAREST*/);
            var mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf<MONITORINFO>();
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
            // 按 1240×890 DIP 换算为物理像素，常规窗口完整展示且不留多余滚动条
            w = Math.Min((int)Math.Round(1240 * scale), workW - 36);
            h = Math.Min((int)Math.Round(890 * scale), workH - 36);
            x = workL + (workW - w) / 2;
            y = workT + (workH - h) / 2;
        }
        try { AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(x, y, w, h)); } catch { }
    }

    IntPtr _iconSmall = IntPtr.Zero, _iconBig = IntPtr.Zero;

    // 任务栏按钮和标题栏的图标：必须显式 WM_SETICON + 设 AppUserModelID，
    // 否则未打包 WinUI 应用会沿用宿主默认占位图
    void SetWindowIcon()
    {
        try
        {
            string ico = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "tray.ico");
            _iconSmall = LoadImageW(IntPtr.Zero, ico, 1 /*IMAGE_ICON*/, 16, 16, 0x10 /*LR_LOADFROMFILE*/);
            _iconBig = LoadImageW(IntPtr.Zero, ico, 1, 32, 32, 0x10);
            if (_iconSmall == IntPtr.Zero) _iconSmall = _iconBig;
            if (_iconBig == IntPtr.Zero) _iconBig = _iconSmall;
            if (_iconBig == IntPtr.Zero) return;

            IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            SendMessageW(hwnd, WM_SETICON, new IntPtr(1 /*ICON_SMALL*/), _iconSmall);
            SendMessageW(hwnd, WM_SETICON, new IntPtr(2 /*ICON_BIG*/), _iconBig);
        }
        catch { }
    }

    void FreeIcons()
    {
        try
        {
            if (_iconSmall != IntPtr.Zero) DestroyIcon(_iconSmall);
            if (_iconBig != IntPtr.Zero && _iconBig != _iconSmall) DestroyIcon(_iconBig);
            _iconSmall = _iconBig = IntPtr.Zero;
        }
        catch { }
    }

        // ---------- 系统托盘（纯 Win32，不依赖第三方包） ----------
    void InitTray()
    {
        try
        {
            IntPtr hInst = GetModuleHandleW(null);
            _wndProcKeepAlive = WndProc;
            string ico = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "tray.ico");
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

            // Win11 新托盘不认 HWND_MESSAGE，这里用真正的隐藏顶层窗口（不加 WS_VISIBLE，不进任务栏）
            _trayWnd = CreateWindowExW(0, "AsusFanStudioTrayWnd", "AsusFanStudioTray",
                0x80000000 /*WS_POPUP*/, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);
            if (_trayWnd == IntPtr.Zero) throw new Exception("创建托盘宿主窗口失败 err=" + Marshal.GetLastWin32Error());

            _wmTaskbarCreated = RegisterWindowMessageW("TaskbarCreated");
            RegisterHotKey(_trayWnd, 1, 0x0002 | 0x0008 /*CTRL|ALT*/, 0x31);
            RegisterHotKey(_trayWnd, 2, 0x0002 | 0x0008, 0x32);
            RegisterHotKey(_trayWnd, 3, 0x0002 | 0x0008, 0x33);

            if (!TryAddTrayIcon())
                RetryAddTrayIconAsync();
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
            await System.Threading.Tasks.Task.Delay(ms);
            if (_reallyExit || _trayAdded || _trayWnd == IntPtr.Zero) return;
            if (TryAddTrayIcon()) return;
        }
    }

    bool _promoted;

    // Win11 把每个托盘图标的可见性记在 HKCU\Control Panel\NotifyIconSettings 下，
    // 用我们宿主窗口句柄匹配到那一项，写 IsPromoted=1 让它直接显示在任务栏上
    void PromoteTrayIcon()
    {
        _ = System.Threading.Tasks.Task.Delay(2000).ContinueWith(_ =>
        {
            try
            {
                using var root = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Control Panel\NotifyIconSettings", true);
                if (root is null) return;
                foreach (string name in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(name, true);
                    if (k?.GetValue("Hwnd") is not byte[] hw || hw.Length < 8) continue;
                    if (BitConverter.ToInt64(hw, 0) != _trayWnd.ToInt64()) continue;
                    k.SetValue("IsPromoted", 1, Microsoft.Win32.RegistryValueKind.DWord);
                    _promoted = true;
                    break;
                }
            }
            catch { }
        });
    }

    NID BuildNid(IntPtr hIcon, string tip)
    {
        var n = new NID();
        n.cbSize = (uint)Marshal.SizeOf<NID>();
        n.hwnd = _trayWnd;
        n.uID = 1;
        n.uFlags = 0x1 | 0x2 | 0x4; // MESSAGE | ICON | TIP
        n.uCallbackMessage = WM_TRAY;
        n.hIcon = hIcon;
        n.szTip = tip;
        return n;
    }

    string _lastTip;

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
            var n = new NID { cbSize = (uint)Marshal.SizeOf<NID>(), hwnd = _trayWnd, uID = 1 };
            Shell_NotifyIconW(2 /*NIM_DELETE*/, ref n);
            DestroyWindow(_trayWnd);
            _trayWnd = IntPtr.Zero;
        }
        catch { }
    }

    IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (_wmTaskbarCreated != 0 && msg == _wmTaskbarCreated)
        {
            _trayAdded = false;
            _ui.TryEnqueue(() => TryAddTrayIcon());
            return IntPtr.Zero;
        }
        if (msg == WM_HOTKEY)
        {
            int id = (int)(long)wParam;
            if (id >= 1 && id <= 3) _ui.TryEnqueue(() => _engine.ManualSet(id));
            return IntPtr.Zero;
        }
        if (msg == WM_TRAY)
        {
            uint ev = unchecked((uint)(long)lParam);
            if (ev == WM_LBUTTONUP || ev == WM_LBUTTONDBLCLK) _ui.TryEnqueue(ShowWindow);
            else if (ev == WM_RBUTTONUP) _ui.TryEnqueue(ShowTrayMenu);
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
            // MF_STRING 是 0：之前写成 0x3 等于同时给了 MF_GRAYED(0x1)|MF_DISABLED(0x2)，整张菜单全灰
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
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern bool Shell_NotifyIconW(uint dwMessage, ref NID lpData);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern ushort RegisterClassExW(ref WNDCLASSEXW lpwcx);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(uint exStyle, string cls, string title, uint style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr hInst, IntPtr param);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool AppendMenuW(IntPtr menu, uint flags, IntPtr id, string text);
    [DllImport("user32.dll")] static extern uint CheckMenuItem(IntPtr menu, uint id, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")]
    static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr lptpm);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string lpString);
}
