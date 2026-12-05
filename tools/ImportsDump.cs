using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FufuPluginTools
{
    /// <summary>列出 PE 文件的导入 DLL 与导入函数（用于挑选代理 DLL 的目标）。</summary>
    internal static class ImportsDump
    {
        private static byte[] _d;
        private static int U16(int o) { return BitConverter.ToUInt16(_d, o); }
        private static int I32(int o) { return BitConverter.ToInt32(_d, o); }
        private static uint U32(int o) { return BitConverter.ToUInt32(_d, o); }
        private static ulong U64(int o) { return BitConverter.ToUInt64(_d, o); }

        private static void Main(string[] args)
        {
            if (args.Length < 1) { Console.WriteLine("用法: ImportsDump <exe>"); return; }
            _d = File.ReadAllBytes(args[0]);
            int pe = I32(0x3C);
            int opt = pe + 24;
            int optSize = U16(pe + 20);
            bool plus = U16(opt) == 0x20B;
            int dd = opt + (plus ? 112 : 96);
            uint impRva = U32(dd + 8);
            if (impRva == 0) { Console.WriteLine("无导入表"); return; }

            int imp = Rva(impRva);
            Console.WriteLine("DLL\t函数数\t示例");
            for (int i = 0; i < 500; i++)
            {
                int e = imp + i * 20;
                uint nameRva = U32(e + 12);
                uint oft = U32(e + 0);
                uint ft = U32(e + 16);
                if (nameRva == 0 && ft == 0) break;
                string dll = Ascii(Rva(nameRva));
                List<string> names = new List<string>();
                uint thunk = oft != 0 ? oft : ft;
                int t = Rva(thunk);
                if (t > 0)
                {
                    for (int k = 0; k < 4000; k++)
                    {
                        ulong v = plus ? U64(t + k * 8) : U32(t + k * 4);
                        if (v == 0) break;
                        bool ord = plus ? ((v >> 63) != 0) : ((v >> 31) != 0);
                        if (ord) { names.Add("#" + (v & 0xFFFF)); continue; }
                        int hn = Rva((uint)(v & 0x7FFFFFFF));
                        if (hn <= 0) break;
                        names.Add(Ascii(hn + 2));
                    }
                }
                Console.WriteLine(dll + "\t" + names.Count + "\t" +
                                  string.Join(", ", names.GetRange(0, Math.Min(6, names.Count)).ToArray()));
            }
        }

        private static int Rva(uint rva)
        {
            int pe = I32(0x3C);
            int n = U16(pe + 6);
            int optSize = U16(pe + 20);
            int sec = pe + 24 + optSize;
            for (int i = 0; i < n; i++)
            {
                int s = sec + i * 40;
                uint va = U32(s + 12);
                uint vs = U32(s + 8);
                uint raw = U32(s + 20);
                if (rva >= va && rva < va + Math.Max(vs, 1)) return (int)(rva - va + raw);
            }
            return -1;
        }

        private static string Ascii(int off)
        {
            if (off < 0) return "";
            StringBuilder sb = new StringBuilder();
            while (off < _d.Length && _d[off] != 0 && sb.Length < 120) sb.Append((char)_d[off++]);
            return sb.ToString();
        }
    }
}
