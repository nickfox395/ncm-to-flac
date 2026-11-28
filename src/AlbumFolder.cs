using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CloudAudio
{
    internal static class AlbumFolder
    {
        // Read the finished FLAC so albums already present in the audio work as well.
        static string ReadAlbum(string file)
        {
            using (var reader = new BinaryReader(File.OpenRead(file)))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "fLaC") throw new InvalidDataException("FLAC 文件头异常。");
                int header;
                do
                {
                    header = reader.ReadByte();
                    int size = reader.ReadByte() << 16 | reader.ReadByte() << 8 | reader.ReadByte();
                    long end = reader.BaseStream.Position + size;
                    if (end > reader.BaseStream.Length) throw new EndOfStreamException();
                    if ((header & 127) == 4)
                    {
                        int vendor = ReadLength(reader, end);
                        reader.BaseStream.Position += vendor;
                        if (end - reader.BaseStream.Position < 4) throw new EndOfStreamException();
                        uint count = reader.ReadUInt32();
                        for (uint i = 0; i < count; i++)
                        {
                            int length = ReadLength(reader, end);
                            string tag = Encoding.UTF8.GetString(reader.ReadBytes(length));
                            if (tag.StartsWith("ALBUM=", StringComparison.OrdinalIgnoreCase) &&
                                !String.IsNullOrWhiteSpace(tag.Substring(6))) return tag.Substring(6);
                        }
                    }
                    reader.BaseStream.Position = end;
                } while ((header & 128) == 0);
                return null;
            }
        }

        static int ReadLength(BinaryReader reader, long end)
        {
            if (end - reader.BaseStream.Position < 4) throw new EndOfStreamException();
            uint size = reader.ReadUInt32();
            if (size > end - reader.BaseStream.Position) throw new InvalidDataException("FLAC 标签长度异常。");
            return (int)size;
        }

        public static string NameFor(string flac)
        {
            string album = ReadAlbum(flac);
            if (album == null) return "未知专辑";
            var name = new StringBuilder(album);
            foreach (char c in Path.GetInvalidFileNameChars()) name.Replace(c, '_');
            string safe = name.ToString().Trim().TrimEnd(' ', '.');
            if (safe.Length == 0) safe = "专辑";
            if (Regex.IsMatch(safe, @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³])\s*(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                safe = "_" + safe;
            if (safe.Length > 100) safe = safe.Substring(0, Char.IsHighSurrogate(safe[99]) ? 99 : 100);
            if (safe == album) return safe;
            // Distinct albums such as A/B and A:B should keep distinct folders.
            using (var sha = SHA256.Create())
                return safe + " [" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(album)), 0, 5).Replace("-", "") + "]";
        }
    }
}
