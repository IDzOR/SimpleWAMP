using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SimpleWamp.Core
{
    // The few PE facts needed to judge a PHP build. Damaged or foreign files give "unknown", never an exception.
    public static class PeFile
    {
        public const int MachineX64 = 0x8664;
        public const int MachineX86 = 0x14c;

        public static int Machine(string path)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new BinaryReader(stream))
                {
                    if (stream.Length < 0x40 || reader.ReadUInt16() != 0x5A4D) return 0;
                    stream.Position = 0x3C;
                    long header = reader.ReadUInt32();
                    if (header + 6 > stream.Length) return 0;
                    stream.Position = header;
                    return reader.ReadUInt32() == 0x4550 ? reader.ReadUInt16() : 0;
                }
            }
            catch (Exception e) when (Configuration.IsIoError(e)) { return 0; }
        }

        // Lower-case names of the libraries in the import and delay-import tables.
        public static IReadOnlyList<string> Imports(string path)
        {
            var names = new List<string>();
            try
            {
                var data = File.ReadAllBytes(path);
                int header = BitConverter.ToInt32(data, 0x3C);
                if (BitConverter.ToUInt32(data, header) != 0x4550) return names;
                int sections = BitConverter.ToUInt16(data, header + 6);
                int optional = header + 24;
                int table = optional + BitConverter.ToUInt16(data, header + 20);
                int directories = optional + (BitConverter.ToUInt16(data, optional) == 0x10B ? 96 : 112);
                ReadTable(1, 20, 12);
                ReadTable(13, 32, 4);

                void ReadTable(int directory, int entrySize, int nameOffset)
                {
                    int rva = BitConverter.ToInt32(data, directories + directory * 8);
                    if (rva == 0) return;
                    for (int entry = Offset(rva); entry >= 0 && entry + entrySize <= data.Length; entry += entrySize)
                    {
                        int name = BitConverter.ToInt32(data, entry + nameOffset);
                        int start = name == 0 ? -1 : Offset(name);
                        if (start < 0) return;
                        int end = Array.IndexOf(data, (byte)0, start);
                        if (end < 0) return;
                        var text = Encoding.ASCII.GetString(data, start, end - start).ToLowerInvariant();
                        if (!names.Contains(text)) names.Add(text);
                    }
                }

                int Offset(int rva)
                {
                    for (int i = 0; i < sections; i++)
                    {
                        int section = table + i * 40;
                        int address = BitConverter.ToInt32(data, section + 12);
                        int size = Math.Max(BitConverter.ToInt32(data, section + 8), BitConverter.ToInt32(data, section + 16));
                        if (rva >= address && rva - address < size) return rva - address + BitConverter.ToInt32(data, section + 20);
                    }
                    return -1;
                }
            }
            catch (Exception e) when (Configuration.IsIoError(e) || e is ArgumentException || e is IndexOutOfRangeException) { }
            return names;
        }
    }
}
