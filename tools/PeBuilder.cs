using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FufuPluginTools
{
    /// <summary>
    /// 生成最小的 x64 原生 DLL。
    ///
    /// 用法一（启动器插件 / 普通注入）：
    ///   PeBuilder &lt;要执行的命令行&gt; &lt;输出.dll&gt;
    ///
    /// 用法二（丢进游戏目录的代理 DLL）：
    ///   PeBuilder &lt;要执行的命令行&gt; &lt;输出.dll&gt; --proxy &lt;系统DLL全路径&gt; &lt;本DLL名&gt; &lt;导出1,导出2,...&gt;
    ///   会把系统同名 DLL 的导出全部转发过去，游戏照常运行；DllMain 顺便拉起悬浮窗。
    ///
    /// 本机没有 C/C++ 编译器，所以这里直接手写 PE 头 + x64 机器码。
    /// </summary>
    internal static class PeBuilder
    {
        private const int TEXT_RVA = 0x1000;
        private const int TEXT_RAW = 0x200;
        private const int DATA_RVA = 0x2000;
        private const int DATA_RAW = 0x400;

        private const int OFF_CMD = 0x000;
        private const int OFF_DESC = 0x100;
        private const int OFF_ILT = 0x130;
        private const int OFF_IAT = 0x150;
        private const int OFF_NAMES = 0x170;
        private const int OFF_K32NAME = 0x1A0;
        private const int OFF_SELFNAME = 0x1C0;
        private const int OFF_RELOC = 0x1E0;
        private const int OFF_EXPORT = 0x240;
        private const int OFF_EDATA = 0x240;   // 导出区起点（目录+表+字符串连续存放）

        private static void Main(string[] args)
        {
            if (args.Length < 2) { Usage(); return; }
            try
            {
                byte[] dll;
                if (args.Length >= 5 && args[2] == "--proxyauto")
                {
                    string[] all = ExportReader.ReadExportNames(args[3]);
                    if (all.Length == 0) throw new Exception("没有读到 " + args[3] + " 的导出函数");
                    Console.WriteLine("自动枚举导出: " + all.Length + " 个");
                    dll = BuildProxy(args[0], args[3], args[4], all);
                }
                else if (args.Length >= 6 && args[2] == "--proxy")
                {
                    dll = BuildProxy(args[0], args[3], args[4],
                                     args[5].Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
                }
                else
                {
                    dll = Build(args[0]);
                }
                File.WriteAllBytes(args[1], dll);
                Console.WriteLine("已生成 " + args[1] + "（" + dll.Length + " 字节）");
                Console.WriteLine("内嵌命令行: " + args[0]);
            }
            catch (Exception ex)
            {
                Console.WriteLine("生成失败: " + ex.GetType().Name + ": " + ex.Message);
                Environment.Exit(1);
            }
        }

        private static void Usage()
        {
            Console.WriteLine("用法:");
            Console.WriteLine("  PeBuilder <命令行> <输出.dll>");
            Console.WriteLine("  PeBuilder <命令行> <输出.dll> --proxy <系统DLL全路径> <本DLL名> <导出1,导出2,...>");
            Console.WriteLine("  PeBuilder <命令行> <输出.dll> --proxyauto <系统DLL全路径> <本DLL名>   ← 自动转发全部导出");
        }

        internal static byte[] Build(string commandLine)
        {
            return BuildInternal(commandLine, null, null, null);
        }

        internal static byte[] BuildProxy(string commandLine, string targetFullPath, string selfName, string[] exports)
        {
            if (exports == null || exports.Length == 0) throw new ArgumentException("代理模式必须给出导出函数名");
            return BuildInternal(commandLine, targetFullPath, selfName, exports);
        }

        private static byte[] BuildInternal(string commandLine, string targetFullPath, string selfName, string[] exports)
        {
            // ---- 机器码：DllMain -> CreateThread -> Sleep -> WinExec ----
            Asm a = new Asm();
            a.SubRsp(0x38);
            a.CmpEdx(1);
            a.JneShort("ret");
            a.XorEcx();
            a.XorEdx();
            a.LeaR8ToLabel("thread");
            a.XorR9d();
            a.MovQwordAtRsp(0x20, 0);
            a.MovQwordAtRsp(0x28, 0);
            a.CallIat(0);                       // CreateThread
            a.Mark("ret");
            a.MovEax(1);
            a.AddRsp(0x38);
            a.Ret();

            a.Mark("thread");
            a.SubRsp(0x28);
            a.MovEcx(2000);
            a.CallIat(1);                       // Sleep(2000)
            a.LeaRcxToData(OFF_CMD);
            a.MovEdx(1);                        // SW_SHOWNORMAL
            a.CallIat(2);                       // WinExec
            a.XorEax();
            a.AddRsp(0x28);
            a.Ret();

            byte[] code = a.Assemble();

            // ---- 数据段 ----
            byte[] data = new byte[Math.Max(OFF_EDATA, 0x400)];
            byte[] cmd = Encoding.Default.GetBytes(commandLine);
            if (cmd.Length > 0xE0) throw new ArgumentException("命令行过长");
            Array.Copy(cmd, 0, data, OFF_CMD, cmd.Length);
            data[OFF_CMD + cmd.Length] = 0;

            WriteHintName(data, OFF_NAMES + 0x00, "CreateThread");
            WriteHintName(data, OFF_NAMES + 0x10, "Sleep");
            WriteHintName(data, OFF_NAMES + 0x18, "WinExec");
            WriteAscii(data, OFF_K32NAME, "kernel32.dll");

            long[] thunks =
            {
                DATA_RVA + OFF_NAMES + 0x00,
                DATA_RVA + OFF_NAMES + 0x10,
                DATA_RVA + OFF_NAMES + 0x18,
                0
            };
            for (int i = 0; i < 4; i++)
            {
                WriteU64(data, OFF_ILT + i * 8, thunks[i]);
                WriteU64(data, OFF_IAT + i * 8, thunks[i]);
            }

            WriteU32(data, OFF_DESC + 0, (uint)(DATA_RVA + OFF_ILT));
            WriteU32(data, OFF_DESC + 4, 0);
            WriteU32(data, OFF_DESC + 8, 0);
            WriteU32(data, OFF_DESC + 12, (uint)(DATA_RVA + OFF_K32NAME));
            WriteU32(data, OFF_DESC + 16, (uint)(DATA_RVA + OFF_IAT));

            WriteU32(data, OFF_RELOC + 0, TEXT_RVA);
            WriteU32(data, OFF_RELOC + 4, 12);
            WriteU16(data, OFF_RELOC + 8, 0);
            WriteU16(data, OFF_RELOC + 10, 0);

            int dataLen = OFF_EDATA;

            // ---- 导出表（代理模式）----
            if (targetFullPath != null)
            {
                List<string> names = new List<string>(exports);
                int n = names.Count;

                MemoryStream es = new MemoryStream();
                BinaryWriter ew = new BinaryWriter(es);
                es.SetLength(OFF_EDATA);
                es.Position = OFF_EDATA;

                // 布局：导出目录(40) | EAT(n*4) | 名字指针(n*4) | 序号(n*2) | 名字串 | 转发串 | 本DLL名
                int eatOff = OFF_EXPORT + 40;
                int npOff = eatOff + n * 4;
                int ordOff = npOff + n * 4;
                int strOff = ordOff + n * 2;
                es.Position = strOff;

                List<int> nameRvas = new List<int>();
                foreach (string s in names)
                {
                    nameRvas.Add(DATA_RVA + (int)es.Position);
                    WriteZ(ew, s);
                    if ((es.Position & 1) == 1) ew.Write((byte)0);
                }

                List<int> fwdRvas = new List<int>();
                foreach (string s in names)
                {
                    fwdRvas.Add(DATA_RVA + (int)es.Position);
                    WriteZ(ew, targetFullPath + "." + s);
                    if ((es.Position & 1) == 1) ew.Write((byte)0);
                }

                int selfRva = DATA_RVA + (int)es.Position;
                WriteZ(ew, selfName);
                if ((es.Position & 1) == 1) ew.Write((byte)0);

                dataLen = (int)es.Position;

                // 目录
                es.Position = OFF_EXPORT;
                ew.Write((uint)0);
                ew.Write((uint)0);
                ew.Write((ushort)0);
                ew.Write((ushort)0);
                ew.Write((uint)selfRva);
                ew.Write((uint)1);
                ew.Write((uint)n);
                ew.Write((uint)n);
                ew.Write((uint)(DATA_RVA + eatOff));
                ew.Write((uint)(DATA_RVA + npOff));
                ew.Write((uint)(DATA_RVA + ordOff));

                es.Position = eatOff;
                foreach (int r in fwdRvas) ew.Write((uint)r);

                es.Position = npOff;
                foreach (int r in nameRvas) ew.Write((uint)r);

                es.Position = ordOff;
                for (int i = 0; i < n; i++) ew.Write((ushort)i);

                ew.Flush();
                byte[] exportData = es.ToArray();
                if (exportData.Length > data.Length) Array.Resize(ref data, exportData.Length);
                // 只覆盖导出区，切勿动前面的导入表
                int copyLen = exportData.Length - OFF_EXPORT;
                Array.Copy(exportData, OFF_EXPORT, data, OFF_EXPORT, copyLen);
            }

            Array.Resize(ref data, Math.Max(dataLen, OFF_EDATA));

            bool hasExport = targetFullPath != null;
            int exportSize = hasExport ? (dataLen - OFF_EXPORT) : 0;
            return AssemblePe(code, data, hasExport, exportSize);
        }

        private static byte[] AssemblePe(byte[] code, byte[] data, bool hasExport, int exportSize)
        {
            int dataRawSize = Align(data.Length, 0x200);
            int imageSize = DATA_RVA + Align(data.Length, 0x1000);

            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms);

            w.Write((ushort)0x5A4D);
            for (int i = 0; i < 29; i++) w.Write((ushort)0);
            w.Write((uint)0x80);
            w.Write(Encoding.ASCII.GetBytes("This program cannot be run in DOS mode.\r\n$"));
            while (ms.Position < 0x80) w.Write((byte)0);

            w.Write(0x00004550u);
            w.Write((ushort)0x8664);
            w.Write((ushort)2);
            w.Write((uint)0);
            w.Write((uint)0);
            w.Write((uint)0);
            w.Write((ushort)0xF0);
            w.Write((ushort)0x2122);

            w.Write((ushort)0x20B);
            w.Write((byte)14);
            w.Write((byte)0);
            w.Write((uint)0x200);
            w.Write((uint)dataRawSize);
            w.Write((uint)0);
            w.Write((uint)TEXT_RVA);
            w.Write((uint)TEXT_RVA);
            w.Write((ulong)0x180000000);
            w.Write((uint)0x1000);
            w.Write((uint)0x200);
            w.Write((ushort)6); w.Write((ushort)0);
            w.Write((ushort)0); w.Write((ushort)0);
            w.Write((ushort)6); w.Write((ushort)0);
            w.Write((uint)0);
            w.Write((uint)imageSize);
            w.Write((uint)0x200);
            w.Write((uint)0);
            w.Write((ushort)2);
            w.Write((ushort)0x0140);
            w.Write((ulong)0x100000);
            w.Write((ulong)0x1000);
            w.Write((ulong)0x100000);
            w.Write((ulong)0x1000);
            w.Write((uint)0);
            w.Write((uint)16);

            uint[] dirs = new uint[32];
            if (hasExport) { dirs[0] = DATA_RVA + OFF_EXPORT; dirs[1] = (uint)exportSize; }
            dirs[1 * 2] = DATA_RVA + OFF_DESC; dirs[1 * 2 + 1] = 40;
            dirs[5 * 2] = DATA_RVA + OFF_RELOC; dirs[5 * 2 + 1] = 12;
            foreach (uint v in dirs) w.Write(v);

            WriteSection(w, ".text", (uint)code.Length, TEXT_RVA, 0x200, TEXT_RAW, 0x60000020);
            WriteSection(w, ".data", (uint)data.Length, DATA_RVA, (uint)dataRawSize, DATA_RAW, 0xC0000040);

            while (ms.Position < 0x200) w.Write((byte)0);
            w.Write(code);
            while (ms.Position < TEXT_RAW + 0x200) w.Write((byte)0);
            w.Write(data);
            while (ms.Position < DATA_RAW + dataRawSize) w.Write((byte)0);

            w.Flush();
            return ms.ToArray();
        }

        private static int Align(int v, int al) { return (v + al - 1) / al * al; }

        private static void WriteSection(BinaryWriter w, string name, uint vsize, uint va,
                                         uint rawSize, uint rawPtr, uint chars)
        {
            byte[] n = new byte[8];
            byte[] src = Encoding.ASCII.GetBytes(name);
            Array.Copy(src, n, Math.Min(8, src.Length));
            w.Write(n);
            w.Write(vsize);
            w.Write(va);
            w.Write(rawSize);
            w.Write(rawPtr);
            w.Write((uint)0);
            w.Write((uint)0);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write(chars);
        }

        private static void WriteHintName(byte[] data, int off, string name)
        {
            WriteU16(data, off, 0);
            byte[] b = Encoding.ASCII.GetBytes(name);
            Array.Copy(b, 0, data, off + 2, b.Length);
            data[off + 2 + b.Length] = 0;
        }

        private static void WriteAscii(byte[] data, int off, string s)
        {
            byte[] b = Encoding.ASCII.GetBytes(s);
            Array.Copy(b, 0, data, off, b.Length);
            data[off + b.Length] = 0;
        }

        private static void WriteZ(BinaryWriter w, string s)
        {
            w.Write(Encoding.ASCII.GetBytes(s));
            w.Write((byte)0);
        }

        private static void WriteU16(byte[] d, int o, ushort v) { d[o] = (byte)v; d[o + 1] = (byte)(v >> 8); }
        private static void WriteU32(byte[] d, int o, uint v) { for (int i = 0; i < 4; i++) d[o + i] = (byte)(v >> (8 * i)); }
        private static void WriteU64(byte[] d, int o, long v) { for (int i = 0; i < 8; i++) d[o + i] = (byte)(v >> (8 * i)); }

        private sealed class Asm
        {
            private readonly List<byte> _code = new List<byte>();
            private readonly List<Fixup> _fixups = new List<Fixup>();
            private readonly Dictionary<string, int> _labels = new Dictionary<string, int>();

            private struct Fixup
            {
                public int Pos;
                public int Size;
                public bool RipRel;
                public string Label;
                public int TargetRva;
            }

            private int Pos { get { return _code.Count; } }
            private void Emit(params byte[] bytes) { _code.AddRange(bytes); }

            internal void Mark(string name) { _labels[name] = Pos; }
            internal void SubRsp(byte v) { Emit(0x48, 0x83, 0xEC, v); }
            internal void AddRsp(byte v) { Emit(0x48, 0x83, 0xC4, v); }
            internal void CmpEdx(byte v) { Emit(0x83, 0xFA, v); }

            internal void JneShort(string label)
            {
                Emit(0x75);
                _fixups.Add(new Fixup { Pos = Pos, Size = 1, RipRel = false, Label = label });
                Emit(0x00);
            }

            internal void XorEcx() { Emit(0x33, 0xC9); }
            internal void XorEdx() { Emit(0x33, 0xD2); }
            internal void XorR9d() { Emit(0x45, 0x33, 0xC9); }
            internal void XorEax() { Emit(0x33, 0xC0); }
            internal void Ret() { Emit(0xC3); }

            internal void MovEax(int v) { Emit(0xB8); EmitI32(v); }
            internal void MovEcx(int v) { Emit(0xB9); EmitI32(v); }
            internal void MovEdx(int v) { Emit(0xBA); EmitI32(v); }

            internal void MovQwordAtRsp(byte disp, int unused)
            {
                Emit(0x48, 0xC7, 0x44, 0x24, disp, 0x00, 0x00, 0x00, 0x00);
            }

            internal void LeaR8ToLabel(string label)
            {
                Emit(0x4C, 0x8D, 0x05);
                _fixups.Add(new Fixup { Pos = Pos, Size = 4, RipRel = true, Label = label });
                EmitI32(0);
            }

            internal void LeaRcxToData(int dataOffset)
            {
                Emit(0x48, 0x8D, 0x0D);
                _fixups.Add(new Fixup { Pos = Pos, Size = 4, RipRel = true, TargetRva = DATA_RVA + dataOffset });
                EmitI32(0);
            }

            internal void CallIat(int slot)
            {
                Emit(0xFF, 0x15);
                _fixups.Add(new Fixup { Pos = Pos, Size = 4, RipRel = true, TargetRva = DATA_RVA + OFF_IAT + slot * 8 });
                EmitI32(0);
            }

            private void EmitI32(int v)
            {
                _code.Add((byte)v);
                _code.Add((byte)(v >> 8));
                _code.Add((byte)(v >> 16));
                _code.Add((byte)(v >> 24));
            }

            internal byte[] Assemble()
            {
                byte[] code = _code.ToArray();
                foreach (Fixup f in _fixups)
                {
                    int target = f.TargetRva > 0 ? f.TargetRva : TEXT_RVA + _labels[f.Label];
                    int next = TEXT_RVA + f.Pos + f.Size;
                    int rel = target - next;
                    if (f.Size == 1)
                    {
                        if (rel < -128 || rel > 127) throw new InvalidOperationException("短跳转越界");
                        code[f.Pos] = (byte)rel;
                    }
                    else
                    {
                        code[f.Pos] = (byte)rel;
                        code[f.Pos + 1] = (byte)(rel >> 8);
                        code[f.Pos + 2] = (byte)(rel >> 16);
                        code[f.Pos + 3] = (byte)(rel >> 24);
                    }
                }
                return code;
            }
        }
    }
    /// <summary>读取一个 DLL 的导出函数名（用于自动生成全量转发的代理 DLL）。</summary>
    internal static class ExportReader
    {
        internal static string[] ReadExportNames(string path)
        {
            byte[] d = File.ReadAllBytes(path);
            int pe = BitConverter.ToInt32(d, 0x3C);
            int numSec = BitConverter.ToUInt16(d, pe + 6);
            int optSize = BitConverter.ToUInt16(d, pe + 20);
            int opt = pe + 24;
            bool plus = BitConverter.ToUInt16(d, opt) == 0x20B;
            int dd = opt + (plus ? 112 : 96);
            uint expRva = BitConverter.ToUInt32(d, dd);
            if (expRva == 0) return new string[0];

            int exp = Rva(d, expRva);
            int numNames = BitConverter.ToInt32(d, exp + 24);
            int namesRva = BitConverter.ToInt32(d, exp + 32);
            int names = Rva(d, (uint)namesRva);
            System.Collections.Generic.List<string> list = new System.Collections.Generic.List<string>();
            for (int i = 0; i < numNames; i++)
            {
                int nameRva = BitConverter.ToInt32(d, names + i * 4);
                int off = Rva(d, (uint)nameRva);
                if (off <= 0) continue;
                StringBuilder sb = new StringBuilder();
                while (off < d.Length && d[off] != 0 && sb.Length < 128) sb.Append((char)d[off++]);
                if (sb.Length > 0) list.Add(sb.ToString());
            }
            return list.ToArray();
        }

        private static int Rva(byte[] d, uint rva)
        {
            int pe = BitConverter.ToInt32(d, 0x3C);
            int n = BitConverter.ToUInt16(d, pe + 6);
            int optSize = BitConverter.ToUInt16(d, pe + 20);
            int sec = pe + 24 + optSize;
            for (int i = 0; i < n; i++)
            {
                int s = sec + i * 40;
                uint va = BitConverter.ToUInt32(d, s + 12);
                uint vs = BitConverter.ToUInt32(d, s + 8);
                uint raw = BitConverter.ToUInt32(d, s + 20);
                if (rva >= va && rva < va + Math.Max(vs, 1)) return (int)(rva - va + raw);
            }
            return -1;
        }
    }
}
