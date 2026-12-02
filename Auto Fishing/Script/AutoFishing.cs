using Newtonsoft.Json; // 引入 Json 库
using System;


namespace Auto_Fishing
{
    public class AutoFishing : DLLManager
    {
        public override string ScriptName => "自动钓鱼";
        private IntPtr _hProcess;
        private int _playerBase;
        private bool _wasInWorld = true; // 记录上一帧是否在正常游戏世界中（用于捕获蓝条结束瞬间）
        public static string LastAction = "";
        public static float LastX = 0;
        public static float LastY = 0;


        // 用于记录出蓝条后 5 秒倒计时的终点
        private DateTime _resumeTimeAfterLoad = DateTime.MinValue;
        // 用于标记当前是否正处于“刚出蓝条的等待保护期”
        private bool _isWaitingForWorldLoad = false;
        private int _Fishing_attempts_Count = 0;
        // 在节点外部（或类中）声明这两个时间变量
        private DateTime _castBufferTime = DateTime.MinValue;
        private DateTime _nextCastTime = DateTime.MinValue;
        // 在节点外部（或你的钓鱼行为类中）声明这两个状态变量
        private uint _currentBobberBase = 0;
        // 在外部声明，用于控制上饵 Lua 指令的网络缓冲期
        private DateTime _lureBufferTime = DateTime.MinValue;
        private bool _isApplyingLure = false;
        private DateTime _nextLureTime = DateTime.MinValue;
        // 随机数生成器与收杆时间戳
        private Random _rnd = new Random();
        private DateTime _hookTime = DateTime.MinValue;

        // 防暂离跳跃时间戳（初始化为当前时间加上 5~8 分钟的随机值）
        private DateTime _nextAntiAfkJumpTime = DateTime.Now.AddMinutes(new Random().Next(5, 8));

        // 用于记录上一次打印的日志，防止行为树每帧 Tick 疯狂刷屏
        private string _lastLogMessage = "";
        // 防暂离跳跃后的缓冲等待
        private DateTime _antiAfkWaitUntil = DateTime.MinValue;

        // 上饵前的准备状态机
        private int _lurePrepState = 0;           // 0=未开始 1=跳跃后等待 2=清手 3=等待清手完成
        private DateTime _lurePrepWaitUntil = DateTime.MinValue;

        // 抛竿后等待鱼漂出现的超时时间
        private DateTime _bobberSearchTimeout = DateTime.MinValue;
        private const int BOBBER_SEARCH_TIMEOUT_MS = 5000;

        // 专用的行为树单次打印函数
        private void LogOnce(string message)
        {
            if (_lastLogMessage != message)
            {
                LogHelper.Log(message);
                _lastLogMessage = message;
            }
        }



        private Node _rootTree; // 最高指挥官

        public AutoFishing()
        {
            BuildTree();
        }

