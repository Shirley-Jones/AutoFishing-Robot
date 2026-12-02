using System;
using System.Windows.Forms;

namespace Auto_Fishing
{
    public static class LogHelper
    {
        private static TextBox _box;

        /// <summary>
        /// Main 窗体加载时调用，把 TextBox 交给日志系统
        /// </summary>
        public static void Attach(TextBox box)
        {
            _box = box;
        }

        /// <summary>
        /// 全局日志：任何文件直接 LogHelper.Log("...")
        /// </summary>
        public static void Log(string message)
        {
            if (_box == null) return;

            if (_box.InvokeRequired)
            {
                _box.BeginInvoke(new Action(() => Log(message)));
                return;
            }

            string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}",
                DateTime.Now, message);

            // 追加一行
            _box.AppendText(line + Environment.NewLine);

            // 自动滚动到底部
            _box.SelectionStart = _box.TextLength;
            _box.ScrollToCaret();

            // 限制总长度，防止无限增长（约 20 万字符，超出删前一半）
            const int MAX_CHARS = 200000;
            if (_box.TextLength > MAX_CHARS)
            {
                _box.Text = _box.Text.Substring(_box.TextLength / 2);
                _box.SelectionStart = _box.TextLength;
                _box.ScrollToCaret();
            }
        }
    }
}