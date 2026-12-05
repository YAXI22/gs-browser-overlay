using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace FufuPluginTools
{
    /// <summary>
    /// 代理 DLL 测试：加载我们生成的 VERSION.dll，确认
    ///   1) 能 LoadLibrary
    ///   2) 导出函数存在并能被调用（转发到系统 version.dll 生效）
    ///   3) DllMain 里拉起了目标程序（标记文件）
    /// </summary>
    internal static class ProxyTest
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string path);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        [UnmanagedFunctionPointer(CallingConvention.Winapi, CharSet = CharSet.Unicode)]
        private delegate uint GetFileVersionInfoSizeW(string file, out uint handle);

        private static void Main(string[] args)
        {
            string dll = args[0];
            string probeFile = args.Length > 1 ? args[1] : @"C:\Windows\System32\notepad.exe";
            string marker = args.Length > 2 ? args[2] : null;

            IntPtr h = LoadLibraryW(dll);
            Console.WriteLine("LoadLibrary = " + (h != IntPtr.Zero ? "OK" : "失败 err=" + Marshal.GetLastWin32Error()));
            if (h == IntPtr.Zero) return;

            IntPtr fn = GetProcAddress(h, "GetFileVersionInfoSizeW");
            Console.WriteLine("GetProcAddress(GetFileVersionInfoSizeW) = " + (fn != IntPtr.Zero ? "OK" : "NULL"));

            if (fn != IntPtr.Zero)
            {
                GetFileVersionInfoSizeW call =
                    (GetFileVersionInfoSizeW)Marshal.GetDelegateForFunctionPointer(fn, typeof(GetFileVersionInfoSizeW));
                uint handle;
                uint size = call(probeFile, out handle);
                Console.WriteLine("调用转发函数(" + Path.GetFileName(probeFile) + ") = " + size +
                                  (size > 0 ? "  -> 转发成功" : "  -> 返回 0，可能失败"));
            }

            if (marker != null)
            {
                bool ok = false;
                for (int i = 0; i < 12; i++)
                {
                    Thread.Sleep(500);
                    if (File.Exists(marker)) { ok = true; Console.WriteLine("标记文件出现（" + (i + 1) * 0.5 + " 秒）"); break; }
                }
                Console.WriteLine("DllMain 拉起程序: " + ok);
            }
        }
    }
}
