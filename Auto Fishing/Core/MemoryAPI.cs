using System;
using System.Runtime.InteropServices;
using System.Text;

namespace Auto_Fishing
{
    public static class MemoryAPI
    {
        [DllImport("kernel32.dll")]
        public static extern IntPtr OpenProcess(int dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll")]
        public static extern bool ReadProcessMemory(IntPtr hProcess, int lpBaseAddress, byte[] lpBuffer, int dwSize, out int lpNumberOfBytesRead);

        // 内存写入 API
        [DllImport("kernel32.dll")]
        public static extern bool WriteProcessMemory(IntPtr hProcess, int lpBaseAddress, byte[] lpBuffer, int nSize, out int lpNumberOfBytesWritten);

        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr hObject);

        // 从只读权限改为拥有 “所有访问权限”（最高权限，才能写入内存）
        public const int PROCESS_ALL_ACCESS = 0x001F0FFF;

        // 跨进程修改内存保护属性 API
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool VirtualProtectEx(IntPtr hProcess, IntPtr lpAddress, UIntPtr dwSize, uint flNewProtect, out uint lpflOldProtect);

        public const uint PAGE_EXECUTE_READWRITE = 0x40;


        // ========================== 读取方法 ==========================
        public static int ReadInteger(IntPtr handle, int address)
        {
            byte[] buffer = new byte[4];
            ReadProcessMemory(handle, address, buffer, 4, out _);
            return BitConverter.ToInt32(buffer, 0);
        }

        public static ulong ReadQword(IntPtr handle, int address)
        {
            byte[] buffer = new byte[8];
            ReadProcessMemory(handle, address, buffer, 8, out _);
            return BitConverter.ToUInt64(buffer, 0);
        }

        public static float ReadFloat(IntPtr handle, int address)
        {
            byte[] buffer = new byte[4];
            ReadProcessMemory(handle, address, buffer, 4, out _);
            return BitConverter.ToSingle(buffer, 0);
        }

        public static byte[] ReadBytes(IntPtr handle, int address, int length)
        {
            byte[] buffer = new byte[length];
            ReadProcessMemory(handle, address, buffer, length, out _);
            return buffer;
        }

        public static string ReadString(IntPtr handle, int address, int maxLength = 256)
        {
            byte[] buffer = ReadBytes(handle, address, maxLength);
            int len = 0;
            while (len < buffer.Length && buffer[len] != 0) len++;
            return Encoding.UTF8.GetString(buffer, 0, len);
        }

        // ========================== 补充：无符号读取 ==========================
        public static uint ReadUInt32(IntPtr handle, int address)
        {
            byte[] buffer = new byte[4];
            ReadProcessMemory(handle, address, buffer, 4, out _);
            return BitConverter.ToUInt32(buffer, 0);
        }

        // ========================== 写入方法 ==========================
        public static void WriteInteger(IntPtr handle, int address, int value)
        {
            WriteProcessMemory(handle, address, BitConverter.GetBytes(value), 4, out _);
        }

        public static void WriteFloat(IntPtr handle, int address, float value)
        {
            WriteProcessMemory(handle, address, BitConverter.GetBytes(value), 4, out _);
        }

        public static void WriteQword(IntPtr handle, int address, ulong value)
        {
            WriteProcessMemory(handle, address, BitConverter.GetBytes(value), 8, out _);
        }
    }
}