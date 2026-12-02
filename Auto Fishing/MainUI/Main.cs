using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Auto_Fishing
{

    public partial class Main : Form
    {
        public Main()
        {
            InitializeComponent();
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const int HOTKEY_ID_F7 = 0x1000;
        private const uint VK_F7 = 0x76;
        private const int WM_HOTKEY = 0x0312;
        private const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;

        private bool _hotkeyF7Registered = false;

        // ========== 运行时间计时 ==========
        private DateTime _scriptStartTime = DateTime.MinValue;   // 脚本启动时刻
        private DateTime _scriptStopTime = DateTime.MinValue;    // 脚本停止时刻（用于停止后保留显示）
        private bool _scriptWasStarted = false;                  // 是否启动过（用于区分"从未开始"和"已停止"）
        private const string DLL_NAME = "Zero_Core.dll";
        private const string WOW_NAME = "WoW";      //不带exe
        private const string WOWCLASSIC_NAME = "WowClassic";      //不带exe

        // 兜底：记录已注入过的 PID（即使模块枚举失败也不重复注入）
        private readonly HashSet<int> _injectedPids = new HashSet<int>();

        // ========== 1.12.1 乌龟服内存偏移常量（全部为模块相对偏移） ==========
        // 绝对地址 0x00B41414 - 模块基址 0x400000 = 0x00741414
        private const int OBJ_MGR_PTR_OFFSET = 0x00741414;
        private const int OBJ_MGR_PLAYER_GUID = 0x00C0;
        private const int OBJ_MGR_FIRST_NODE = 0x00AC;

        private const int OBJ_NODE_GUID = 0x30;
        private const int OBJ_NODE_NEXT = 0x3C;
        private const int OBJ_NODE_DESCRIPTOR = 0x08;

        private const int DESC_ENTRY_ID = 0x0C;
        private const int DESC_HP_CUR = 0x58;
        private const int DESC_HP_MAX = 0x70;
        private const int DESC_LEVEL = 0x88;
        private const int DESC_BYTE0 = 0x90;
        private const int DESC_POWER_CUR_BASE = 0x5C;
        private const int DESC_POWER_MAX_BASE = 0x74;
        private const int DESC_COPPER = 0x1260;

        private const int OBJ_POS_X = 0x9B8;
        private const int OBJ_POS_Y = 0x9BC;
        private const int OBJ_POS_Z = 0x9C0;
        private const int OBJ_FACING = 0x9C4;

        private const int PLAYER_NAME_OFFSET = 0x827D88;
        private const int SERVER_NAME_OFFSET = 0x827FC1;

        // 子版本号偏移和允许的值
        private const int SUB_VERSION_OFFSET = 0x437BFC;
        private const int SUB_VERSION_Vanilla = 5875;
        private const int SUB_VERSION_Turtle = 7272;

        // 字典
        private static readonly string[] RACE_DICT = {
            "NPC","人类","兽人","矮人","暗夜精灵","亡灵","牛头人","侏儒","巨魔","地精","高等精灵"
        };
        private static readonly string[] CLASS_DICT = {
            "未知","战士","圣骑士","猎人","潜行者","牧师","未知","萨满祭司","法师","术士","未知","德鲁伊"
        };
        private static readonly string[] POWER_TYPE_DICT = {
            "法力值","怒气值","集中值","能量值","快乐值"
        };

        private const int PLACEHOLDER_PID = -1;
        private const string PLACEHOLDER_TEXT = "请选择一个进程";

        // ========== 后台线程相关字段 ==========
        private volatile PlayerSnapshot _snapshot = new PlayerSnapshot();
        private Thread _readerThread;
        private volatile bool _readerRunning = false;
        private int _readerIntervalMs = 100;   // 后台读内存间隔（30~50ms 很流畅）
        private volatile int _targetPid = 0;  // 当前要读取的进程 PID（0=不读）

        // 模块基址缓存（按 PID），避免每 tick 都遍历 Process.Modules
        private readonly Dictionary<int, int> _moduleBaseCache = new Dictionary<int, int>();

        private System.Windows.Forms.Timer _uiTimer;

        // ==================== 窗体加载 ====================
        private void Main_Load(object sender, EventArgs e)
        {
            LogHelper.Attach(system_logs);
            // 加载物品数据库
            ItemDbManager.LoadDatabase();

            // 注册全局 F7 热键
            RegisterF7Hotkey();

            // 初始状态同步（如果设计器里默认勾选了）
            this.TopMost = Top_window.Checked;

            system_logs.MouseWheel += SystemLogs_MouseWheel;

            // 日志框右键菜单：只保留"复制"
            var ctx = new ContextMenuStrip();
            ctx.Items.Add("复制", null, (s, ev) => system_logs.Copy());
            system_logs.ContextMenuStrip = ctx;

            // 1. 禁止手动输入
            Selecting_process.DropDownStyle = ComboBoxStyle.DropDownList;

            // 2. 绑定事件
            Selecting_process.MouseDown += Selecting_process_MouseDown;
            Selecting_process.SelectionChangeCommitted += Selecting_process_SelectionChangeCommitted;

            // 3. 加载已有的摧毁名单（如果文件存在）
            LoadDestroyListFromFile();

            // 3. 首次填充进程列表
            RefreshWowProcesses();

            // 4. 启动后台读内存线程
            StartReaderThread();

            // 5. 启动 UI 刷新 Timer（只贴 Label，极轻）
            _uiTimer = new System.Windows.Forms.Timer();
            _uiTimer.Interval = 100;
            _uiTimer.Tick += UiTimer_Tick;
            _uiTimer.Start();
            
        }

        /// <summary>
        /// 扫描所有 wow / wowclassic 进程（去重）
        /// </summary>
        private List<System.Diagnostics.Process> GetAllWowProcesses()
        {
            var result = new List<System.Diagnostics.Process>();
            var seenPids = new HashSet<int>();

            foreach (string name in new[] { WOW_NAME, WOWCLASSIC_NAME })
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
                {
                    if (seenPids.Add(p.Id))   // 同 PID 只加一次
                        result.Add(p);
                    else
                        p.Dispose();
                }
            }

            return result;
        }


        /// <summary>
        /// 读取 wow 进程的子版本号（模块基址 + 0x437BFC，字符串类型）
        /// 读取失败返回 0
        /// </summary>
        private int ReadSubVersion(int pid, int moduleBase)
        {
            if (moduleBase == 0) return 0;

            IntPtr hProcess = MemoryAPI.OpenProcess(MemoryAPI.PROCESS_ALL_ACCESS, false, pid);
            if (hProcess == IntPtr.Zero) return 0;

            try
            {
                string raw = MemoryAPI.ReadString(hProcess, moduleBase + SUB_VERSION_OFFSET, 16);
                if (string.IsNullOrWhiteSpace(raw)) return 0;

                // 只提取开头的连续数字
                var digits = new StringBuilder();
                foreach (char c in raw)
                {
                    if (char.IsDigit(c)) digits.Append(c);
                    else if (digits.Length > 0) break;
                }

                if (digits.Length == 0) return 0;
                if (int.TryParse(digits.ToString(), out int subVersion)) return subVersion;
                return 0;
            }
            catch
            {
                return 0;
            }
            finally
            {
                MemoryAPI.CloseHandle(hProcess);
            }
        }

        /// <summary>
        /// 判断子版本号是否为 5875 或 7272
        /// </summary>
        private bool IsValidSubVersion(int subVersion)
        {
            return subVersion == SUB_VERSION_Vanilla || subVersion == SUB_VERSION_Turtle;
            // 如果需要支持其他版本，后续加：|| subVersion == 子版本号
        }
        private void RegisterF7Hotkey()
        {
            // 先尝试注销（防止重复注册）
            UnregisterHotKey(this.Handle, HOTKEY_ID_F7);

            bool ok = RegisterHotKey(this.Handle, HOTKEY_ID_F7, 0, VK_F7);
            if (ok)
            {
                _hotkeyF7Registered = true;
                LogHelper.Log("F7 全局热键注册成功");
            }
            else
            {
                int err = Marshal.GetLastWin32Error();
                _hotkeyF7Registered = false;

                if (err == ERROR_HOTKEY_ALREADY_REGISTERED)
                {
                    LogHelper.Log("F7 全局热键已被其他程序占用，已退回窗体快捷键模式（仅程序激活时可用）");
                }
                else
                {
                    LogHelper.Log($"F7 全局热键注册失败，错误码: {err}，已退回窗体快捷键模式");
                }
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID_F7)
            {
                // 全局 F7 触发
                if (Start_button.Enabled)
                {
                    Start_button.PerformClick();
                }
                return;
            }

            base.WndProc(ref m);
        }

        private void Top_window_CheckedChanged(object sender, EventArgs e)
        {
            this.TopMost = Top_window.Checked;
            LogHelper.Log(Top_window.Checked ? "窗口已置顶" : "窗口已取消置顶");
        }


        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.F7)
            {
                // 全局热键已注册时，F7 由 WndProc 的 WM_HOTKEY 处理，这里不重复触发
                if (_hotkeyF7Registered)
                    return true;

                if (Start_button.Enabled)
                {
                    Start_button.PerformClick();
                }
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }


        private void SystemLogs_MouseWheel(object sender, MouseEventArgs e)
        {
            const int EM_LINESCROLL = 0x00B6;

            int lines = SystemInformation.MouseWheelScrollLines;
            if (lines <= 0) lines = 3;

            int scrollLines = (e.Delta > 0) ? -lines : lines;

            SendMessage(system_logs.Handle, EM_LINESCROLL, IntPtr.Zero, (IntPtr)scrollLines);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 注销全局热键
            if (_hotkeyF7Registered)
            {
                UnregisterHotKey(this.Handle, HOTKEY_ID_F7);
                _hotkeyF7Registered = false;
            }

            _readerRunning = false;
            _uiTimer?.Stop();

            _scriptRunning = false;
            if (_scriptThread != null && _scriptThread.IsAlive)
            {
                try { _scriptThread.Join(1000); } catch { }
            }

            base.OnFormClosing(e);
        }

        private void TryInjectDll(int pid)
        {
            // 1. 已注入过（兜底记录）→ 直接返回
            lock (_injectedPids)
            {
                if (_injectedPids.Contains(pid)) return;
            }

            // 2. 目标进程里已有 Zero_Core.dll → 标记并返回（防重复）
            if (Injector.IsModuleLoaded(pid, DLL_NAME))
            {
                lock (_injectedPids) _injectedPids.Add(pid);
                return;
            }

            // 3. DLL 文件是否存在
            string dllPath = System.IO.Path.Combine(Application.StartupPath, DLL_NAME);
            if (!System.IO.File.Exists(dllPath))
            {
                MessageBox.Show($"未找到 DLL 文件：\n{dllPath}", "注入失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // 4. 后台线程注入，避免卡 UI
            int targetPid = pid;
            string targetPath = dllPath;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                // 再次检查，避免并发
                lock (_injectedPids)
                {
                    if (_injectedPids.Contains(targetPid)) return;
                }

                int ret = Injector.Inject(targetPid, targetPath);

                if (ret == 0)
                {
                    lock (_injectedPids) _injectedPids.Add(targetPid);
                    LogHelper.Log($"DLL 注入成功 (PID {targetPid})");
                }
                else
                {
                    LogHelper.Log($"DLL 注入失败 (PID {targetPid}, 错误码 {ret})");
                }
            });
        }

        // ==================== ComboBox 事件 ====================

        private void Selecting_process_SelectionChangeCommitted(object sender, EventArgs e)
        {
            if (Selecting_process.SelectedItem is ProcessItem item && item.Pid != PLACEHOLDER_PID)
            {
                _targetPid = item.Pid;
                LogHelper.Log($"已选中进程: {item.DisplayName}");
                // 用户主动选中后，自动注入 DLL
                TryInjectDll(item.Pid);
            }
            else
            {
                _targetPid = 0;
            }

        }

        private void Selecting_process_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                RefreshWowProcesses();
        }

        // ==================== 后台读线程 ====================
        private void StartReaderThread()
        {
            if (_readerRunning) return;
            _readerRunning = true;

            _readerThread = new Thread(ReaderLoop);
            _readerThread.IsBackground = true;
            _readerThread.Name = "WowMemoryReader";
            _readerThread.Start();
        }

        private void ReaderLoop()
        {
            while (_readerRunning)
            {
                int pid = _targetPid;
                if (pid != 0)
                {
                    PlayerSnapshot snap;
                    try
                    {
                        snap = ReadPlayerSnapshot(pid);
                    }
                    catch
                    {
                        snap = new PlayerSnapshot { Valid = false, Timestamp = DateTime.Now };
                    }
                    _snapshot = snap;  // 整体替换，UI 线程读到的是完整对象
                }
                else
                {
                    // 没有选中进程时，也生成一个无效快照，让 UI 清空
                    _snapshot = new PlayerSnapshot { Valid = false, Timestamp = DateTime.Now };
                }

                Thread.Sleep(_readerIntervalMs);
            }
        }

        /// <summary>
        /// 后台线程：读取一次完整的玩家快照。UI 线程绝不调用此方法。
        /// </summary>
        private PlayerSnapshot ReadPlayerSnapshot(int pid)
        {
            var snap = new PlayerSnapshot { Valid = false, Timestamp = DateTime.Now };

            IntPtr hProcess = MemoryAPI.OpenProcess(MemoryAPI.PROCESS_ALL_ACCESS, false, pid);
            if (hProcess == IntPtr.Zero) return snap;

            try
            {
                int moduleBase = GetModuleBaseAddressCached(pid);
                if (moduleBase == 0) return snap;

                if (!TryGetPlayerBases(hProcess, moduleBase, out int objBase, out int descBase))
                    return snap;

                snap.ObjBase = objBase;
                snap.DescBase = descBase;

                snap.CharName = MemoryAPI.ReadString(hProcess, moduleBase + PLAYER_NAME_OFFSET, 32);
                snap.ServerName = MemoryAPI.ReadString(hProcess, moduleBase + SERVER_NAME_OFFSET, 64);
                if (string.IsNullOrWhiteSpace(snap.CharName)) snap.CharName = "未知";
                if (string.IsNullOrWhiteSpace(snap.ServerName)) snap.ServerName = "未知服务器";

                snap.Level = MemoryAPI.ReadInteger(hProcess, descBase + DESC_LEVEL);
                snap.HpCur = MemoryAPI.ReadInteger(hProcess, descBase + DESC_HP_CUR);
                snap.HpMax = MemoryAPI.ReadInteger(hProcess, descBase + DESC_HP_MAX);

                int totalCopper = MemoryAPI.ReadInteger(hProcess, descBase + DESC_COPPER);
                snap.Gold = totalCopper / 10000;

                byte[] byte0 = MemoryAPI.ReadBytes(hProcess, descBase + DESC_BYTE0, 4);
                int raceId = byte0[0];
                int classId = byte0[1];
                int powerId = byte0[3];

                snap.PowerCur = MemoryAPI.ReadInteger(hProcess, descBase + DESC_POWER_CUR_BASE + powerId * 4);
                snap.PowerMax = MemoryAPI.ReadInteger(hProcess, descBase + DESC_POWER_MAX_BASE + powerId * 4);

                snap.RaceStr = (raceId >= 0 && raceId < RACE_DICT.Length) ? RACE_DICT[raceId] : "未知";
                snap.ClassStr = (classId >= 0 && classId < CLASS_DICT.Length) ? CLASS_DICT[classId] : "未知";
                snap.PowerStr = (powerId >= 0 && powerId < POWER_TYPE_DICT.Length) ? POWER_TYPE_DICT[powerId] : "未知能量";

                snap.X = MemoryAPI.ReadFloat(hProcess, objBase + OBJ_POS_X);
                snap.Y = MemoryAPI.ReadFloat(hProcess, objBase + OBJ_POS_Y);
                snap.Z = MemoryAPI.ReadFloat(hProcess, objBase + OBJ_POS_Z);
                snap.Facing = MemoryAPI.ReadFloat(hProcess, objBase + OBJ_FACING);

                snap.Valid = true;
                return snap;
            }
            catch
            {
                return snap;
            }
            finally
            {
                MemoryAPI.CloseHandle(hProcess);
            }
        }

        // ==================== UI 刷新 ====================
        private void UiTimer_Tick(object sender, EventArgs e)
        {
            var snap = _snapshot;

            if (snap == null || !snap.Valid)
            {
                // 读取不到数据：统一显示，保持界面不空白
                Object_Base.Text = "0x0";
                Descriptor_Base.Text = "0x0";
                Character_Info_1.Text = "";
                Character_Info_2.Text = "";
                Character_Coordinates.Text = "";
            }
            else
            {
                Object_Base.Text = "0x" + snap.ObjBase.ToString("X8");
                Descriptor_Base.Text = "0x" + snap.DescBase.ToString("X8");

                Character_Info_1.Text = string.Format("{0} - {1} [{2}{3}] {4}级 金币: {5}G",
                    snap.CharName, snap.ServerName, snap.RaceStr, snap.ClassStr, snap.Level, snap.Gold);

                Character_Info_2.Text = string.Format("血量: {0}/{1} {2}: {3}/{4}",
                    snap.HpCur, snap.HpMax, snap.PowerStr, snap.PowerCur, snap.PowerMax);

                Character_Coordinates.Text = string.Format("坐标: X: {0:F2} Y: {1:F2} Z: {2:F2} 朝向: {3:F2}",
                    snap.X, snap.Y, snap.Z, snap.Facing);

                // ★ 更新 ComboBox 中"当前选中进程"的名字（用 _targetPid 定位，不用 SelectedIndex）
                if (_targetPid > 0)
                {
                    for (int i = 0; i < Selecting_process.Items.Count; i++)
                    {
                        if (Selecting_process.Items[i] is ProcessItem item && item.Pid == _targetPid)
                        {
                            string newDisplay = $"{snap.CharName} - PID: {item.Pid}";
                            if (item.DisplayName != newDisplay)
                            {
                                item.DisplayName = newDisplay;
                                Selecting_process.Items[i] = item;
                            }
                            break;
                        }
                    }
                }
            }

            // 回显脚本状态
            if (ScriptStatus_Label != null)
            {
                if (_scriptRunning)
                    ApplyScriptStatus(_scriptStatus);
                else
                {
                    ScriptStatus_Label.ForeColor = Color.Black;
                    ScriptStatus_Label.Text = "已停止";   // ★ 只写值
                }
            }

            // ===== 运行时间显示 =====
            if (Runtime != null)
            {
                Runtime.Text = "运行时间: " + FormatRuntime();
            }
        }

        /// <summary>
        /// 解析 "#RRGGBB|文本" 格式的状态串，设置 Label 颜色和文字。
        /// 没有颜色码时按纯文本、用默认色。
        /// </summary>
        private void ApplyScriptStatus(string raw)
        {
            Color color = Color.Black;
            string text = raw ?? "";

            int bar = text.IndexOf('|');
            if (bar > 0)
            {
                string colorPart = text.Substring(0, bar).Trim();
                string textPart = text.Substring(bar + 1);

                if (colorPart.Length == 7 && colorPart[0] == '#')
                {
                    try
                    {
                        color = ColorTranslator.FromHtml(colorPart);
                        text = textPart;
                    }
                    catch { }
                }
            }

            ScriptStatus_Label.ForeColor = color;
            ScriptStatus_Label.Text = text;      // ★ 只存状态值
        }

        /// <summary>
        /// 格式化运行时间：自动从秒 → 分 → 时 → 天 升级
        /// </summary>
        private string FormatRuntime()
        {
            if (!_scriptWasStarted)
                return "00:00:00";

            DateTime endTime = _scriptRunning ? DateTime.Now : _scriptStopTime;
            if (endTime < _scriptStartTime)
                return "00:00:00";

            TimeSpan ts = endTime - _scriptStartTime;
            if (ts.TotalSeconds < 0) ts = TimeSpan.Zero;

            if (ts.TotalDays < 1)
            {
                // 1 天以内：HH:mm:ss（小时可能超过 24 也不显示天数）
                return string.Format("{0:00}:{1:00}:{2:00}",
                    (int)ts.TotalHours, ts.Minutes, ts.Seconds);
            }

            // 超过 1 天：X天 HH:mm:ss
            return string.Format("{0}天 {1:00}:{2:00}:{3:00}",
                ts.Days, ts.Hours, ts.Minutes, ts.Seconds);
        }

        // ==================== 玩家对象定位 ====================
        /// <summary>
        /// 找到当前玩家的 Object_Base 和 Descriptor_Base。找不到返回 false。
        /// </summary>
        private bool TryGetPlayerBases(IntPtr hProcess, int moduleBase,
                                       out int objectBase, out int descriptorBase)
        {
            objectBase = 0;
            descriptorBase = 0;

            int objMgr = MemoryAPI.ReadInteger(hProcess, moduleBase + OBJ_MGR_PTR_OFFSET);
            if (objMgr == 0) return false;

            ulong playerGuid = MemoryAPI.ReadQword(hProcess, objMgr + OBJ_MGR_PLAYER_GUID);
            if (playerGuid == 0) return false;

            int current = MemoryAPI.ReadInteger(hProcess, objMgr + OBJ_MGR_FIRST_NODE);
            int safety = 0;
            while (current != 0 && safety++ < 10000)
            {
                ulong thisGuid = MemoryAPI.ReadQword(hProcess, current + OBJ_NODE_GUID);
                if (thisGuid == playerGuid)
                {
                    objectBase = current;
                    descriptorBase = MemoryAPI.ReadInteger(hProcess, current + OBJ_NODE_DESCRIPTOR);
                    return descriptorBase != 0;
                }
                current = MemoryAPI.ReadInteger(hProcess, current + OBJ_NODE_NEXT);
            }
            return false;
        }

        // ==================== 进程/模块相关 ====================
        /// <summary>
        /// 获取指定进程指定模块的基址
        /// </summary>
        public int GetModuleBaseAddress(int pid, string moduleName)
        {
            try
            {
                using (var p = System.Diagnostics.Process.GetProcessById(pid))
                {
                    foreach (System.Diagnostics.ProcessModule m in p.Modules)
                    {
                        if (string.Equals(m.ModuleName, moduleName, StringComparison.OrdinalIgnoreCase))
                            return m.BaseAddress.ToInt32();
                    }
                }
            }
            catch { }
            return 0;
        }

        /// <summary>
        /// 带缓存的模块基址获取（按 PID 缓存，进程退出后下次会重新获取）
        /// </summary>
        private int GetModuleBaseAddressCached(int pid)
        {
            lock (_moduleBaseCache)
            {
                if (_moduleBaseCache.TryGetValue(pid, out int cached) && cached != 0)
                    return cached;
            }

            // 先试 wow.exe，再试 wowclassic.exe
            int b = GetModuleBaseAddress(pid, $"{WOW_NAME}.exe");
            if (b == 0)
                b = GetModuleBaseAddress(pid, $"{WOWCLASSIC_NAME}.exe");

            if (b != 0)
            {
                lock (_moduleBaseCache)
                {
                    _moduleBaseCache[pid] = b;
                }
            }
            return b;
        }

        /// <summary>
        /// 读取角色名（给 ComboBox 刷新用，仅点击/重建时调用）
        /// </summary>
        public string ReadPlayerName(int pid)
        {
            int moduleBase = GetModuleBaseAddressCached(pid);
            if (moduleBase == 0) return null;

            IntPtr hProcess = MemoryAPI.OpenProcess(MemoryAPI.PROCESS_ALL_ACCESS, false, pid);
            if (hProcess == IntPtr.Zero) return null;

            try
            {
                return MemoryAPI.ReadString(hProcess, moduleBase + PLAYER_NAME_OFFSET, 32);
            }
            finally
            {
                MemoryAPI.CloseHandle(hProcess);
            }
        }

        // ==================== 进程列表刷新 ====================
        private void RefreshWowProcesses()
        {
            // 只保留子版本号是 5875 或 7272 的 wow 进程
            var allWowProcesses = GetAllWowProcesses();
            var wowProcesses = new List<System.Diagnostics.Process>();

            foreach (var p in allWowProcesses)
            {
                int moduleBase = GetModuleBaseAddressCached(p.Id);
                if (moduleBase == 0)
                {
                    p.Dispose();
                    continue;
                }

                int subVersion = ReadSubVersion(p.Id, moduleBase);
                if (IsValidSubVersion(subVersion))
                {
                    wowProcesses.Add(p);
                }
                else
                {
                    // 不合法，释放并跳过
                    p.Dispose();
                }
            }

            // 当前 ComboBox 里的进程 PID 集合（排除占位项）
            var currentPids = new HashSet<int>();
            for (int i = 0; i < Selecting_process.Items.Count; i++)
                if (Selecting_process.Items[i] is ProcessItem pi && pi.Pid != PLACEHOLDER_PID)
                    currentPids.Add(pi.Pid);

            // 新扫描到的 PID 集合
            var newPids = new HashSet<int>();
            foreach (var p in wowProcesses) newPids.Add(p.Id);

            // 如果 ComboBox 里还没有占位项（首次加载 / 列表为空），强制重建
            bool hasPlaceholder = false;
            for (int i = 0; i < Selecting_process.Items.Count; i++)
            {
                if (Selecting_process.Items[i] is ProcessItem pi && pi.Pid == PLACEHOLDER_PID)
                {
                    hasPlaceholder = true;
                    break;
                }
            }

            bool needRebuild = !currentPids.SetEquals(newPids) || !hasPlaceholder;
            if (!needRebuild)
            {
                // 进程没变，只更新已有项的角色名（不碰选中状态）
                Selecting_process.BeginUpdate();
                for (int i = 0; i < Selecting_process.Items.Count; i++)
                {
                    if (Selecting_process.Items[i] is ProcessItem item && item.Pid != PLACEHOLDER_PID)
                    {
                        string charName = ReadPlayerName(item.Pid);
                        if (string.IsNullOrWhiteSpace(charName)) charName = "未知角色";

                        string newDisplay = $"{charName} - PID: {item.Pid}";
                        if (item.DisplayName != newDisplay)
                        {
                            item.DisplayName = newDisplay;
                            Selecting_process.Items[i] = item;
                        }
                    }
                }
                Selecting_process.EndUpdate();

                foreach (var p in wowProcesses) p.Dispose();
                return;
            }

            // ===== 进程增减：重建列表 =====

            // 记录用户"真正选中"的 PID（用 _targetPid 更可靠，因为它只由用户点击更新）
            int keepPid = _targetPid;

            Selecting_process.BeginUpdate();
            Selecting_process.Items.Clear();

            // 1. 占位项永远第一
            Selecting_process.Items.Add(new ProcessItem(PLACEHOLDER_PID, PLACEHOLDER_TEXT));

            // 2. 真实进程
            foreach (var p in wowProcesses)
            {
                string charName = ReadPlayerName(p.Id);
                if (string.IsNullOrWhiteSpace(charName)) charName = "未知角色";
                Selecting_process.Items.Add(new ProcessItem(p.Id, $"{charName} - PID: {p.Id}"));
            }

            Selecting_process.EndUpdate();

            // 3. 恢复选中：优先保留用户之前选的 PID，否则选占位项
            int selectIndex = 0;  // 默认选占位项
            if (keepPid > 0)
            {
                for (int i = 0; i < Selecting_process.Items.Count; i++)
                {
                    if ((Selecting_process.Items[i] as ProcessItem)?.Pid == keepPid)
                    {
                        selectIndex = i;
                        break;
                    }
                }
                // 没找到（进程已退出）→ 占位项，且 _targetPid 归零
                if (selectIndex == 0)
                {
                    _targetPid = 0;
                }
            }

            // 程序设置 SelectedIndex 不会触发 SelectionChangeCommitted，所以这里安全
            Selecting_process.SelectedIndex = selectIndex;

            // 清理已退出进程的缓存
            lock (_moduleBaseCache)
            {
                var alive = new HashSet<int>(newPids);
                var toRemove = new List<int>();
                foreach (var k in _moduleBaseCache.Keys)
                    if (!alive.Contains(k)) toRemove.Add(k);
                foreach (var k in toRemove) _moduleBaseCache.Remove(k);
            }

            // 清理已退出进程的注入记录
            lock (_injectedPids)
            {
                var alive = new HashSet<int>(newPids);
                var toRemove = new List<int>();
                foreach (var pid in _injectedPids)
                    if (!alive.Contains(pid)) toRemove.Add(pid);
                foreach (var pid in toRemove) _injectedPids.Remove(pid);
            }

            foreach (var p in wowProcesses) p.Dispose();
        }



        // ========== 摧毁名单持久化 ==========
        private const string DESTROY_LIST_FILE = "Destroy_list.txt";

        /// <summary>
        /// 获取 Destroy_list.txt 的完整路径（与主程序同目录）
        /// </summary>
        private string GetDestroyListFilePath()
        {
            return System.IO.Path.Combine(Application.StartupPath, DESTROY_LIST_FILE);
        }

        /// <summary>
        /// 从 Destroy_list.txt 加载到 TextBox（文件内容是一行，英文逗号分隔）
        /// </summary>
        private void LoadDestroyListFromFile()
        {
            string path = GetDestroyListFilePath();
            if (!System.IO.File.Exists(path)) return;

            try
            {
                string content = System.IO.File.ReadAllText(path, Encoding.UTF8);

                // 中文逗号统一成英文逗号
                content = content.Replace('，', ',');

                // 去掉所有换行符，保证 Text 是纯一行
                content = content.Replace("\r", "").Replace("\n", "");

                // 去首尾空白
                content = content.Trim();

                Destroy_list.Text = content;
            }
            catch (Exception ex)
            {
                // 读取失败忽略
                LogHelper.Log($"读取 Destroy_list.txt 失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 把 TextBox 内容写入 Destroy_list.txt（一行，英文逗号分隔，UTF-8）
        /// 自动过滤空项、去首尾空格。
        /// 返回是否成功。
        /// </summary>
        private bool SaveDestroyListToFile()
        {
            string path = GetDestroyListFilePath();


            try
            {
                // 保存前
                string text = Destroy_list.Text.Replace('，', ',');
                string[] rawParts = text.Split(',');

                var parts = new List<string>();
                foreach (string p in rawParts)
                {
                    string s = p.Trim();
                    if (!string.IsNullOrWhiteSpace(s))
                        parts.Add(s);
                }

                string line = string.Join(",", parts);

                // WriteAllText 写一行，不自动加换行
                System.IO.File.WriteAllText(path, line, Encoding.UTF8);

                // 可选：把 TextBox 内容也规范化为 "A,B,C"（去掉多余空格）
                Destroy_list.Text = line;

                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"保存 Destroy_list.txt 失败：\n{ex.Message}", "错误",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        /// <summary>
        /// 点击"保存配置"按钮：将摧毁名单写入 Destroy_list.txt
        /// </summary>
        private void Save_configuration_Click(object sender, EventArgs e)
        {
            if (SaveDestroyListToFile())
                LogHelper.Log("保存摧毁名单成功");
            else
                LogHelper.Log("保存摧毁名单失败");
        }


        

        // ========== 脚本运行管理 ==========
        private AutoFishing _autoFishing;
        private System.Threading.Thread _scriptThread;
        private volatile bool _scriptRunning = false;
        private volatile string _scriptStatus = "空闲";
        private int _scriptPid = 0;

        // 脚本 Tick 间隔（毫秒）
        private const int SCRIPT_TICK_INTERVAL = 100;


        private void Start_button_Click(object sender, EventArgs e)
        {
            // ===== 如果正在运行 → 停止 =====
            if (_scriptRunning)
            {
                // ★ 游戏内打印停止消息
                try
                {
                    _autoFishing?.ExecuteDynamicLua("DEFAULT_CHAT_FRAME:AddMessage('|cff00ff00[Auto Fishing]|r 已关闭自动钓鱼');");
                }
                catch (Exception ex)
                {
                    LogHelper.Log($"发送停止消息失败: {ex.Message}");
                }

                _scriptRunning = false;
                _scriptStatus = "停止中";
                Start_button.Text = "开始/F7";
                Selecting_process.Enabled = true;   // 立即恢复，不用等 ScriptLoop 退出
                // 运行时间：记录停止时刻（保留显示，不清空）                      
                _scriptStopTime = DateTime.Now;     
                LogHelper.Log("正在停止自动钓鱼脚本...");
                return;
            }

            // ===== 启动流程 =====

            // 1. 检查是否选中进程
            if (!(Selecting_process.SelectedItem is ProcessItem item) || item.Pid == PLACEHOLDER_PID)
            {
                MessageBox.Show("请先在进程下拉框中选择 wow.exe 进程。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int pid = item.Pid;

            // 2. 检查 DLL 是否已注入
            bool injected;
            lock (_injectedPids) injected = _injectedPids.Contains(pid);
            if (!injected)
            {
                injected = Injector.IsModuleLoaded(pid, DLL_NAME);
                if (injected)
                {
                    lock (_injectedPids) _injectedPids.Add(pid);
                }
            }

            if (!injected)
            {
                MessageBox.Show("Zero_Core.dll 尚未注入，请重新选择进程触发注入，或检查日志。",
                    "无法启动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // 3. 获取模块基址
            int moduleBase = GetModuleBaseAddressCached(pid);
            if (moduleBase == 0)
            {
                MessageBox.Show("无法获取 wow.exe 模块基址，请以管理员身份运行。",
                    "无法启动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // 4. 创建 AutoFishing 实例
            try
            {
                _autoFishing = new AutoFishing();
                _autoFishing.PID = pid;
                _autoFishing.ModuleBaseAddress = moduleBase;
                _autoFishing.MainForm = this;

                string charName = ReadPlayerName(pid);
                _autoFishing.AccountName = string.IsNullOrWhiteSpace(charName) ? "DefaultAccount" : charName;
                _autoFishing.PlayerName = charName;
            }
            catch (Exception ex)
            {
                LogHelper.Log($"创建 AutoFishing 失败: {ex.Message}");
                MessageBox.Show($"创建 AutoFishing 失败:\n{ex.Message}", "错误",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // 5. 启动脚本线程
            _scriptPid = pid;
            _scriptRunning = true;
            _scriptStatus = "启动中";
            Start_button.Text = "停止/F7";
            // 运行时间：记录起始时刻，重置停止时刻
            _scriptStartTime = DateTime.Now;
            _scriptStopTime = DateTime.MinValue;
            _scriptWasStarted = true;
            // 禁用进程下拉框，防止中途换进程
            Selecting_process.Enabled = false;
            _scriptThread = new System.Threading.Thread(ScriptLoop);
            _scriptThread.IsBackground = true;
            _scriptThread.Name = "AutoFishing";
            _scriptThread.Start();

            // ★ 游戏内打印开始消息
            try
            {
                _autoFishing.ExecuteDynamicLua("DEFAULT_CHAT_FRAME:AddMessage('|cff00ff00[Auto Fishing]|r 已开启自动钓鱼');");
            }
            catch (Exception ex)
            {
                LogHelper.Log($"发送开始消息失败: {ex.Message}");
            }
            LogHelper.Log($"自动钓鱼脚本已启动 (PID {pid})");
        }

        private void ScriptLoop()
        {
            int pid = _scriptPid;

            IntPtr hProcess = MemoryAPI.OpenProcess(MemoryAPI.PROCESS_ALL_ACCESS, false, pid);
            if (hProcess == IntPtr.Zero)
            {
                LogHelper.Log($"脚本启动失败：无法打开进程 (PID {pid})");
                // 完整回滚 UI 状态（必须在 UI 线程执行）
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        _scriptRunning = false;
                        _scriptStatus = "启动失败";
                        _scriptWasStarted = false;              // 重置运行时间状态
                        _scriptStopTime = DateTime.Now;
                        Start_button.Text = "开始/F7";
                        Selecting_process.Enabled = true;       // ★ 关键：恢复下拉框
                    }));
                }
                catch { }
                return;
            }

            try
            {
                while (_scriptRunning)
                {
                    try
                    {
                        int playerBase = 0;
                        if (TryGetPlayerBases(hProcess, _autoFishing.ModuleBaseAddress,
                                              out int objBase, out int descBase))
                        {
                            playerBase = objBase;
                        }

                        string status = _autoFishing.OnTick(hProcess, playerBase);
                        _scriptStatus = status;
                    }
                    catch (Exception ex)
                    {
                        LogHelper.Log($"脚本 Tick 异常: {ex.Message}");
                    }

                    System.Threading.Thread.Sleep(SCRIPT_TICK_INTERVAL);
                }
            }
            finally
            {
                MemoryAPI.CloseHandle(hProcess);
                _scriptRunning = false;
                _scriptStatus = "已停止";

                // 保险：记录停止时刻（异常退出时也保留运行时间）
                if (_scriptStopTime == DateTime.MinValue)
                    _scriptStopTime = DateTime.Now;

                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        Start_button.Text = "开始/F7";
                        Selecting_process.Enabled = true;
                    }));
                }
                catch { }

                LogHelper.Log("自动钓鱼脚本线程已退出。");
            }
        }
    }



    /// <summary>
    /// 用于 ComboBox 显示进程信息的封装类
    /// </summary>
    public class ProcessItem
    {
        public int Pid { get; }
        public string DisplayName { get; set; }

        public ProcessItem(int pid, string displayName)
        {
            Pid = pid;
            DisplayName = displayName;
        }

        public override string ToString() => DisplayName;
    }

    /// <summary>
    /// 玩家数据快照（后台线程写，UI 线程读；整体替换保证一致性）
    /// </summary>
    public class PlayerSnapshot
    {
        public bool Valid;
        public int ObjBase;
        public int DescBase;
        public string CharName;
        public string ServerName;
        public string RaceStr;
        public string ClassStr;
        public int Level;
        public long Gold;
        public int HpCur, HpMax;
        public string PowerStr;
        public int PowerCur, PowerMax;
        public float X, Y, Z, Facing;
        public DateTime Timestamp;
    }
}