        private void BuildTree()
        {
            _rootTree = new Sequence(

                // 摧毁逻辑
                new DestroyGarbageNode(this, () => _hProcess, () => _playerBase),

                new WaitNode(100),

                // ============================================================
                // 防暂离跳跃逻辑（只有真正跳跃后才等待 2 秒）
                // ============================================================
                new ActionNode(() =>
                {
                    // 还没到跳跃时间 → 直接放行，不等待
                    if (DateTime.Now < _nextAntiAfkJumpTime)
                    {
                        return NodeState.Success;
                    }

                    // 时间到了，执行跳跃
                    LogOnce("触发防暂离机制 (已挂机一段时间)，执行跳跃...");
                    _ = Jump(50);

                    // 重置下一次跳跃时间（5~8 分钟随机）
                    int nextJumpMinutes = _rnd.Next(5, 8);
                    _nextAntiAfkJumpTime = DateTime.Now.AddMinutes(nextJumpMinutes);

                    LogHelper.Log($"下一次防暂离跳跃将在 {nextJumpMinutes} 分钟后执行。");

                    // 进入跳跃后的缓冲等待（2 秒）
                    _antiAfkWaitUntil = DateTime.Now.AddMilliseconds(2000);
                    return NodeState.Running;   // 本次 tick 返回 Running，等下一 tick 检查时间
                }),

                // 跳跃后的缓冲等待（只有 _antiAfkWaitUntil 有效时才等待）
                new ActionNode(() =>
                {
                    if (DateTime.Now < _antiAfkWaitUntil)
                        return NodeState.Running;

                    return NodeState.Success;
                }),

                // ============================================================
                // 鱼饵检测：只有确认要上饵时才跳跃 → 等 2 秒 → 清手 → 上饵
                // ============================================================
                new ActionNode(() =>
                {

                    // 1. 已经有鱼饵 → 直接放行，不跳跃、不等待
                    if (HasMainHandLure(_hProcess, _playerBase))
                    {
                        _isApplyingLure = false;
                        _lurePrepState = 0;   // 重置准备状态
                        return NodeState.Success;
                    }

                    // 2. 正在上饵流程中（刚发了上饵指令，等结果）
                    if (_isApplyingLure)
                    {
                        if (DateTime.Now < _lureBufferTime || IsUnitCasting(_hProcess, _playerBase))
                        {
                            return NodeState.Running;
                        }
                        else
                        {
                            // 上饵成功或者失败都会走到这里：清空右手，进入冷却
                            ExecuteDynamicLua("SpellStopTargeting();ClearCursor();");
                            _isApplyingLure = false;
                            _lurePrepState = 0;
                            _nextLureTime = DateTime.Now.AddMilliseconds(3200);
                            return NodeState.Running;
                        }
                    }

                    // 3. 正在施法 → 不干扰
                    if (IsUnitCasting(_hProcess, _playerBase)) return NodeState.Success;

                    // 4. 冷却中 → 等待
                    if (DateTime.Now < _nextLureTime) return NodeState.Running;

                    // 5. 判断背包里有没有可用鱼饵（这里才决定"是否需要上饵"）
                    int fishingLevel = GetFishingSkillLevel(_hProcess, _playerBase);
                    int targetLureId = 0;

                    if (fishingLevel >= 100 && GetItemCount(_hProcess, 6533) > 0) targetLureId = 6533;
                    else if (fishingLevel >= 100 && GetItemCount(_hProcess, 6532) > 0) targetLureId = 6532;
                    else if (fishingLevel >= 50 && GetItemCount(_hProcess, 6530) > 0) targetLureId = 6530;
                    else if (fishingLevel >= 0 && GetItemCount(_hProcess, 6529) > 0) targetLureId = 6529;
                    //LogHelper.Log($"[鱼饵检测] 钓鱼等级={fishingLevel}, 6533={GetItemCount(_hProcess, 6533)}, 6532={GetItemCount(_hProcess, 6532)}, 6530={GetItemCount(_hProcess, 6530)}, 6529={GetItemCount(_hProcess, 6529)}");
                    //LogHelper.Log($"[鱼饵检测] _lurePrepState={_lurePrepState}, _isApplyingLure={_isApplyingLure}, targetLureId={targetLureId}");
                    // 没有可用鱼饵 → 不需要上饵，直接放行
                    if (targetLureId == 0)
                    {
                        LogOnce("没有可用鱼饵，默认跳过...");
                        _lurePrepState = 0;
                        return NodeState.Success;
                    }

                    // ===== 确认要上饵，进入准备流程 =====

                    // 阶段 0：强制跳跃（打断暂离/坐下）
                    if (_lurePrepState == 0)
                    {
                        LogOnce("准备上饵：强制跳跃解除暂离/坐下状态...");
                        _ = Jump(50);

                        // ★ 这次跳跃已解除暂离，重置防暂离计时
                        int nextJumpMinutes = _rnd.Next(5, 8);
                        _nextAntiAfkJumpTime = DateTime.Now.AddMinutes(nextJumpMinutes);
                        LogHelper.Log($"上饵跳跃已解除暂离，下一次防暂离跳跃将在 {nextJumpMinutes} 分钟后执行。");

                        _lurePrepWaitUntil = DateTime.Now.AddMilliseconds(2000);
                        _lurePrepState = 1;
                        return NodeState.Running;
                    }

                    // 阶段 1：等待跳跃落地（2 秒）
                    if (_lurePrepState == 1)
                    {
                        if (DateTime.Now < _lurePrepWaitUntil)
                            return NodeState.Running;

                        _lurePrepState = 2;
                        return NodeState.Running;
                    }

                    // 阶段 2：清空右手（防止上次失败残留鱼饵占手）
                    if (_lurePrepState == 2)
                    {
                        ExecuteDynamicLua("SpellStopTargeting();ClearCursor();");
                        _lurePrepWaitUntil = DateTime.Now.AddMilliseconds(200);
                        _lurePrepState = 3;
                        return NodeState.Running;
                    }

                    // 阶段 3：等待清手完成，然后真正上饵
                    if (_lurePrepState == 3)
                    {
                        if (DateTime.Now < _lurePrepWaitUntil)
                            return NodeState.Running;

                        // 清手完成，查找鱼饵并上饵
                        var allItems = GetAllInventoryItems(_hProcess);
                        var lureItem = allItems.Find(i => i.ItemId == targetLureId);

                        if (lureItem != null)
                        {
                            LogOnce($"发现可用鱼饵 (ID:{targetLureId})，正在涂抹...");
                            string luaCmd = $"UseContainerItem({lureItem.BagId}, {lureItem.SlotId}); PickupInventoryItem(16); ReplaceEnchant();";
                            ExecuteDynamicLua(luaCmd);

                            _isApplyingLure = true;
                            _lureBufferTime = DateTime.Now.AddMilliseconds(500);
                        }

                        _lurePrepState = 0;
                        return NodeState.Running;
                    }

                    _lurePrepState = 0;
                    return NodeState.Running;
                }),

                new WaitNode(100),

                // 抛竿逻辑
                new ActionNode(() =>
                {
                    if (IsUnitCasting(_hProcess, _playerBase)) return NodeState.Success;
                    if (DateTime.Now < _castBufferTime) return NodeState.Running;
                    if (DateTime.Now < _nextCastTime) return NodeState.Running;

                    LogOnce("执行抛竿动作...");
                    ExecuteDynamicLua("CastSpellByName('钓鱼');");

                    // ★ 抛新竿：清空上一竿残留，设置鱼漂搜索超时
                    _currentBobberBase = 0;
                    _hookTime = DateTime.MinValue;
                    _bobberSearchTimeout = DateTime.Now.AddMilliseconds(BOBBER_SEARCH_TIMEOUT_MS);

                    _castBufferTime = DateTime.Now.AddMilliseconds(300);
                    _nextCastTime = DateTime.Now.AddMilliseconds(3000);

                    return NodeState.Running;
                }),
                // 抛竿后不要立即检测，等待500毫秒(测试，可以适当加大)
                new WaitNode(500),

                // 收杆逻辑
                new ActionNode(() =>
                {
                    if (!IsUnitCasting(_hProcess, _playerBase))
                    {
                        _currentBobberBase = 0;
                        _hookTime = DateTime.MinValue;
                        _bobberSearchTimeout = DateTime.MinValue;

                        if (_lastLogMessage != "钓鱼结束 (超时/脱钩/打断)，准备重新抛竿。")
                        {
                            LogHelper.Log($"钓鱼结束 (超时/脱钩/打断)，准备重新抛竿。");
                            _lastLogMessage = "";
                        }
                        return NodeState.Failure;
                    }

                    // 还没锁定鱼漂
                    if (_currentBobberBase == 0)
                    {
                        // 超时检测：抛竿后 N 秒还找不到鱼漂 → 重抛
                        if (_bobberSearchTimeout != DateTime.MinValue && DateTime.Now > _bobberSearchTimeout)
                        {
                            LogOnce("鱼漂超时未出现 (超时/脱钩/打断)，准备重新抛竿...");
                            _currentBobberBase = 0;
                            _hookTime = DateTime.MinValue;
                            _bobberSearchTimeout = DateTime.MinValue;
                            return NodeState.Failure;
                        }

                        _currentBobberBase = GetPlayerBobberBase(_hProcess, _playerBase);
                        if (_currentBobberBase == 0)
                        {
                            LogOnce("等待鱼漂浮出水面...");
                            return NodeState.Running;
                        }
                        else
                        {
                            LogOnce($"成功锁定鱼漂 (基址: 0x{_currentBobberBase:X})");
                            _bobberSearchTimeout = DateTime.MinValue;   // 找到了，取消超时
                        }
                    }

                    // ★ 鱼漂已锁定，检测是否中途消失
                    uint bobberCheck = GetPlayerBobberBase(_hProcess, _playerBase);
                    if (bobberCheck == 0)
                    {
                        LogOnce("鱼漂中途消失 (超时/脱钩/打断)，准备重新抛竿...");
                        _currentBobberBase = 0;
                        _hookTime = DateTime.MinValue;
                        _bobberSearchTimeout = DateTime.MinValue;
                        return NodeState.Failure;
                    }
                    _currentBobberBase = bobberCheck;

                    // 提竿延迟处理
                    if (_hookTime != DateTime.MinValue)
                    {
                        if (DateTime.Now >= _hookTime)
                        {
                            LogOnce("触发右键提竿！");
                            RightClickGameObject(_currentBobberBase);
                            _currentBobberBase = 0;
                            _hookTime = DateTime.MinValue;
                            _bobberSearchTimeout = DateTime.MinValue;
                            return NodeState.Success;
                        }
                        return NodeState.Running;
                    }

                    // 咬钩检测
                    if (IsBobberBiting(_hProcess, _currentBobberBase))
                    {
                        int delay = _rnd.Next(100, 501);
                        LogOnce($"鱼咬钩了！延迟 {delay} 毫秒后提竿...");
                        _hookTime = DateTime.Now.AddMilliseconds(delay);
                        return NodeState.Running;
                    }

                    return NodeState.Running;
                }),

                new WaitNode(100),

                // 结算抛竿次数
                new ActionNode(() =>
                {
                    _Fishing_attempts_Count++;
                    LogHelper.Log($"成功提竿，当前累计次数: {_Fishing_attempts_Count}");
                    _lastLogMessage = "";
                    return NodeState.Success;
                }),

                // 等待引导条消失
                new ActionNode(() =>
                {
                    if (IsUnitCasting(_hProcess, _playerBase))
                    {
                        LogOnce("等待引导条消失与网络同步...");
                        return NodeState.Running;
                    }
                    return NodeState.Success;
                }),

                new WaitNode(500)
            );
        }


