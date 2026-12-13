using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

public sealed partial class Converter : Form
{
    static readonly CultureInfo Numbers = CultureInfo.InvariantCulture;
    static readonly int[] SpeedCaps = { 2, 8, 24 };

    readonly ProfileStore store;
    readonly GameNameBox source = new GameNameBox(), target = new GameNameBox();
    readonly ComboBox speed = MenuBox();
    readonly ComboBox viewMode = MenuBox(), startMode = MenuBox();
    readonly ViewKeyBox viewKey = new ViewKeyBox();
    Label settingCaption, sourceCaption, viewHint;
    bool fillingEditor;
    readonly TextBox sourceSetting = new TextBox();
    readonly ComboBox sourceDpi = DpiMenu(), targetDpi = DpiMenu();
    readonly TextBox gameName = new TextBox(), measuredSetting = new TextBox(), measuredDpi = new TextBox();
    readonly Label sourceInfo = new Label(), targetInfo = new Label();
    readonly Label status = new Label(), footer = new Label();
    string resultText = "", formulaText = "";
    Button swap, copy, copyFormula, begin, autoBegin, countdownBegin, cancel;
    readonly MeasurementOverlay overlay = new MeasurementOverlay();
    readonly Timer hideOverlay = new Timer { Interval = 7500 };
    AutoMeasurement automatic;
    string automaticDetails;
    Measurement measurement;
    GameProfile pending;
    ConversionResult current;
    int measureFor = -1;
    bool updating, dirty;

    static ComboBox MenuBox() { return new UiCombo(); }

    static ComboBox DpiMenu()
    {
        ComboBox box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
        box.Items.AddRange(new object[] { "400", "800", "1200", "1600", "2400", "3200" });
        return box;
    }

    public Converter() : this(new ProfileStore()) { }

    internal Converter(ProfileStore profileStore)
    {
        store = profileStore;
        CreateWorkspace();
        hideOverlay.Tick += delegate { hideOverlay.Stop(); overlay.Hide(); };
        string error = null;
        try { store.Load(); }
        catch (Exception ex) { error = ex.Message; }
        updating = true;
        RebuildChoices(store.LastSource, store.LastTarget);
        RestoreInputs(true, true);
        speed.SelectedIndex = store.SpeedIndex;
        GameProfile latest = null;
        foreach (GameProfile p in store.Profiles)
            if (latest == null || p.MeasuredUtc > latest.MeasuredUtc) latest = p;
        FillEditor(latest);
        SelectPage(latest == null ? 1 : 0);
        updating = false;
        Recalculate();
        if (error != null)
        {
            loadFailed = true;
            SaveIssue(error);
            begin.Enabled = autoBegin.Enabled = countdownBegin.Enabled = false;
            status.Text = "无法读取配置，暂时不能保存测量。请检查配置文件并重启。";
            RefreshWriteHint();
            Recalculate();
        }
        StartLayout();
    }

