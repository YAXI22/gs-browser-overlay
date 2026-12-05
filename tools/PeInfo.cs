using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FufuPluginTools
{
    /// <summary>PE 体检：判断 DLL 是原生还是 .NET 程序集，列出导出函数，必要时搜索字符串。</summary>
    internal static class PeInfo
    {
        private static byte[] _data;

        private static int U16(int off) { return BitConverter.ToUInt16(_data, off); }
        private static int I32(int off) { return BitConverter.ToInt32(_data, off); }
        private static uint U32(int off) { return BitConverter.ToUInt32(_data, off); }
        private static ulong U64(int off) { return BitConverter.ToUInt64(_data, off); }

        private static int Main(string[] args)
        {
            if (args.Length < 1) { Console.WriteLine("用法: PeInfo <文件> [字符串关键字…]"); return 1; }
            _data = File.ReadAllBytes(args[0]);
            if (U16(0) != 0x5A4D) { Console.WriteLine("不是 PE 文件"); return 1; }

            int pe = I32(0x3C);
            if (I32(pe) != 0x00004550) { Console.WriteLine("PE 签名异常"); return 1; }

            int machine = U16(pe + 4);
            int numSections = U16(pe + 6);
            int optSize = U16(pe + 20);
            int opt = pe + 24;
            int magic = U16(opt);
            bool pe32Plus = magic == 0x20B;
            int dataDir = opt + (pe32Plus ? 112 : 96);
            int sections = opt + optSize;

            Console.WriteLine("文件      : " + args[0]);
            Console.WriteLine("大小      : " + _data.Length + " 字节");
            Console.WriteLine("架构      : " + MachineName(machine) + (pe32Plus ? " (x64)" : " (x86)"));

            uint clrRva = U32(dataDir + 14 * 8);
            uint clrSize = U32(dataDir + 14 * 8 + 4);
            Console.WriteLine("托管程序集: " + (clrSize > 0 ? "是 (.NET)" : "否 (原生)"));

            if (clrSize > 0)
            {
                int clrOff = RvaToOffset(clrRva);
                if (clrOff > 0 && clrOff + 16 < _data.Length)
                {
                    int metaRva = I32(clrOff + 8);
                    int metaOff = RvaToOffset((uint)metaRva);
                    if (metaOff > 0) Console.WriteLine("元数据签名: " + Encoding.ASCII.GetString(_data, metaOff, 4));
                }
            }

        /// <summary>列出导入的 DLL 与函数名。</summary>
        private static void DumpImports()
        {
            int pe = I32(0x3C);
            int optSize = U16(pe + 20);
            int opt = pe + 24;
            bool pe32Plus = U16(opt) == 0x20B;
            int dataDir = opt + (pe32Plus ? 112 : 96);
            uint impRva = U32(dataDir + 8);
            if (impRva == 0) { Console.WriteLine("无导入表"); return; }

            int imp = RvaToOffset(impRva);
            for (int i = 0; imp > 0 && i < 200; i++)
            {
                int e = imp + i * 20;
                uint nameRva = U32(e + 12);
                uint oft = U32(e + 0);
                uint ft = U32(e + 16);
                if (nameRva == 0 && ft == 0) break;
                int nameOff = RvaToOffset(nameRva);
                if (nameOff <= 0) break;
                string dll = ReadAscii(nameOff);
                var funcs = new System.Collections.Generic.List<string>();
                uint thunk = oft != 0 ? oft : ft;
                int tOff = RvaToOffset(thunk);
                for (int k = 0; tOff > 0 && k < 5000; k++)
                {
                    long v = pe32Plus ? (long)U64(tOff + k * 8) : U32(tOff + k * 4);
                    if (v == 0) break;
                    bool byOrdinal = pe32Plus ? ((v & 0x8000000000000000L) != 0) : ((v & 0x80000000) != 0);
                    if (byOrdinal) { funcs.Add("#" + (v & 0xFFFF)); continue; }
                    int hintName = RvaToOffset((uint)(v & 0x7FFFFFFF));
                    if (hintName <= 0) break;
                    funcs.Add(ReadAscii(hintName + 2));
                }
                Console.WriteLine("  " + dll + "  (" + funcs.Count + " 个: " + string.Join(", ", funcs.GetRange(0, Math.Min(4, funcs.Count)).ToArray()) + ")");
            }
        }
            uint expRva = U32(dataDir + 0);
            uint expSize = U32(dataDir + 0 + 4);
            Console.WriteLine("导出表    : " + (expSize > 0 ? expSize + " 字节" : "无"));
            if (expSize > 0)
            {
                int exp = RvaToOffset(expRva);
                if (exp > 0)
                {
                    int nameCount = I32(exp + 24);
                    int namesRva = I32(exp + 32);
                    int names = RvaToOffset((uint)namesRva);
                    Console.WriteLine("  导出函数:");
                    for (int i = 0; i < nameCount; i++)
                    {
                        int nameRva = I32(names + i * 4);
                        int nameOff = RvaToOffset((uint)nameRva);
                        if (nameOff > 0) Console.WriteLine("    " + ReadAscii(nameOff));
                    }
                }
            }

            if (args.Length > 1)
            {
                Console.WriteLine("字符串匹配:");
                HashSet<string> found = new HashSet<string>();
                for (int i = 1; i < args.Length; i++)
                {
                    string key = args[i];
                    foreach (string s in ScanStrings())
                        if (s.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 && found.Add(s))
                            Console.WriteLine("  [" + key + "] " + s);
                }
            }
            DumpImports();
            return 0;
        }

        private static IEnumerable<string> ScanStrings()
        {
            // ASCII
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _data.Length; i++)
            {
                byte b = _data[i];
                if (b >= 32 && b < 127) { sb.Append((char)b); continue; }
                if (sb.Length >= 5) yield return sb.ToString();
                sb.Length = 0;
            }
            if (sb.Length >= 5) yield return sb.ToString();

            // UTF-16LE
            StringBuilder w = new StringBuilder();
            for (int i = 0; i + 1 < _data.Length; i += 2)
            {
                char c = (char)(_data[i] | (_data[i + 1] << 8));
                if (c >= 32 && c < 0x3000 && c != 0xFFFF) { w.Append(c); continue; }
                if (w.Length >= 4) yield return w.ToString();
                w.Length = 0;
            }
            if (w.Length >= 4) yield return w.ToString();
        }

        private static string ReadAscii(int off)
        {
            StringBuilder sb = new StringBuilder();
            while (off < _data.Length && _data[off] != 0 && sb.Length < 200) sb.Append((char)_data[off++]);
            return sb.ToString();
        }

        private static int RvaToOffset(uint rva)
        {
            int pe = I32(0x3C);
            int numSections = U16(pe + 6);
            int optSize = U16(pe + 20);
            int sections = pe + 24 + optSize;
            for (int i = 0; i < numSections; i++)
            {
                int s = sections + i * 40;
                uint va = U32(s + 12);
                uint vsize = U32(s + 8);
                uint raw = U32(s + 20);
                if (rva >= va && rva < va + Math.Max(vsize, 1)) return (int)(rva - va + raw);
            }
            return -1;
        }

        private static string MachineName(int m)
        {
            switch (m)
            {
                case 0x8664: return "AMD64";
                case 0x14C: return "I386";
                case 0xAA64: return "ARM64";
                default: return "0x" + m.ToString("X4");
            }
        }
    }
}
