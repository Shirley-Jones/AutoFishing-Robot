using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Auto_Fishing
{

    // ========================================================
    //   跨境内存对齐结构体（必须与 C++ DLL 保持绝对 1 字节对齐）
    // ========================================================
    [StructLayout(LayoutKind.Sequential, Pack = 1)]



    public struct Vector3
    {
        public float X;
        public float Y;
        public float Z;
    }

    // 1. 定义移动精度类型
    public enum PathType
    {
        Rough,   // 粗略切弯 (适用于野外大直道，容错 7.0f)
        Precise  // 精确贴脸 (适用于进门、绕桌子、终点，容错 1.0f)
    }

    // 2. 定义包含精度属性的高级航点
    public struct Waypoint
    {
        public float X;
        public float Y;
        public float Z;
        public PathType Type; // 精确或粗略

        // 快捷方法：把当前航点无损降维成底层需要的 Vector3
        public Vector3 ToVector3()
        {
            return new Vector3 { X = this.X, Y = this.Y, Z = this.Z };
        }
    }


    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct SharedMemoryData
    {
        public int SecurityToken;    // 对应 C++ 的动态令牌
        public int commandType;      // 0=空闲, 1=Spell, 2=Move_To, 3=RightClick
        public uint myPlayerBase;    // 玩家对象本地基址参数
        public int ctmActionId;      // CTM 动作ID (移动通常为 4)
        public ulong targetGuid;     // 目标 GUID 参数
        public Vector3 dest;         // 目标 XYZ 坐标参数
        public uint targetBase;      // 右键交互目标基址参数
        public int isCompleted;      // 状态：0=执行中, 1=已完成
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 10240)]
        public byte[] luaPayload;    // 在 C# 中对应 C++ 的 char luaPayload[1024]

    }
    public class InventoryItem
    {
        public ulong Guid { get; set; }
        public int BaseAddress { get; set; }
        public int ItemId { get; set; }
        public int StackCount { get; set; }
        public int BagId { get; set; }
        public int SlotId { get; set; } // 注意：这里直接存 Lua 用的从 1 开始的格子 ID
        public bool IsSoulbound { get; set; }
    }

    public class Entry_ID_List
    {
        public int BaseAddress { get; set; }
        public ulong Guid { get; set; }
        public int EntryId { get; set; }
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
    }

    public abstract class DLLManager : IDisposable
    {
        // ========================== Win32 API 引入 ==========================
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        //引入 Windows 底层开机时钟，和魔兽世界底层算法保持 100% 绝对一致！
        [DllImport("kernel32.dll")]

        public static extern uint GetTickCount();

        // 在 DLLManager.cs 的 Win32 API 引入区加上这个：
        private const uint WM_MOUSEMOVE = 0x0200;
        private const uint WM_WAKEUP_LUA = 0x0400 + 1337;

        // ========================== 公共属性区 ==========================
        public Main MainForm { get; set; }
        public int PID { get; set; }
        public int ModuleBaseAddress { get; set; }
        public abstract string ScriptName { get; }
        public string AccountName { get; set; }
        public string PlayerName { get; set; }
        // 🌟 核心控制权：告诉主程序是否要挂起自动登录
        public bool PauseGlobalAutoLogin { get; set; } = false;

        // ========================== IPC 内部私有资源 ==========================
        public MemoryMappedFile _sharedMem = null;
        public MemoryMappedViewAccessor _memAccessor = null;
        public IntPtr _gameWindowHandle = IntPtr.Zero;

        // ========================== 全局上下文变量 ==========================
        protected string _cachedPlayerName = string.Empty;

        // 🌟 在你的类（比如 DLLManager 或 Movement 模块）的成员变量区，添加这个全局时间戳
        private static DateTime _lastCtmTime = DateTime.MinValue;

        // 全局通用属性：无论在基类、子类还是行为树节点里，都能直接读取它！
        public string CurrentPlayerName
        {
            get { return string.IsNullOrEmpty(_cachedPlayerName) ? "未知角色" : _cachedPlayerName; }
            set { _cachedPlayerName = value; }
        }

        public DateTime _pauseAntiBotUntil = DateTime.MinValue;  // 用于在关键操作（如引怪、读条）时暂时屏蔽防检测平移
        /// <summary>
        /// 懒加载初始化专属本进程的共享内存通道与窗口句柄
        /// </summary>
        public void InitializeIPC()
        {
            if (_sharedMem == null)
            {
                try
                {
                    string customSharedMemName = $"WoW_Bot_SharedMem_{PID}";
                    // 开启 64 字节安全安全视图，容纳 44 字节的完整指令结构体
                    _sharedMem = MemoryMappedFile.CreateOrOpen(customSharedMemName, 15000);
                    _memAccessor = _sharedMem.CreateViewAccessor();
                }
                catch (Exception ex)
                {
                    LogHelper.Log($"[IPC 初始化失败] PID: {PID}, 原因: {ex.Message}");
                }
            }

            // 🌟 核心破局点：把抓取句柄独立出来！
            // 只要发现句柄是空的（上次没抓到），这次必须重新抓！绝不死锁！
            if (_gameWindowHandle == IntPtr.Zero)
            {
                try
                {
                    Process p = Process.GetProcessById(PID);
                    if (p != null)
                    {
                        p.Refresh(); // 强行刷新一下进程状态
                        _gameWindowHandle = p.MainWindowHandle;
                    }
                }
                catch { }
            }
        }

        /// <summary>
        /// 将整块指令结构体无脑写入共享内存并投递消息
        /// </summary>
        public void SendDllCommand(SharedMemoryData data)
        {
            InitializeIPC();
            if (_memAccessor == null || _gameWindowHandle == IntPtr.Zero) return;

            // 1. 先把 C++ 底层生成的动态令牌读出来！
            int currentToken = _memAccessor.ReadInt32(0);
            data.SecurityToken = currentToken;

            // 🌟 致命防御锁：如果是普通的指令（比如施法、移动），你可能没给 luaPayload 赋值
            // 但在非 unsafe 方案下，哪怕是空数组也必须 new 出来，否则 Marshal 会报空指针！
            if (data.luaPayload == null)
            {
                data.luaPayload = new byte[10240];
            }

            // 2. 🌟 整个结构体一次性写入（Marshal 手动序列化安全版）
            int size = Marshal.SizeOf(typeof(SharedMemoryData));
            IntPtr ptr = Marshal.AllocHGlobal(size); // 在内存中申请空地

            try
            {
                // 将包含引用(byte[])的结构体“压平”到刚刚申请的内存中
                Marshal.StructureToPtr(data, ptr, false);

                // 准备一个干净的 byte 数组来接收压平后的纯数据
                byte[] rawBytes = new byte[size];
                Marshal.Copy(ptr, rawBytes, 0, size);

                // 💥 终极替换：用 WriteArray 写入纯字节流！完美绕过 Write<T> 的限制！
                _memAccessor.WriteArray(0, rawBytes, 0, size);
            }
            finally
            {
                // 必须释放申请的内存，杜绝内存泄漏
                Marshal.FreeHGlobal(ptr);
            }

            // 3. 通知注入到魔兽内部的 DLL 挂钩函数去执行
            PostMessage(_gameWindowHandle, WM_WAKEUP_LUA, (IntPtr)currentToken, IntPtr.Zero);
        }

        // ========================================================
        //       高级封装 API：供各副本具体子脚本类直接调用
        // ========================================================

        /// <summary>
        /// 驱动 DLL 直接 CALL 游戏内部的 Click-To-Move (CTM) 引擎寻路
        /// </summary>
        public bool MoveTo(IntPtr hProcess, int playerBase, float targetX, float targetY, float targetZ, float stopDistance = 2.0f)
        {
            // [重构优化]：基类内部直接读取当前坐标，无需子脚本重复读取
            float myX = MemoryAPI.ReadFloat(hProcess, playerBase + 0x9B8);
            float myY = MemoryAPI.ReadFloat(hProcess, playerBase + 0x9BC);

            double distance = Math.Sqrt(Math.Pow(myX - targetX, 2) + Math.Pow(myY - targetY, 2));
            if (distance <= stopDistance)
            {
                return true; // 已经到达目的地节点
            }

            // 读取 CTM 状态，防止主线程定时器高频重复发包导致角色在原地“鬼畜”
            int currentCtmState = MemoryAPI.ReadInteger(hProcess, ModuleBaseAddress + 0x84D888);
            float ctmDestX = MemoryAPI.ReadFloat(hProcess, ModuleBaseAddress + 0x84D890);
            float ctmDestY = MemoryAPI.ReadFloat(hProcess, ModuleBaseAddress + 0x84D894);

            bool isInterrupted = (currentCtmState != 4) ||
                                 (Math.Abs(ctmDestX - targetX) > 1.0f) ||
                                 (Math.Abs(ctmDestY - targetY) > 1.0f);

            // 如果 CTM 点丢失，准备发包补救
            if (isInterrupted)
            {
                // ==========================================
                // 距离上一次真正在内存中触发 CTM，必须超过 333 毫秒 (即 1 秒最多发 3 次)
                // 哪怕 CTM 光点在 333 毫秒内闪烁/消失了 20 次，也绝不补发！
                // ==========================================
                if ((DateTime.Now - _lastCtmTime).TotalMilliseconds > 333.0)
                {
                    SharedMemoryData command = new SharedMemoryData
                    {
                        commandType = 1, // 1 = Move_To 寻路指令
                        myPlayerBase = (uint)playerBase,
                        ctmActionId = 4, // 4 = 游戏内部常规移动到点
                        targetGuid = 0,
                        dest = new Vector3 { X = targetX, Y = targetY, Z = targetZ },
                        isCompleted = 0
                    };

                    SendDllCommand(command);

                    // 刷新发包时间戳！
                    _lastCtmTime = DateTime.Now;
                }
            }

            return false; // 还在路上
        }

        /// <summary>
        /// 单次触发 CTM（只发包，绝对不进行高频坐标比对纠正），专用于上下船进出副本！
        /// </summary>
        public void MoveToOneShot(int playerBase, float targetX, float targetY, float targetZ)
        {
            SharedMemoryData command = new SharedMemoryData
            {
                commandType = 1, // 1 = Move_To 寻路指令
                myPlayerBase = (uint)playerBase,
                ctmActionId = 4, // 4 = 走过去
                targetGuid = 0,
                dest = new Vector3 { X = targetX, Y = targetY, Z = targetZ },
                isCompleted = 0
            };
            SendDllCommand(command);
        }

        /// <summary>
        /// 强制打断 CTM 自动寻路，让角色立刻原地刹车
        /// </summary>
        public void StopMovement(IntPtr hProcess, int playerBase)
        {
            float myX = MemoryAPI.ReadFloat(hProcess, playerBase + 0x9B8);
            float myY = MemoryAPI.ReadFloat(hProcess, playerBase + 0x9BC);
            float myZ = MemoryAPI.ReadFloat(hProcess, playerBase + 0x9C0);

            SharedMemoryData command = new SharedMemoryData
            {
                commandType = 1,
                myPlayerBase = (uint)playerBase,
                ctmActionId = 3, // 3 = CTM_STOP 
                targetGuid = 0,
                // 把当前坐标传进去，距离计算等于 0，绝不会再报距离太远！
                dest = new Vector3 { X = myX, Y = myY, Z = myZ },
                isCompleted = 0
            };
            SendDllCommand(command);
        }


        /// <summary>
        /// 利用 CTM 引擎，瞬间面朝指定的实体 (GUID) 并向服务器同步
        /// </summary>
        public void SetFacingByGuid(int playerBase, ulong targetGuid)
        {
            SharedMemoryData command = new SharedMemoryData
            {
                commandType = 1,           // 依然是 CTM 寻路大类指令
                myPlayerBase = (uint)playerBase,
                ctmActionId = 1,           // 1 = CTM_FACE_TARGET (面朝 GUID)
                targetGuid = targetGuid,   // 把目标的 GUID 塞进去！
                dest = new Vector3 { X = 0, Y = 0, Z = 0 }, // 坐标填0，因为 Action 1 只认 GUID，不看坐标！
                isCompleted = 0
            };
            SendDllCommand(command);
        }


        /// <summary>
        /// 驱动 DLL 直接 CALL 游戏内部的右键点击函数（支持自动拾取、对话、交接任务）
        /// </summary>
        public void RightClickUnit(uint targetBase)
        {
            SharedMemoryData command = new SharedMemoryData
            {
                commandType = 2, // 2 = RightClick 右键交互
                targetBase = targetBase,
                isCompleted = 0
            };
            SendDllCommand(command);
        }

        /// <summary>
        /// 驱动 DLL 直接 CALL 游戏内部的 GameObject 右键点击（专开机关、门、宝箱、矿草）
        /// </summary>
        public void RightClickGameObject(uint targetBase)
        {
            SharedMemoryData command = new SharedMemoryData
            {
                commandType = 3, // 3 = GameObject 专属右键交互
                targetBase = targetBase,
                isCompleted = 0
            };
            SendDllCommand(command);
        }


        public void CastGroundAOE(string spellname, float destX, float destY, float destZ)
        {
            // 1. 发送施法指令，让游戏底层产生绿圈，标志位置 0x40
            //CastSpell(spellname);
            ExecuteDynamicLua($"CastSpellByName('{spellname}');");

            // 2. 必须稍等几十毫秒，让魔兽的主线程把绿圈状态挂载好
            System.Threading.Thread.Sleep(50);

            // 3. 发送 commandType = 4 指令，CALL C++ 里的 HandleTerrainClick
            SharedMemoryData command = new SharedMemoryData
            {
                commandType = 4,
                dest = new Vector3 { X = destX, Y = destY, Z = destZ },
                isCompleted = 0
            };
            SendDllCommand(command);
        }

        /// <summary>
        /// 封装一个极其强大的动态 Lua 执行接口
        /// </summary>
        public void ExecuteDynamicLua(string luaCode)
        {
            // 1. 组装数据
            SharedMemoryData command = new SharedMemoryData();
            command.commandType = 5;
            command.isCompleted = 0;
            command.luaPayload = new byte[10240]; // 必须实例化

            // 2. 转换并填装 UTF-8 字节
            byte[] utf8Bytes = System.Text.Encoding.UTF8.GetBytes(luaCode);
            int copyLength = Math.Min(utf8Bytes.Length, 10230);
            Array.Copy(utf8Bytes, command.luaPayload, copyLength);
            command.luaPayload[copyLength] = 0; // 封口符

            // 3. 直接交给升级后的神级通用发送器！
            SendDllCommand(command);
        }


        /// <summary>
        /// 将鼠标上挂起的法术（如大型爆盐炸弹）直接应用于指定的 GUID 目标
        /// </summary>
        public void ExecuteSpellTargetGuid(ulong targetGuid)
        {
            SharedMemoryData command = new SharedMemoryData
            {
                commandType = 6, // 6 = 触发 DLL 内部的 将鼠标上挂起的法术直接应用于指定的 GUID 目标 逻辑
                targetGuid = targetGuid,    // 传入targetGuid
                isCompleted = 0
            };

            SendDllCommand(command);
        }

        /// <summary>
        /// 按键模拟区域
        /// </summary>
        /// // 在 WM_WAKEUP_LUA 下面补充这三个按键相关的常量
        public const uint WM_KEYDOWN = 0x0100;
        public const uint WM_KEYUP = 0x0101;
        public const int VK_SPACE = 0x20; // 空格键的虚拟键码
        public const int VK_Number_Zero = 0x30; // 英文上方0键的虚拟键码
        public const int VK_Enter = 0x0D; // 回车键的虚拟键码

        // 👇 新增的 Q 和 E 键虚拟键码
        public const int VK_Q = 0x51; // Q键 (默认左平移)
        public const int VK_E = 0x45; // E键 (默认右平移)


        public async Task Q_keyboard(int waiting_time)
        {
            InitializeIPC();
            // 向魔兽窗口投递Q键按下和抬起的硬件消息，用于触发防封清零
            if (_gameWindowHandle != IntPtr.Zero)
            {
                PostMessage(_gameWindowHandle, WM_KEYDOWN, (IntPtr)VK_Q, IntPtr.Zero);

                // 异步等待时间 单位：毫秒，在此期间把控制权交还给 UI 和主程序
                await Task.Delay(waiting_time);

                PostMessage(_gameWindowHandle, WM_KEYUP, (IntPtr)VK_Q, IntPtr.Zero);
            }
        }

        public async Task E_keyboard(int waiting_time)
        {
            InitializeIPC();
            // 向魔兽窗口投递E键按下和抬起的硬件消息，用于触发防封清零
            if (_gameWindowHandle != IntPtr.Zero)
            {
                PostMessage(_gameWindowHandle, WM_KEYDOWN, (IntPtr)VK_E, IntPtr.Zero);

                // 异步等待时间 单位：毫秒，在此期间把控制权交还给 UI 和主程序
                await Task.Delay(waiting_time);

                PostMessage(_gameWindowHandle, WM_KEYUP, (IntPtr)VK_E, IntPtr.Zero);
            }
        }

        public async Task Jump(int waiting_time)
        {
            InitializeIPC();
            // 向魔兽窗口投递空格键按下和抬起的硬件消息
            if (_gameWindowHandle != IntPtr.Zero)
            {
                PostMessage(_gameWindowHandle, WM_KEYDOWN, (IntPtr)VK_SPACE, IntPtr.Zero);
                // 异步等待时间 单位：毫秒，在此期间把控制权交还给 UI 和主程序
                await Task.Delay(waiting_time);
                PostMessage(_gameWindowHandle, WM_KEYUP, (IntPtr)VK_SPACE, IntPtr.Zero);
            }
        }

        public async Task Use_Mount(int waiting_time)
        {
            InitializeIPC();
            // 向魔兽窗口投递空格键按下和抬起的硬件消息
            if (_gameWindowHandle != IntPtr.Zero)
            {
                PostMessage(_gameWindowHandle, WM_KEYDOWN, (IntPtr)VK_Number_Zero, IntPtr.Zero);
                // 异步等待时间 单位：毫秒，在此期间把控制权交还给 UI 和主程序
                await Task.Delay(waiting_time);
                PostMessage(_gameWindowHandle, WM_KEYUP, (IntPtr)VK_Number_Zero, IntPtr.Zero);
            }
        }

        public async Task Enter_keyboard(int waiting_time)
        {
            InitializeIPC();
            // 向魔兽窗口投递空格键按下和抬起的硬件消息
            if (_gameWindowHandle != IntPtr.Zero)
            {
                PostMessage(_gameWindowHandle, WM_KEYDOWN, (IntPtr)VK_Enter, IntPtr.Zero);
                // 异步等待时间 单位：毫秒，在此期间把控制权交还给 UI 和主程序
                await Task.Delay(waiting_time);
                PostMessage(_gameWindowHandle, WM_KEYUP, (IntPtr)VK_Enter, IntPtr.Zero);
            }
        }

        /// <summary>
        /// 获取游戏Unit单位(玩家/宠物/怪物/NPC)的行为状态，返回 bool 值
        /// </summary>
        public static bool Unit_Behavioral_State(IntPtr hProcess, int unitBase, int bitPosition)
        {
            // 兜底防错
            if (unitBase == 0) return false;

            // 读取属性基址 (Descriptor Fields)
            int descriptors = MemoryAPI.ReadInteger(hProcess, unitBase + 0x08);
            if (descriptors == 0) return false;

            // 读取单位状态标志集合 (UNIT_FIELD_FLAGS)
            int flags = MemoryAPI.ReadInteger(hProcess, descriptors + 0xB8);

            // 位运算比对，真为 1，假为 0
            return (flags & (1 << bitPosition)) != 0;
        }

        /// <summary>
        /// 获取游戏Unit单位(玩家/宠物/怪物/NPC)的动态状态，返回 bool 值
        /// </summary>
        public static bool Unit_Dynamic_State(IntPtr hProcess, int unitBase, int bitPosition)
        {
            // 兜底防错
            if (unitBase == 0) return false;

            // 读取属性基址 (Descriptor Dynamic)
            int descriptors = MemoryAPI.ReadInteger(hProcess, unitBase + 0x08);
            if (descriptors == 0) return false;

            // 读取单位状态标志集合 (UNIT_Dynamic_FLAGS)
            int flags = MemoryAPI.ReadInteger(hProcess, descriptors + 0x23C);

            // 位运算比对，真为 1，假为 0
            return (flags & (1 << bitPosition)) != 0;
        }

        /// <summary>
        /// 遍历对象管理器，根据 GUID 查找目标在内存中的动态基址 (targetBase)
        /// </summary>
        public static int GetTargetBaseByGuid(IntPtr hProcess, ulong targetGuid)
        {
            int objMgr = MemoryAPI.ReadInteger(hProcess, 0x00B41414);
            if (objMgr == 0) return 0;

            int currentObj = MemoryAPI.ReadInteger(hProcess, objMgr + 0xAC);

            while (currentObj != 0)
            {
                ulong guid = MemoryAPI.ReadQword(hProcess, currentObj + 0x30);
                if (guid == targetGuid)
                {
                    return currentObj; // 找到了！返回怪物动态基址
                }
                currentObj = MemoryAPI.ReadInteger(hProcess, currentObj + 0x3C); // 找下一个
            }
            return 0; // 没找到（可能离得太远没刷出来，或者死了）
        }

        /// <summary>
        /// 内存遍历：获取当前背包的剩余空位格数 
        /// </summary>
        public int GetFreeBagSlots(IntPtr hProcess, int playerBase)
        {
            int freeSlots = 0;
            int playerDesc = MemoryAPI.ReadInteger(hProcess, playerBase + 0x08);
            //if (playerDesc == 0) return 0;
            if (playerDesc == 0) return 99;
            // 1. 扫描自带行囊 (16个槽位，私服专属偏移 0x850)
            for (int i = 0; i < 16; i++)
            {
                ulong itemGuid = MemoryAPI.ReadQword(hProcess, playerDesc + 0x850 + (i * 8));
                if (itemGuid == 0) freeSlots++;
            }

            // 2. 扫描 4 个扩展背包 (装备槽私服专属偏移 0x830)
            for (int i = 0; i < 4; i++)
            {
                ulong bagGuid = MemoryAPI.ReadQword(hProcess, playerDesc + 0x830 + (i * 8));
                if (bagGuid != 0)
                {
                    // 直接复用你基类里已经写好的神级方法找包包实体
                    int bagBase = GetTargetBaseByGuid(hProcess, bagGuid);
                    if (bagBase != 0)
                    {
                        int bagDesc = MemoryAPI.ReadInteger(hProcess, bagBase + 0x08);

                        // 读取总格数 (私服专属偏移 0xC0)
                        int numSlots = MemoryAPI.ReadInteger(hProcess, bagDesc + 0xC0);

                        // 遍历内部格子 (私服专属偏移 0xC8)
                        for (int j = 0; j < numSlots; j++)
                        {
                            ulong itemInBagGuid = MemoryAPI.ReadQword(hProcess, bagDesc + 0xC8 + (j * 8));
                            if (itemInBagGuid == 0) freeSlots++;
                        }
                    }
                }
            }
            return freeSlots;
        }


        /// <summary>
        /// 内存遍历：获取背包中指定 ItemID 的物品总数量 
        /// </summary>
        public int GetItemCount(IntPtr hProcess, int targetItemId)
        {
            var allItems = GetAllInventoryItems(hProcess);
            int count = 0;
            foreach (var item in allItems)
            {
                if (item.ItemId == targetItemId)
                    count += item.StackCount;
            }
            return count;
        }

       
        /// <summary>
        /// 判断玩家是否处于骑乘状态 
        /// </summary>
        public bool IsMounted(IntPtr hProcess, int playerBase)
        {
            // 获取属性基址
            int descriptors = MemoryAPI.ReadInteger(hProcess, playerBase + 0x08);
            if (descriptors == 0) return false;

            // 坐骑模型ID 偏移：0x214
            int mountDisplayId = MemoryAPI.ReadInteger(hProcess, descriptors + 0x214);

            // 只要屁股底下有模型（> 0），说明绝对在马上！
            return mountDisplayId > 0;
        }

        //获取背包内所有物品并建立全局缓存池
        public List<InventoryItem> GetAllInventoryItems(IntPtr hProcess)
        {
            List<InventoryItem> inventory = new List<InventoryItem>();
            Dictionary<ulong, InventoryItem> itemCache = new Dictionary<ulong, InventoryItem>();

            int objMgrPtr = 0x00B41414;
            int objMgr = MemoryAPI.ReadInteger(hProcess, objMgrPtr);
            if (objMgr == 0) return inventory;

            ulong myGuid = MemoryAPI.ReadQword(hProcess, objMgr + 0xC0);
            int currentObj = MemoryAPI.ReadInteger(hProcess, objMgr + 0xAC);
            int playerBase = 0;

            // 1. 建立全局缓存池
            while (currentObj != 0)
            {
                ulong objGuid = MemoryAPI.ReadQword(hProcess, currentObj + 0x30);
                int objType = MemoryAPI.ReadInteger(hProcess, currentObj + 0x14);

                if (objType == 4 && objGuid == myGuid)
                {
                    playerBase = currentObj;
                }
                else if (objType == 1 || objType == 2) // 物品或容器
                {
                    int desc = MemoryAPI.ReadInteger(hProcess, currentObj + 0x08);
                    if (desc != 0)
                    {
                        ulong ownerGuid = MemoryAPI.ReadQword(hProcess, desc + 0x18);
                        if (ownerGuid == myGuid)
                        {
                            int entryId = MemoryAPI.ReadInteger(hProcess, desc + 0x0C);
                            int stackCount = MemoryAPI.ReadInteger(hProcess, desc + 0x38);

                            // 读取 0x54 的标志位，判断第 0 位是否为 1 (即是否绑定)
                            int flags = MemoryAPI.ReadInteger(hProcess, desc + 0x54);
                            bool isSoulbound = (flags & 1) == 1;

                            itemCache[objGuid] = new InventoryItem
                            {
                                Guid = objGuid,
                                BaseAddress = currentObj,
                                ItemId = entryId,
                                StackCount = stackCount,
                                IsSoulbound = isSoulbound // 存入对象
                            };
                        }
                    }
                }
                currentObj = MemoryAPI.ReadInteger(hProcess, currentObj + 0x3C);
            }

            if (playerBase == 0) return inventory;
            int playerDesc = MemoryAPI.ReadInteger(hProcess, playerBase + 0x08);

            // 2. 映射主行囊 (Bag 0)
            for (int i = 0; i < 16; i++)
            {
                ulong itemGuid = MemoryAPI.ReadQword(hProcess, playerDesc + 0x850 + (i * 8));
                if (itemGuid != 0 && itemCache.ContainsKey(itemGuid))
                {
                    var item = itemCache[itemGuid];
                    item.BagId = 0;
                    item.SlotId = i + 1; // 内存偏移从 0 开始，Lua 交互从 1 开始
                    inventory.Add(item);
                }
            }

            // 3. 映射扩展包 (Bag 1 到 Bag 4)
            for (int bagIdx = 1; bagIdx <= 4; bagIdx++)
            {
                ulong bagGuid = MemoryAPI.ReadQword(hProcess, playerDesc + 0x830 + ((bagIdx - 1) * 8));
                if (bagGuid != 0 && itemCache.ContainsKey(bagGuid))
                {
                    int bagDesc = MemoryAPI.ReadInteger(hProcess, itemCache[bagGuid].BaseAddress + 0x08);
                    int numSlots = MemoryAPI.ReadInteger(hProcess, bagDesc + 0xC0);

                    for (int j = 0; j < numSlots; j++)
                    {
                        ulong itemGuid = MemoryAPI.ReadQword(hProcess, bagDesc + 0xC8 + (j * 8));
                        if (itemGuid != 0 && itemCache.ContainsKey(itemGuid))
                        {
                            var item = itemCache[itemGuid];
                            item.BagId = bagIdx;
                            item.SlotId = j + 1;
                            inventory.Add(item);
                        }
                    }
                }
            }

            return inventory;
        }


        /// <summary>
        /// 内存探测：检查玩家身上是否带有“鬼魂”或“小精灵”的 Debuff
        /// </summary>
        public bool HasGhostDebuff(IntPtr hProcess, int playerBase)
        {
            int descriptors = MemoryAPI.ReadInteger(hProcess, playerBase + 0x08);
            if (descriptors == 0) return false;

            // 🌟 同步修正为 0xBC，从头到尾全量扫描，一个都不放过！
            int auraStartOffset = 0xBC;

            for (int i = 0; i < 48; i++)
            {
                int spellId = MemoryAPI.ReadInteger(hProcess, descriptors + auraStartOffset + (i * 4));

                // 8326 = 鬼魂, 20584 = 小精灵
                if (spellId == 8326 || spellId == 20584)
                {
                    return true; // 确诊为灵魂状态！
                }
            }
            return false;
        }

        
        /// <summary>
        /// 获取当前玩家的角色名字
        /// </summary>
        public string GetPlayerName(IntPtr hProcess)
        {
            // 模块基址 + 偏移 = 存放角色名字的真实地址
            int nameAddress = ModuleBaseAddress + 0x827D88;

            // 魔兽世界1.12.1的角色名字通常不会超过20个字符，读取32字节足够了
            // 内部会遇到 \0 自动截断
            return MemoryAPI.ReadString(hProcess, nameAddress, 32);
        }


        /// <summary>
        /// 精准判断角色是否完全加载完毕并在线 
        /// </summary>
        public bool IsInWorld(IntPtr hProcess)
        {
            // 1 = 完全进入游戏并在线，0 = 读条中、角色界面或未上线
            int inWorldFlag = MemoryAPI.ReadInteger(hProcess, ModuleBaseAddress + 0x0074B424);
            return (inWorldFlag & 0xFF) == 1;
        }
        

        /// <summary>
        /// 检查指定实体 (玩家/宠物/怪物) 身上是否有指定的 Buff/Debuff (支持全等级多ID匹配)
        /// </summary>
        public bool HasUnitAura(IntPtr hProcess, int unitBase, params int[] targetSpellIds)
        {
            if (unitBase == 0) return false;

            // 获取实体的 Descriptor（属性指针基址）
            int pDesc = MemoryAPI.ReadInteger(hProcess, unitBase + 0x08);
            if (pDesc == 0) return false;

            // 1.12.1 确认的真实光环数组起点
            int auraStartOffset = 0xBC;
            int maxSlots = 48; // 最多支持 48 个 Buff/Debuff 槽位

            // 遍历 48 个槽位
            for (int i = 0; i < maxSlots; i++)
            {
                int offset = auraStartOffset + (i * 4);
                int currentBuffId = MemoryAPI.ReadInteger(hProcess, pDesc + offset);

                // 如果该槽位有光环，且属于我们传入的 ID 数组中，立刻返回 true！
                if (currentBuffId != 0 && targetSpellIds.Contains(currentBuffId))
                {
                    return true;
                }
            }

            return false;
        }

        
        /// <summary>
        /// 检查指定实体 Unit 是否正在读条或引导法术
        /// 只要是法术都会被抓到
        /// </summary>
        public bool IsUnitCasting(IntPtr hProcess, int unitBase)
        {
            if (unitBase == 0) return false;

            // 1. 检测常规读条法术 (基址 + 0xC8C)
            int castSpellId = MemoryAPI.ReadInteger(hProcess, unitBase + 0xC8C);
            if (castSpellId != 0)
            {
                return true;
            }

            // 2. 检测引导型法术 (Descriptors + 0x240)
            int descriptors = MemoryAPI.ReadInteger(hProcess, unitBase + 0x08);
            if (descriptors != 0)
            {
                int channelSpellId = MemoryAPI.ReadInteger(hProcess, descriptors + 0x240);
                if (channelSpellId != 0)
                {
                    return true;
                }
            }

            return false;
        }


        /// <summary>
        /// 遍历内存链表，寻找属于当前玩家的专属鱼漂，并返回其对象基址。
        /// </summary>
        public static uint GetPlayerBobberBase(IntPtr hProcess, int playerBase)
        {
            // 防御性检查
            if (playerBase == 0) return 0;

            // 根据传入的角色基址，直接读取其 64位 GUID (偏移 0x30)
            ulong playerGuid = MemoryAPI.ReadQword(hProcess, playerBase + 0x30);
            if (playerGuid == 0) return 0;

            int objMgrPtr = 0x00B41414;
            int objMgr = MemoryAPI.ReadInteger(hProcess, objMgrPtr);
            if (objMgr == 0) return 0;

            // 获取 Object Manager 链表里的第一个对象 (偏移 0xAC)
            int currentObj = MemoryAPI.ReadInteger(hProcess, objMgr + 0xAC);

            while (currentObj != 0)
            {
                // 读取对象类型 (5 = GameObject)
                int objType = MemoryAPI.ReadInteger(hProcess, currentObj + 0x14);

                if (objType == 5)
                {
                    // 读取属性数组 (Descriptors) 基址 (偏移 0x08)
                    int descriptor = MemoryAPI.ReadInteger(hProcess, currentObj + 0x08);

                    if (descriptor != 0)
                    {
                        // 验证 CreatedBy GUID 是否为当前玩家 (偏移 0x18)
                        ulong createdByGuid = MemoryAPI.ReadQword(hProcess, descriptor + 0x18);

                        if (createdByGuid == playerGuid)
                        {
                            return (uint)currentObj; // 成功匹配，直接返回鱼漂基址
                        }
                    }
                }

                // 指向下一个对象指针 (偏移 0x3C)
                currentObj = MemoryAPI.ReadInteger(hProcess, currentObj + 0x3C);
            }

            return 0; // 遍历结束未找到
        }


        /// <summary>
        /// 传入鱼漂的对象基址，读取 0x38 状态字节。0 为咬钩 (true)，其余为 false。
        /// </summary>
        public static bool IsBobberBiting(IntPtr hProcess, uint bobberBase)
        {
            if (bobberBase == 0) return false;

            int descriptor = MemoryAPI.ReadInteger(hProcess, (int)bobberBase + 0x08);

            if (descriptor == 0) return false;

            // 读取 0x38 (GAMEOBJECT_STATE) 的状态字节
            int state = MemoryAPI.ReadInteger(hProcess, descriptor + 0x38);

            // 状态为 0 代表水花溅起（已咬钩）
            return state == 0;
        }


        public static int GetFishingSkillLevel(IntPtr hProcess, int playerBase)
        {
            if (playerBase == 0) return 0;

            int descriptor = MemoryAPI.ReadInteger(hProcess, playerBase + 0x08);
            if (descriptor == 0) return 0;

            int skillBaseOffset = 0xB38;

            // 遍历 128 个技能槽[cite: 5]
            for (int i = 0; i < 128; i++)
            {
                int slotOffset = skillBaseOffset + (i * 12);
                int rawSkill = MemoryAPI.ReadInteger(hProcess, descriptor + slotOffset);

                // 过滤高 16 位，取低 16 位真实技能 ID[cite: 5]
                int skillId = rawSkill % 65536;

                if (skillId == 356) // 356 代表钓鱼技能[cite: 5]
                {
                    // 真实技能等级在槽位偏移 +4 的位置[cite: 5]
                    int levelData = MemoryAPI.ReadInteger(hProcess, descriptor + slotOffset + 4);
                    return levelData % 65536;
                }
            }
            return 0;
        }

        public static bool HasMainHandLure(IntPtr hProcess, int playerBase)
        {
            int playerDesc = MemoryAPI.ReadInteger(hProcess, playerBase + 0x08);
            if (playerDesc == 0) return false;

            // 1. 读取主手武器的 64 位 GUID (偏移 0x810)
            ulong mainHandGuid = MemoryAPI.ReadQword(hProcess, playerDesc + 0x810);
            if (mainHandGuid == 0) return false;

            // 2. 从 ObjectManager 遍历寻找到这把武器的实体基址 
            int weaponBase = GetTargetBaseByGuid(hProcess, mainHandGuid);
            if (weaponBase == 0) return false;

            // 3. 读取武器属性基址
            int weaponDesc = MemoryAPI.ReadInteger(hProcess, weaponBase + 0x08);
            if (weaponDesc == 0) return false;

            // 4. 读取附魔槽位 0 (偏移 0x58)
            int ench0_Id = MemoryAPI.ReadInteger(hProcess, weaponDesc + 0x58);
            int ench0_Duration = MemoryAPI.ReadInteger(hProcess, weaponDesc + 0x5C);

            // 5. 读取附魔槽位 1 (偏移 0x64)[cite: 7]
            int ench1_Id = MemoryAPI.ReadInteger(hProcess, weaponDesc + 0x64);
            int ench1_Duration = MemoryAPI.ReadInteger(hProcess, weaponDesc + 0x68);

            // 6. 严谨判断：只要有任意一个槽位的 ID 大于 0 且 剩余时间大于 0，即判定为已上饵[cite: 7]
            if ((ench0_Id > 0 && ench0_Duration > 0) || (ench1_Id > 0 && ench1_Duration > 0))
            {
                return true;
            }

            return false;
        }

        

        // ========================================================
        //        生命周期及虚函数管理
        // ========================================================
        public abstract string OnTick(IntPtr hProcess, int playerBase);

        // ==========================================
        // 别忘了在 Dispose 或者重置的时候把计时器清空
        public void Dispose()
        {
            if (_memAccessor != null) { _memAccessor.Dispose(); _memAccessor = null; }
            if (_sharedMem != null) { _sharedMem.Dispose(); _sharedMem = null; }
        }
    }
}