        public override string OnTick(IntPtr hProcess, int playerBase)
        {
            // 1. 更新句柄
            _hProcess = hProcess;
            _playerBase = playerBase;

            // 1. IsInWorld 绝对物理锁（防刷屏动态拦截版）
            if (!IsInWorld(_hProcess) || _playerBase == 0)
            {
                if (_wasInWorld)
                {
                    LogHelper.Log($"蓝条加载中或角色未上线...");
                    _wasInWorld = false; // 瞬间闭锁，后续几百帧蓝条期间绝不再打印这行日志
                }

                return "#0000FF|蓝条加载中或角色未上线";
            }

            // 2. 捕捉从蓝条出来，落地站稳的第一个瞬间（上升沿触发）
            if (!_wasInWorld)
            {
                LogHelper.Log($"蓝条加载完毕，启动 5 秒场景缓冲等待...");

                // 设定 5 秒倒计时
                _resumeTimeAfterLoad = DateTime.Now.AddMilliseconds(5000);
                _isWaitingForWorldLoad = true; // 进入缓冲等待状态
                _wasInWorld = true;
            }

            // 3. 5 秒非阻塞保护期拦截
            if (_isWaitingForWorldLoad)
            {
                // 如果当前时间还没到我们设定的 5 秒后
                if (DateTime.Now < _resumeTimeAfterLoad)
                {
                    return "#0000FF|场景缓冲中";
                }
                else
                {
                    // 5 秒时间到了，执行真正的清空与重置动作
                    LogHelper.Log($"缓冲完毕，已自动清空行为树历史记录防错乱！");
                    this.PauseGlobalAutoLogin = false;
                    bool Comatose_state = Unit_Behavioral_State(_hProcess, _playerBase, 18);

                    if (Comatose_state)
                    {
                        // 蓝条加载后昏迷，说明又触发了小退，此时解除小退
                        ExecuteDynamicLua("StaticPopup_Hide('CAMP');");
                    }

                    // 缓冲结束，关闭保护锁，放行后续逻辑
                    _isWaitingForWorldLoad = false;
                }
            }

            // 每次心跳看一眼名字有没有拿到，没拿到就去内存读一次，读到了就永远缓存
            if (CurrentPlayerName == "未知角色" && _hProcess != IntPtr.Zero)
            {
                CurrentPlayerName = GetPlayerName(_hProcess);
            }


            // 获取当前背包空位数
            int freeSlots = GetFreeBagSlots(_hProcess, _playerBase);

            // 当剩余空位 ≤ 1 时，认为背包空间不足，停止脚本
            if (freeSlots <= 1)
            {
                return "#FF0000|背包已满";  // 根据你实际返回类型调整
            }

            // 2. 采集当前环境数据
            int descriptors = MemoryAPI.ReadInteger(_hProcess, _playerBase + 0x08);
            int currentHp = MemoryAPI.ReadInteger(_hProcess, descriptors + 0x58);

            // 1. 鬼魂状态检测（无视血量）
            if (HasGhostDebuff(_hProcess, _playerBase))
            {
                return "#FF0000|角色已死亡(鬼魂状态)";
            }

            // 2. 血量状态检测
            if (currentHp == 0)
            {
                return "#FF0000|角色已死亡(血量=0)";
            }

            // 3. 战斗状态检测
            if (Unit_Behavioral_State(_hProcess, _playerBase, 19))
            {
                return "#FF0000|角色处于战斗状态";
            }

            // 4. 其他异常状态检测  冻结术和永久定身
            if (HasUnitAura(_hProcess, _playerBase, 9454, 31366))
            {
                return "#FF0000|角色状态异常(GM 冻结术/永久定身)";
            }


            // 5. 飞行管理员状态检测
            if (Unit_Behavioral_State(_hProcess, _playerBase, 20))
            {
                return "#FF0000|角色处于飞行模式";
            }

            // 6. 坐骑状态检测
            if (IsMounted(_hProcess, _playerBase))
            {
                return "#FF0000|角色处于飞行模式/坐骑模式";
            }

            // 3. 将执行权交给最高指挥官！
            if (_rootTree != null)
            {
                NodeState state = _rootTree.Evaluate();
                if (state == NodeState.Running) return "#00FF00|运行中";
            }

            return "#000000|空闲";

        }


    }


}
