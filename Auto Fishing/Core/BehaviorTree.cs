using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Auto_Fishing
{
    // 1. 定义灵魂三状态
    public enum NodeState
    {
        Running,
        Success,
        Failure
    }

    // 2. 所有节点的抽象基类
    public abstract class Node
    {
        public NodeState State { get; protected set; }
        public abstract NodeState Evaluate();

        // 所有节点通用的重置接口（灌孟婆汤）
        public virtual void Reset()
        {
            State = NodeState.Running;
        }
    }

    // ==========================================
    // 3. 复合节点：顺序执行器 (Sequence) 
    // ==========================================
    public class Sequence : Node
    {
        private List<Node> _nodes = new List<Node>();
        private int _currentNodeIndex = 0;

        public Sequence(params Node[] nodes) { _nodes.AddRange(nodes); }

        public override NodeState Evaluate()
        {
            while (_currentNodeIndex < _nodes.Count)
            {
                NodeState childState = _nodes[_currentNodeIndex].Evaluate();

                switch (childState)
                {
                    case NodeState.Running:
                        State = NodeState.Running;
                        return State;

                    case NodeState.Failure:
                        _currentNodeIndex = 0;
                        State = NodeState.Failure;
                        return State;

                    case NodeState.Success:
                        _currentNodeIndex++;
                        break;
                }
            }

            _currentNodeIndex = 0;
            State = NodeState.Success;
            return State;
        }

        // Sequence专属的重置逻辑（清空进度，并重置所有子节点）
        public override void Reset()
        {
            base.Reset();
            _currentNodeIndex = 0;
            foreach (var node in _nodes)
            {
                node.Reset();
            }
        }
    }

    // ==========================================
    // 4. 动作节点：执行具体代码 (ActionNode)
    // ==========================================
    public class ActionNode : Node
    {
        private Func<NodeState> _action;
        public ActionNode(Func<NodeState> action) { _action = action; }

        public override NodeState Evaluate() => _action();
    }

    // ==========================================
    // 5. 神级节点：等待器 (WaitNode)
    // ==========================================
    public class WaitNode : Node
    {
        private int _ms;
        private DateTime _endTime;
        private bool _started = false;

        public WaitNode(int ms) { _ms = ms; }

        public override NodeState Evaluate()
        {
            if (!_started)
            {
                _endTime = DateTime.Now.AddMilliseconds(_ms);
                _started = true;
            }

            if (DateTime.Now < _endTime)
            {
                return NodeState.Running;
            }

            _started = false;
            return NodeState.Success;
        }

        // WaitNode专属重置逻辑（打断闹钟）
        public override void Reset()
        {
            base.Reset();
            _started = false;
        }
    }
    
    // ==========================================
    // 7. 复合节点：选择器 / 备用方案 (Selector)
    // ==========================================
    public class Selector : Node
    {
        private List<Node> _nodes = new List<Node>();
        public Selector(params Node[] nodes) { _nodes.AddRange(nodes); }

        public override NodeState Evaluate()
        {
            foreach (var node in _nodes)
            {
                switch (node.Evaluate())
                {
                    case NodeState.Failure:
                        continue;
                    case NodeState.Success:
                        State = NodeState.Success;
                        return State;
                    case NodeState.Running:
                        State = NodeState.Running;
                        return State;
                }
            }
            State = NodeState.Failure;
            return State;
        }

        // Selector专属的重置逻辑（向所有子节点广播重置指令）
        public override void Reset()
        {
            base.Reset();
            foreach (var node in _nodes)
            {
                node.Reset();
            }
        }
    }

    // ==========================================
    // 8. 条件节点：判断真假 (ConditionNode)
    // ==========================================
    public class ConditionNode : Node
    {
        private Func<bool> _condition;
        public ConditionNode(Func<bool> condition) { _condition = condition; }

        public override NodeState Evaluate()
        {
            return _condition() ? NodeState.Success : NodeState.Failure;
        }
    }



    /// <summary>
    /// 智能摧毁垃圾节点：读取 Destroy_list.txt，结合离线数据库自动粉碎垃圾
    /// </summary>
    public class DestroyGarbageNode : Node
    {
        private DLLManager _script;
        private Func<IntPtr> _hProcessFunc;
        private Func<int> _playerBaseFunc;

        // 【内部状态独立封装】
        private bool isDestroyingInitialized = false;
        private int destroyIndex = 0;
        private DateTime nextDestroyTime = DateTime.MinValue;
        private List<InventoryItem> itemsToDestroy = null;

        // 摧毁名单文件（与主程序同目录）
        private const string DESTROY_LIST_FILE = "Destroy_list.txt";

        public DestroyGarbageNode(DLLManager script, Func<IntPtr> hProcessFunc, Func<int> playerBaseFunc)
        {
            _script = script;
            _hProcessFunc = hProcessFunc;
            _playerBaseFunc = playerBaseFunc;
        }

        public override NodeState Evaluate()
        {
            IntPtr hProcess = _hProcessFunc();

            if (!isDestroyingInitialized)
            {
                // 1. 读取 Destroy_list.txt（英文逗号分隔的物品名）
                string destructionText = ReadDestroyListFile();

                // 2. 将物品名转换成物品 ID 集合
                HashSet<int> garbageIds = ItemDbManager.ParseNamesToIds(destructionText);

                // 3. 读取背包全部物品
                List<InventoryItem> allItems = _script.GetAllInventoryItems(hProcess);

                // 4. 筛选垃圾
                itemsToDestroy = allItems.FindAll(item => garbageIds.Contains(item.ItemId));

                destroyIndex = 0;
                isDestroyingInitialized = true;
                nextDestroyTime = DateTime.Now;

                if (itemsToDestroy.Count == 0)
                {
                    isDestroyingInitialized = false;
                    LogHelper.Log($"扫描完毕，未发现需要摧毁的垃圾，直接放行。");
                    return NodeState.Success;
                }

                LogHelper.Log($"根据 Destroy_list.txt，扫描到 {itemsToDestroy.Count} 件垃圾，启动原地摧毁！");
            }

            // 垃圾摧毁完毕
            if (destroyIndex >= itemsToDestroy.Count)
            {
                isDestroyingInitialized = false;
                LogHelper.Log($"垃圾已成功摧毁完毕，空间已腾出！");
                return NodeState.Success;
            }

            // 节流阀：控制摧毁频率 (0.5秒摧毁一个)
            if (DateTime.Now < nextDestroyTime) return NodeState.Running;

            var currentItem = itemsToDestroy[destroyIndex];

            string itemName = ItemDbManager.IdMap.ContainsKey(currentItem.ItemId)
                              ? ItemDbManager.IdMap[currentItem.ItemId].Chinese_Name
                              : "未知物品";

            LogHelper.Log($"正在摧毁: {itemName} (ID: {currentItem.ItemId}, Bag: {currentItem.BagId}, Slot: {currentItem.SlotId})");

            _script.ExecuteDynamicLua($"PickupContainerItem({currentItem.BagId}, {currentItem.SlotId}); DeleteCursorItem();");

            destroyIndex++;
            nextDestroyTime = DateTime.Now.AddMilliseconds(500);

            return NodeState.Running;
        }

        /// <summary>
        /// 读取 Destroy_list.txt 内容（英文逗号分隔的物品名）
        /// 文件不存在或读取失败返回空字符串。
        /// </summary>
        private string ReadDestroyListFile()
        {
            try
            {
                string path = System.IO.Path.Combine(
                    System.Windows.Forms.Application.StartupPath, DESTROY_LIST_FILE);

                if (!System.IO.File.Exists(path)) return "";

                string content = System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8);

                // 中文逗号统一成英文逗号
                content = content.Replace('，', ',');

                // 去掉换行和首尾空白，保证是一行
                content = content.Replace("\r", "").Replace("\n", "").Trim();

                return content;
            }
            catch
            {
                return "";
            }
        }

        public override void Reset()
        {
            isDestroyingInitialized = false;
            destroyIndex = 0;
            itemsToDestroy = null;
            base.Reset();
        }
    }

}