    void ConnectEditor()
    {
        source.TextChanged += delegate { GameNameChanged(0); };
        target.TextChanged += delegate { GameNameChanged(1); };
        foreach (Control field in new Control[] { sourceSetting, sourceDpi, targetDpi })
            field.TextChanged += delegate { if (!updating) Changed(); };
        speed.Items.AddRange(new string[] { "慢   125 步/秒", "中   500 步/秒", "快   1500 步/秒" });
        speed.SelectedIndexChanged += delegate { if (!updating) dirty = true; };
        viewMode.Items.AddRange(new object[] { "普通视角", "开镜 · 长按", "开镜 · 按一下切换" });
        startMode.Items.AddRange(new object[] { "自动选点", "使用当前画面" });
        viewMode.SelectedIndexChanged += delegate { SwitchView(); };
        startMode.SelectedIndexChanged += delegate { UpdateHint(); };
        gameName.TextChanged += delegate { if (!fillingEditor) RefreshWriteHint(); };
    }
    void OpenFolder()
    {
        try {
            string dir = Path.GetDirectoryName(store.FilePath);
            Directory.CreateDirectory(dir);
            string args = File.Exists(store.FilePath) ? "/select,\"" + store.FilePath + "\"" : "\"" + dir + "\"";
            Process.Start("explorer.exe", args);
        } catch (Exception ex) { footer.Text = "无法打开目录：" + ex.Message; }
    }
    void RebuildChoices(string first, string second)
    {
        ClosePicker();
        choices = store.Profiles;
        history.LoadProfiles(choices);
        source.Text = first ?? "";
        target.Text = second ?? "";
        source.MatchedName = SavedName(source);
        target.MatchedName = SavedName(target);
    }
    void UseProfile(GameProfile p, int side)
    {
        if (p == null || pending != null) return;
        updating = true;
        GameBox(side).Text = p.Name;
        SetDefaults(side);
        updating = false;
        Changed();
        SelectPage(0);
        footer.Text = "已将「" + p.Name + "」设为" + (side == 0 ? "原游戏" : "目标游戏");
    }
    static bool PositiveDecimal(TextBox field, out decimal n)
    {
        return decimal.TryParse(field.Text.Trim(), NumberStyles.AllowDecimalPoint, Numbers, out n) && n > 0;
    }
    static bool PositiveDpi(Control field, out int n)
    {
        return int.TryParse(field.Text.Trim(), NumberStyles.None, Numbers, out n) && n > 0;
    }
    void SetDefaults(int side)
    {
        GameProfile p = Selected(side == 0 ? source : target);
        if (side == 0) sourceSetting.Text = p == null ? "" : p.Sensitivity.ToString(Numbers);
        SetDpi(side == 0 ? sourceDpi : targetDpi, p == null ? "" : p.Dpi.ToString(Numbers));
    }
    static void SetDpi(ComboBox box, string value)
    {
        box.Text = value;
        if (box.IsHandleCreated && !box.ContainsFocus) box.SelectionLength = 0;
    }
    void RestoreInputs(bool first, bool second)
    {
        if (first)
        {
            SetDefaults(0);
            if (Selected(source) != null && store.SourcePlaySensitivity > 0)
                sourceSetting.Text = store.SourcePlaySensitivity.ToString(Numbers);
            if (Selected(source) != null && store.SourcePlayDpi > 0)
                SetDpi(sourceDpi, store.SourcePlayDpi.ToString(Numbers));
        }
        if (second)
        {
            SetDefaults(1);
            if (Selected(target) != null) SetDpi(targetDpi, store.OutputDpi.ToString(Numbers));
        }
    }
    static string Summary(GameProfile p, string text)
    {
        if (p == null) return String.IsNullOrWhiteSpace(text) ?
            "输入游戏名，或点右侧箭头选记录" : "新游戏 · 按 Enter 打开实测设置";
        return "实测灵敏度 " + p.Sensitivity.ToString(Numbers) + "  ·  " + p.Counts + " 步/圈";
    }
    void Changed() { dirty = true; Recalculate(); }
    void Recalculate()
    {
        GameProfile a = Selected(source), b = Selected(target);
        sourceInfo.Text = Summary(a, source.Text);
        targetInfo.Text = Summary(b, target.Text);
        UpdateSide(0, a);
        UpdateSide(1, b);
        sourceCaption.Text = a != null && a.ViewMode != 0 ? "开镜灵敏度 / 倍率" : "当前灵敏度";
        resultBand.Caption = b != null && b.ViewMode != 0 ? "目标开镜灵敏度 / 倍率" : "目标灵敏度";
        current = null;
        resultText = "—";
        decimal s;
        int d1, d2;
        bool validSetting = PositiveDecimal(sourceSetting, out s);
        bool validSourceDpi = PositiveDpi(sourceDpi, out d1);
        bool validTargetDpi = PositiveDpi(targetDpi, out d2);
        fields[sourceSetting].Invalid = a != null && !validSetting;
        fields[sourceDpi].Invalid = a != null && !validSourceDpi;
        fields[targetDpi].Invalid = b != null && !validTargetDpi;
        if ((a == null && source.Text.Trim().Length > 0) || (b == null && target.Text.Trim().Length > 0))
            formulaText = "新游戏需要先测量转身一圈的步数。点击对应卡片的「实测」，完成后会自动填入记录。";
        else if (a == null || b == null) formulaText = choices.Length == 0 ?
            "还没有游戏记录。输入游戏名称，点击「实测」开始。" :
            "请先选择" + (a == null && b == null ? "原游戏和目标游戏" : a == null ? "原游戏" : "目标游戏") + "。只更换 DPI 时，两边选同一条记录即可。";
        else if (!validSetting) formulaText = "原游戏的当前灵敏度要大于 0，例如 0.65。";
        else if (!validSourceDpi || !validTargetDpi)
            formulaText = (!validSourceDpi ? "原游戏" : "目标游戏") + "的鼠标 DPI 请填写正整数，例如 1600。";
        else
        {
            try {
                current = Conversion.Calculate(a, b, s, d1, d2);
                resultText = Conversion.Format(current.Sensitivity);
                formulaText = current.Formula + "\r\n适用于转速与设置值成正比的游戏，按转身一圈的鼠标距离换算。" +
                    (a.ViewMode == 0 && b.ViewMode == 0 ? "" : "\r\n开镜倍率换算时，请保持各自实测时的基础灵敏度和倍镜不变。");
            } catch (ArgumentException ex) { formulaText = ex.Message; }
        }
        RefreshResult(a, b, s, d1, d2);
        swap.Enabled = copy.Enabled = copyFormula.Enabled = current != null && pending == null && quickSide < 0;
    }
    void CopyText(string text)
    {
        try { Clipboard.SetText(text); footer.Text = "已复制。"; }
        catch (System.Runtime.InteropServices.ExternalException) { footer.Text = "剪贴板正忙，请重试。"; }
    }
    void SwapGames()
    {
        if (current == null) return;
        string oldSource = source.Text;
        string oldDpi = sourceDpi.Text;
        decimal oldResult = current.Sensitivity;
        updating = true;
        source.Text = target.Text;
        target.Text = oldSource;
        SetDpi(sourceDpi, targetDpi.Text);
        SetDpi(targetDpi, oldDpi);
        sourceSetting.Text = oldResult.ToString(Numbers);
        updating = false;
        Changed();
    }
    void EditFor(int side)
    {
        if (pending != null || loadFailed) return;
        bool keepSettings = quickSide == side;
        CloseQuick();
        measureFor = side;
        if (!keepSettings) LoadSideSettings(side);
        status.Text = "准备测量" + (side == 0 ? "原游戏" : "目标游戏") + "，保存后将用于本次换算。";
        SelectPage(1);
        gameName.Focus();
    }
    string EditorName()
    {
        return gameName.Text.Trim() + (viewMode.SelectedIndex > 0 ? GameProfile.ScopeSuffix : "");
    }

