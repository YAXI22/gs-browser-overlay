using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace FufuPluginTools
{
    /// <summary>安全测试宿主：模拟启动器的 LoadLibrary 注入，验证 DLL 是否会拉起目标程序。</summary>
    internal static class LoadTest
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        private static void Main(string[] args)
        {
            if (args.Length < 1) { Console.WriteLine("用法: LoadTest <dll> [标记文件]"); return; }
            string dll = args[0];
            string marker = args.Length > 1 ? args[1] : null;

            Console.WriteLine("LoadLibrary: " + dll);
            IntPtr h = LoadLibraryW(dll);
            if (h == IntPtr.Zero)
            {
                Console.WriteLine("加载失败, GetLastError=" + Marshal.GetLastWin32Error());
                return;
            }
            Console.WriteLine("加载成功, 句柄=" + h);

            bool seen = false;
            for (int i = 0; i < 12 && marker != null; i++)
            {
                Thread.Sleep(500);
                if (File.Exists(marker)) { Console.WriteLine("标记文件出现（约 " + (i + 1) * 0.5 + " 秒）"); seen = true; break; }
            }
            if (marker != null) Console.WriteLine("标记文件存在: " + seen);
            Thread.Sleep(500);
            Console.WriteLine("测试结束（不卸载 DLL，与游戏进程一致）");
        }
    }
}
