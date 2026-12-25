using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RobotTwin.CoreSim.Firmware.Debug
{
    /// <summary>A symbol of an ELF file: a function or a variable with its address and size.</summary>
    public readonly struct ElfSymbol
    {
        public ElfSymbol(string name, uint value, uint size, byte type, ushort section)
        {
            Name = name;
            Value = value;
            Size = size;
            Type = type;
            Section = section;
        }

        public string Name { get; }
        public uint Value { get; }
        public uint Size { get; }

        /// <summary>STT_* (1 = object, 2 = function).</summary>
        public byte Type { get; }

        public ushort Section { get; }
        public bool IsFunction => Type == 2;
        public bool IsObject => Type == 1;
    }

    /// <summary>
    /// [debug] The parts of a 32-bit little-endian ELF file a debugger needs (avr-gcc's output for the Uno and Nano):
    /// sections by name and the symbol table. Nothing is executed or relocated; the program itself comes from the HEX.
    /// </summary>
    public sealed class ElfImage
    {
        private readonly byte[] _data;
        private readonly Dictionary<string, (int Offset, int Size)> _sections = new Dictionary<string, (int, int)>(StringComparer.Ordinal);

        private readonly List<(uint Address, int Offset, int Size)> _loaded = new List<(uint, int, int)>();

        private ElfImage(byte[] data)
        {
            _data = data;
        }

        public ushort Machine { get; private set; }

        public IReadOnlyList<ElfSymbol> Symbols { get; private set; } = Array.Empty<ElfSymbol>();

        /// <summary>[esp32emu] Where execution starts (e_entry).</summary>
        public uint Entry { get; private set; }

        /// <summary>[esp32emu] The loadable segments (PT_LOAD): address, bytes in the file, size in memory (the rest is zero).</summary>
        public IReadOnlyList<(uint Address, byte[] Bytes, uint MemorySize)> Segments { get; private set; } = Array.Empty<(uint, byte[], uint)>();

        public static ElfImage Read(byte[] data)
        {
            if (data.Length < 52 || data[0] != 0x7F || data[1] != (byte)'E' || data[2] != (byte)'L' || data[3] != (byte)'F')
            {
                throw Told.BadData("ELF dosyası değil.", "Not an ELF file.");
            }

            if (data[4] != 1 || data[5] != 1) throw Told.BadData("Yalnız 32 bit, little-endian ELF okunur.", "Only 32-bit, little-endian ELF files can be read.");
            var elf = new ElfImage(data);
            elf.Machine = U16(data, 18);
            elf.Entry = U32(data, 24);
            long phoff = U32(data, 28), taken = 0;
            int phentsize = U16(data, 42), phnum = U16(data, 44);
            var segments = new List<(uint, byte[], uint)>();
            for (int i = 0; i < phnum && phoff > 0 && phentsize >= 32; i++)
            {
                long at = phoff + (long)i * phentsize;   // [esp-elf] a table said to lie past 2 GB is not in the file
                if (at + 32 > data.Length) break;
                int h = (int)at;
                if (U32(data, h) != 1) continue;   // PT_LOAD
                int offset = (int)U32(data, h + 4), fileSize = (int)U32(data, h + 16);
                uint address = U32(data, h + 8), memorySize = U32(data, h + 20);
                if (offset < 0 || fileSize < 0 || (long)offset + fileSize > data.Length) continue;
                // (a program's segments are parts of its file: many that say they are all of it would fill the memory)
                if ((taken += fileSize) > 2L * data.Length) throw Damaged();
                var bytes = new byte[fileSize];
                Array.Copy(data, offset, bytes, 0, fileSize);
                segments.Add((address, bytes, memorySize));
            }

            elf.Segments = segments;
            int shoff = (int)U32(data, 32);
            int shentsize = U16(data, 46), shnum = U16(data, 48), shstrndx = U16(data, 50);
            if (shoff <= 0 || shentsize < 40 || shnum == 0 || shoff + (long)shnum * shentsize > data.Length)
            {
                throw Damaged();
            }

            var headers = new (uint Name, uint Type, int Offset, int Size, uint Link)[shnum];
            for (int i = 0; i < shnum; i++)
            {
                int h = shoff + i * shentsize;
                uint type = U32(data, h + 4);
                int offset = (int)U32(data, h + 16), size = (int)U32(data, h + 20);
                if (type == 8) size = 0;   // SHT_NOBITS (.bss): no bytes in the file
                if (offset < 0 || size < 0 || (long)offset + size > data.Length) size = 0;
                headers[i] = (U32(data, h), type, offset, size, U32(data, h + 24));
                if (size > 0 && (U32(data, h + 8) & 2) != 0) elf._loaded.Add((U32(data, h + 12), offset, size));   // SHF_ALLOC
            }

            int strOffset = shstrndx < shnum ? headers[shstrndx].Offset : 0;
            for (int i = 0; i < shnum; i++)
            {
                string name = CString(data, strOffset + (int)headers[i].Name);
                if (name.Length > 0 && !elf._sections.ContainsKey(name)) elf._sections[name] = (headers[i].Offset, headers[i].Size);
            }

            // SHT_SYMTAB with its string table (sh_link)
            var symbols = new List<ElfSymbol>();
            long letters = 0;
            for (int i = 0; i < shnum; i++)
            {
                if (headers[i].Type != 2 || headers[i].Link >= shnum) continue;
                int strtab = headers[(int)headers[i].Link].Offset;
                for (int s = headers[i].Offset; s + 16 <= headers[i].Offset + headers[i].Size; s += 16)
                {
                    string name = CString(data, strtab + (int)U32(data, s));
                    if (name.Length == 0) continue;
                    if ((letters += name.Length) > 8L * data.Length + 65536) throw Damaged();   // names that never end, each the rest of the file
                    symbols.Add(new ElfSymbol(name, U32(data, s + 4), U32(data, s + 8), (byte)(data[s + 12] & 0xF), U16(data, s + 14)));
                }
            }

            elf.Symbols = symbols;
            return elf;
        }

        private static InvalidDataException Damaged() => Told.BadData("ELF bölüm tablosu bozuk.", "The ELF file's section table is damaged.");

        /// <summary>The bytes of a section (empty when the file has no such section).</summary>
        public ReadOnlySpan<byte> Section(string name) =>
            _sections.TryGetValue(name, out var s) ? new ReadOnlySpan<byte>(_data, s.Offset, s.Size) : ReadOnlySpan<byte>.Empty;

        /// <summary>
        /// [rtc-saati] The sections with bytes of their own that start in an address range, as a chip's image has them. (A segment's
        /// bytes also cover what lies between two of its sections, a variable no start may set among them.)
        /// </summary>
        public IEnumerable<(uint Address, byte[] Bytes)> LoadedIn(uint start, uint size)
        {
            foreach (var (address, offset, length) in _loaded)
                if (address - start < size)
                    yield return (address, new ReadOnlySpan<byte>(_data, offset, length).ToArray());
        }

        public bool HasSection(string name) => _sections.TryGetValue(name, out var s) && s.Size > 0;

        internal static ushort U16(byte[] d, int o) => (ushort)(d[o] | (d[o + 1] << 8));

        internal static uint U32(byte[] d, int o) => (uint)(d[o] | (d[o + 1] << 8) | (d[o + 2] << 16) | (d[o + 3] << 24));

        internal static string CString(byte[] d, int o)
        {
            if (o < 0 || o >= d.Length) return string.Empty;
            int end = o;
            while (end < d.Length && d[end] != 0) end++;
            return Encoding.UTF8.GetString(d, o, end - o);
        }
    }
}