    void RefreshWriteHint()
    {
        if (writeHint == null) return;
        bool existing = gameName.Text.Trim().Length > 0 && store.Find(EditorName()) != null;
        writeHint.Text = loadFailed ? "配置不可用" : existing ? "复测将更新这条记录" : "另存为新记录";
        writeHint.ForeColor = loadFailed ? Design.Danger : existing ? Color.FromArgb(149, 85, 18) : Design.Accent;
        tips.SetToolTip(writeHint, existing ? "记录名称和视角已存在。如需保留原记录，请改名。" : "普通视角和开镜分别保存。");
    }
    void FillEditor(GameProfile p)
    {
        fillingEditor = true;
        gameName.Text = p == null ? "" : p.GameName;
        measuredDpi.Text = p == null ? "800" : p.Dpi.ToString(Numbers);
        measuredSetting.Text = p == null ? "1" : p.Sensitivity.ToString(Numbers);
        viewMode.SelectedIndex = p == null ? 0 : p.ViewMode;
        startMode.SelectedIndex = p != null && p.UseCurrentStart ? 1 : 0;
        viewKey.Value = p != null && ViewKeyBox.Allowed((Keys)p.ViewKey) ? (Keys)p.ViewKey : Keys.RButton;
        fillingEditor = false;
        UpdateViewEditor();
    }
    int displayedMode;
    void UpdateViewEditor()
    {
        if (fillingEditor) return;
        bool scoped = viewMode.SelectedIndex > 0;
        viewKey.Enabled = scoped && pending == null;
        settingCaption.Text = scoped ? "开镜灵敏度 / 倍率" : "游戏灵敏度";
        RefreshWriteHint();
        UpdateHint();
        displayedMode = viewMode.SelectedIndex;
    }
    void SwitchView()
    {
        if (fillingEditor) return;
        bool scoped = viewMode.SelectedIndex > 0;
        if (scoped != (displayedMode > 0))
        {
            string name = gameName.Text.Trim();
            GameProfile p = store.Find(name + (scoped ? GameProfile.ScopeSuffix : ""));
            if (p != null && (p.ViewMode != 0) == scoped)
            {
                measuredSetting.Text = p.Sensitivity.ToString(Numbers);
                measuredDpi.Text = p.Dpi.ToString(Numbers);
                startMode.SelectedIndex = p.UseCurrentStart ? 1 : 0;
                if (scoped && ViewKeyBox.Allowed((Keys)p.ViewKey)) viewKey.Value = (Keys)p.ViewKey;
            }
            else measuredSetting.Clear();
            status.Text = scoped ? "请填写游戏中的开镜灵敏度或倍率。" : "请核对当前普通视角的灵敏度。";
        }
        UpdateViewEditor();
    }
    void StartMeasurement() { ArmMeasurement(false); }

    void ArmMeasurement(bool useAuto, bool countdown = false)
    {
        if (pending != null || loadFailed) return;
        ClosePicker();
        if (quickSide >= 0) measureFor = quickSide;
        decimal s;
        int dpi;
        string name = gameName.Text.Trim();
        if (name.Length == 0)
        {
            status.Text = "请输入正在测试的游戏名称。";
            if (quickSide >= 0) GameBox(quickSide).Focus(); else gameName.Focus();
            return;
        }
        if (!PositiveDecimal(measuredSetting, out s) || !PositiveDpi(measuredDpi, out dpi))
        { status.Text = "测量需要正数灵敏度和正整数 DPI。"; return; }
        int mode = viewMode.SelectedIndex;
        bool scoped = mode > 0;
        if (scoped) name += GameProfile.ScopeSuffix;
        GameProfile previous = store.Find(name);
        if (previous != null && (previous.ViewMode != 0) != scoped)
        { status.Text = "该名称已用于其他视角，请换一个名称。"; return; }
        bool chooseGame = useAuto && (countdown || scoped);
        IntPtr targetWindow = chooseGame ? GamePicker.Choose(this, countdown) : IntPtr.Zero;
        if (chooseGame && targetWindow == IntPtr.Zero) return;
        if (measurement == null)
        {
            measurement = new Measurement(Handle);
            measurement.WindowSelected += PositionOverlay;
            measurement.Progress += delegate(long n) { ShowProgress("转满一圈并对齐起点", n, 0, -1); };
            measurement.Status += delegate(string msg) { ShowProgress(msg, 0, 0, -1); };
            measurement.Saved += SampleSaved;
            measurement.Cancelled += MeasurementCancelled;
            automatic = new AutoMeasurement(Handle);
            automatic.WindowSelected += PositionOverlay;
            automatic.Scanning += delegate { overlay.SetScanning(true); };
            automatic.MatchesChanged += overlay.SetMatches;
            automatic.Progress += delegate(string msg, int n, int round, int confidence) {
                ShowProgress(msg, n, round, confidence);
            };
            automatic.Saved += delegate(TurnResult result) {
                pending.AutoScore = result.Score;
                pending.Matches = result.Matches;
                pending.Samples = result.Samples;
                overlay.SetMatches(result.Matches);
                automaticDetails = "三圈 " + result.Samples + " 步，可信度 " + result.Score + " 分";
                overlay.UpdateStatus("已完成复测", result.Counts, 3, -1);
                SampleSaved(result.Counts);
            };
            automatic.Cancelled += MeasurementCancelled;
        }
        string error;
        int cap = SpeedCaps[speed.SelectedIndex];
        if (useAuto) automatic.Configure(startMode.SelectedIndex == 0, mode, viewKey.Value);
        bool armed = countdown ? automatic.StartCountdown(cap, targetWindow, out error) :
            chooseGame ? automatic.StartBound(cap, targetWindow, out error) :
            useAuto ? automatic.Start(cap, out error) : measurement.Start(cap, out error);
        if (!armed) { status.Text = error; return; }
        automaticDetails = null;
        pending = new GameProfile {
            Name = name, Sensitivity = s, Dpi = dpi, ViewMode = mode,
            ViewKey = scoped ? (int)viewKey.Value : 0, UseCurrentStart = startMode.SelectedIndex == 1
        };
        LockMeasurement(true);
        hideOverlay.Stop();
        overlay.Present(Screen.FromControl(this).WorkingArea, name, useAuto, countdown);
        string prep = scoped ? "请保持未开镜，" : "";
        status.Text = countdown ? prep + "30 秒内切回游戏，3 秒后开始。" :
            useAuto ? prep + "切回游戏站定后按 F8 开始。" :
            (scoped ? "请自行开镜，" : "切回游戏，") + "F6 左转，F7 右转。";
        overlay.UpdateStatus(status.Text, 0, 0, -1);
        footer.Text = useAuto && scoped ? "程序将" + (mode == 1 ? "长按" : "单击") + viewKey.Text +
            "。中途切换窗口后请自行检查开镜状态。" : "测量过程中请勿移动鼠标，按 F10 取消。";
    }

    void PositionOverlay(IntPtr window)
    {
        overlay.Reposition(ScreenCapture.GameBounds(window));
    }

    void ShowProgress(string message, long n, int round, int confidence)
    {
        if (pending == null) return;
        status.Text = message + (n == 0 ? "" : "  ·  " + n + " 步");
        overlay.UpdateStatus(message, n, round, confidence);
    }

    void CancelMeasurement()
    {
        if (automatic != null && automatic.Active) automatic.Cancel();
        else if (measurement != null) measurement.Cancel();
    }

    void MeasurementCancelled(string reason)
    {
        measureFor = -1;
        pending = null;
        LockMeasurement(false);
        CloseQuick();
        status.Text = reason;
        footer.Text = reason;
        overlay.ShowResult(reason, false);
        hideOverlay.Start();
    }

    void LockMeasurement(bool locked)
    {
        updateButton.Enabled = !locked;
        begin.Enabled = autoBegin.Enabled = countdownBegin.Enabled = gameName.Enabled = measuredSetting.Enabled = measuredDpi.Enabled = speed.Enabled = !locked;
        viewMode.Enabled = startMode.Enabled = !locked;
        viewKey.Enabled = !locked && viewMode.SelectedIndex > 0;
        cancel.Enabled = locked;
        nav[0].Enabled = nav[1].Enabled = nav[2].Enabled = !locked;
        from.Enabled = to.Enabled = quickMore.Enabled = quickClose.Enabled = !locked;
        cancel.Visible = locked;
        begin.Visible = autoBegin.Visible = countdownBegin.Visible = !locked;
        activity.Active = locked;
        activity.Invalidate();
        if (quickSide >= 0) Arrange();
        Recalculate();
    }
    void SampleSaved(long counts)
    {
        GameProfile p = pending;
        pending = null;
        if (p == null) return;
        p.Counts = counts; p.MeasuredUtc = DateTime.UtcNow;
        string first = SavedName(source), second = SavedName(target);
        GameProfile previous = store.Find(p.Name);
        bool wasFirst = String.Equals(first, p.Name, StringComparison.OrdinalIgnoreCase);
        bool wasSecond = String.Equals(second, p.Name, StringComparison.OrdinalIgnoreCase);
        bool setFirst = measureFor == 0 || (measureFor < 0 && first == null);
        bool setSecond = measureFor == 1 || (measureFor < 0 && !setFirst && (second == null || previous == null) && !wasFirst);
        // Only use defaults on the requested side. A remeasurement from history
        // updates values that still match the old defaults, preserving overrides.
        bool refreshFirst = measureFor < 0 && wasFirst && previous != null;
        bool refreshSecond = measureFor < 0 && wasSecond && previous != null;
        measureFor = -1;
        string summary = automaticDetails ?? (counts + " 步 / 圈");
        try
        {
            store.Commit(next => {
                ReadSettings(next);
                next.Upsert(p);
                if (setFirst) next.LastSource = p.Name;
                if (setSecond) next.LastTarget = p.Name;
                if (setFirst || (refreshFirst && next.SourcePlaySensitivity == previous.Sensitivity))
                    next.SourcePlaySensitivity = p.Sensitivity;
                if (setFirst || (refreshFirst && next.SourcePlayDpi == previous.Dpi)) next.SourcePlayDpi = p.Dpi;
                if (setSecond || (refreshSecond && next.OutputDpi == previous.Dpi)) next.OutputDpi = p.Dpi;
            });
        }
        catch (Exception ex)
        {
            LockMeasurement(false);
            status.Text = "未保存 · " + summary;
            SaveIssue("测量未保存。" + ex.Message);
            overlay.ShowResult("配置未写入磁盘，请查看主窗口。", false);
            hideOverlay.Start();
            return;
        }
        ExcludeRecreatedRecord(p.Name);
        CloseQuick();
        ApplyRecordChange(setFirst || refreshFirst, setSecond || refreshSecond);
        history.SelectRecord(p.Name);
        LockMeasurement(false);
        status.Text = "已保存 · " + summary;
        if (p.AutoScore == 0) overlay.UpdateStatus("已完成测量", counts, 0, -1);
        overlay.ShowResult(status.Text, true);
        hideOverlay.Start();
        footer.Text = p.Name + "　" + summary;
        if (current != null && (setFirst || setSecond || wasFirst || wasSecond)) SelectPage(0);
        else if (current == null) footer.Text = "已保存 " + p.Name + "。可输入另一款游戏的名称，继续测量。";
    }
    void ReadSettings(ProfileStore next)
    {
        decimal s;
        int dpi;
        next.LastSource = SavedName(source) ?? "";
        next.LastTarget = SavedName(target) ?? "";
        next.SourcePlaySensitivity = PositiveDecimal(sourceSetting, out s) ? s : 0;
        next.SourcePlayDpi = PositiveDpi(sourceDpi, out dpi) ? dpi : 0;
        if (PositiveDpi(targetDpi, out dpi)) next.OutputDpi = dpi;
        else if (Selected(target) != null) next.OutputDpi = Selected(target).Dpi;
        next.SpeedIndex = speed.SelectedIndex;
    }
    bool SaveSettings()
    {
        if (!dirty || loadFailed) return true;
        try { store.Commit(ReadSettings); dirty = false; SaveIssue(null); return true; }
        catch (Exception ex) { SaveIssue("配置未写入磁盘。" + ex.Message); return false; }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && measurement != null)
        {
            int key = m.WParam.ToInt32();
            if (automatic.HandleHotkey(key) || measurement.HandleHotkey(key)) return;
        }
        base.WndProc(ref m);
        if (m.Msg == 0x02E0 && !IsDisposed)
            ChangeDpi(m.WParam.ToInt32() & 65535);
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel && !SaveSettings() && e.CloseReason == CloseReason.UserClosing)
            e.Cancel = MessageBox.Show(this, footer.Text + "\n仍要退出吗？", "配置尚未保存",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopUpdateCheck();
            if (automatic != null) automatic.Dispose();
            if (measurement != null) measurement.Dispose();
            hideOverlay.Dispose();
            overlay.Dispose();
            DisposeDesign();
        }
        base.Dispose(disposing);
    }
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    [STAThread]
    public static void Main()
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
        catch (EntryPointNotFoundException) { SetProcessDPIAware(); }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Converter());
    }
}
