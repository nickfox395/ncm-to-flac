using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CloudAudio
{
    internal sealed class SourceSkipped : Exception
    {
        public SourceSkipped(string message) : base(message) { }
    }

    internal static class Converter
    {
        static void Skip(BinaryReader reader, long size)
        {
            Stream s = reader.BaseStream;
            if (size > s.Length - s.Position)
                throw new InvalidDataException("NCM 数据不完整，请重新下载歌曲。");
            s.Position += size;
        }

        // A FLAC metadata block has a 24-bit length, including the picture description.
        const int MaxCoverBytes = 0xffffff - 64;

        static byte[] ReadMap(BinaryReader reader, out byte[] cover, out bool hasOuterImage, out SongTags tags)
        {
            if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != "CTENFDAM")
                throw new InvalidDataException("文件头无法识别为 NCM。");
            Skip(reader, 2);
            uint length = reader.ReadUInt32();
            if (length < 16 || length > 65536 || length % 16 != 0)
                throw new InvalidDataException("NCM 密钥块长度异常。");
            byte[] encoded = reader.ReadBytes((int)length);
            if (encoded.Length != length) throw new EndOfStreamException();
            for (int i = 0; i < encoded.Length; i++) encoded[i] ^= 0x64;
            byte[] key;
            using (var aes = Aes.Create())
            {
                aes.Mode = CipherMode.ECB;
                aes.Key = Encoding.ASCII.GetBytes("hzHRAmso5kInbaxW");
                using (var decryptor = aes.CreateDecryptor())
                    key = decryptor.TransformFinalBlock(encoded, 0, encoded.Length);
            }
            const string prefix = "neteasecloudmusic";
            if (key.Length <= prefix.Length || Encoding.ASCII.GetString(key, 0, prefix.Length) != prefix)
                throw new InvalidDataException("NCM 音频密钥无效。");
            byte[] box = new byte[256], mask = new byte[256];
            for (int i = 0; i < 256; i++) box[i] = (byte)i;
            int j = 0;
            for (int i = 0; i < 256; i++)
            {
                j = (j + box[i] + key[prefix.Length + i % (key.Length - prefix.Length)]) & 255;
                byte swap = box[i]; box[i] = box[j]; box[j] = swap;
            }
            for (int i = 0; i < 256; i++)
            {
                j = (i + 1) & 255;
                mask[i] = box[(box[j] + box[(box[j] + j) & 255]) & 255];
            }
            tags = SongTags.Read(reader);
            Skip(reader, 5);
            uint frame = reader.ReadUInt32(), image = reader.ReadUInt32();
            if (frame != 0 && image > frame) throw new InvalidDataException("NCM 封面区长度异常。");
            hasOuterImage = image != 0;
            uint occupied = frame == 0 ? image : frame;
            long coverStart = reader.BaseStream.Position;
            Skip(reader, occupied);
            cover = null;
            if (image != 0 && image <= MaxCoverBytes)
            {
                reader.BaseStream.Position = coverStart;
                byte[] data = reader.ReadBytes((int)image);
                if (data.Length != image) throw new EndOfStreamException();
                bool jpeg = data.Length >= 3 && data[0] == 0xff && data[1] == 0xd8 && data[2] == 0xff;
                bool png = data.Length >= 8 && BitConverter.ToUInt64(data, 0) == 0x0a1a0a0d474e5089UL;
                if (jpeg || png) cover = data;
                Skip(reader, occupied - image);
            }
            return mask;
        }

        static bool HasFrontCover(string flac, out bool hasAnyPicture)
        {
            hasAnyPicture = false;
            using (var reader = new BinaryReader(File.OpenRead(flac)))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "fLaC")
                    throw new InvalidDataException("FLAC 文件头异常。");
                int header;
                do
                {
                    header = reader.ReadByte();
                    int size = (reader.ReadByte() << 16) | (reader.ReadByte() << 8) | reader.ReadByte();
                    if ((header & 127) == 6 && size >= 4)
                    {
                        hasAnyPicture = true;
                        if (reader.ReadUInt32() == 0x03000000) return true; // Big-endian picture type 3.
                        size -= 4;
                    }
                    Skip(reader, size);
                } while ((header & 128) == 0);
                return false;
            }
        }

        static void Apply(byte[] data, int length, long offset, byte[] mask)
        {
            for (int i = 0; i < length; i++) data[i] ^= mask[(int)((offset + i) & 255)];
        }

        public static string FindFfmpeg()
        {
            string bundled = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "ffmpeg.exe");
            if (File.Exists(bundled) && Environment.Is64BitOperatingSystem) return bundled;
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                string folder = dir.Trim().Trim('"');
                try
                {
                    if (!Path.IsPathRooted(folder)) continue;
                    string path = Path.Combine(folder, "ffmpeg.exe");
                    if (File.Exists(path)) return path;
                }
                catch (ArgumentException) { }
            }
            return null;
        }

        static void Run(string exe, string args, string error, CancellationToken token)
        {
            var info = new ProcessStartInfo(exe, args);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            using (var process = Process.Start(info))
            {
                while (!process.WaitForExit(100))
                {
                    if (!token.IsCancellationRequested) continue;
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    process.WaitForExit();
                    token.ThrowIfCancellationRequested();
                }
                token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0) throw new InvalidDataException(error);
            }
        }

        // File.Move creates the destination atomically on the same volume.
        static string Publish(string temp, string folder, string stem)
        {
            for (int copy = 1; ; copy++)
            {
                string suffix = copy == 1 ? "" : " (" + copy + ")";
                string path = Path.Combine(folder, stem + suffix + ".flac");
                try { File.Move(temp, path); return path; }
                catch (IOException) { if (!File.Exists(path) && !Directory.Exists(path)) throw; }
            }
        }

        static string Q(string file) { return "\"" + file + "\""; }

        public static string Export(string file, string folder, string ffmpeg, CancellationToken token, Action<string> stage, out string coverStatus, bool groupByAlbum = false)
        {
            coverStatus = "";
            string verifier = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "tools", "flac.exe");
            if (!File.Exists(verifier)) throw new FileNotFoundException("缺少 tools 下的 FLAC 校验工具，请解压完整软件包。");
            Directory.CreateDirectory(folder);
            string temp = Path.Combine(folder, ".cloud-" + Guid.NewGuid().ToString("N"));
            string raw = temp + ".audio", ready = temp + ".flac", picture = temp + ".pic";
            try
            {
                token.ThrowIfCancellationRequested();
                string codec;
                byte[] cover;
                bool hasOuterImage;
                SongTags tags;
                using (var reader = new BinaryReader(File.OpenRead(file)))
                {
                    byte[] mask = ReadMap(reader, out cover, out hasOuterImage, out tags);
                    Stream source = reader.BaseStream;
                    long start = source.Position;
                    byte[] head = reader.ReadBytes(12);
                    if (head.Length < 12) throw new InvalidDataException("音频数据不完整。");
                    Apply(head, head.Length, 0, mask);
                    string sig = Encoding.ASCII.GetString(head);
                    if (sig.StartsWith("fLaC", StringComparison.Ordinal)) codec = "flac";
                    else if (head[0] == 255 && (head[1] & 0xf6) == 0xf0) codec = "aac";
                    else if (sig.StartsWith("ID3", StringComparison.Ordinal) || (head[0] == 255 && (head[1] & 0xe0) == 0xe0)) codec = "mp3";
                    else if (sig.StartsWith("RIFF", StringComparison.Ordinal) && sig.EndsWith("WAVE", StringComparison.Ordinal)) codec = "wav";
                    else throw new SourceSkipped("未支持的内嵌音频格式");
                    bool lossy = codec == "mp3" || codec == "aac";
                    if (lossy && ffmpeg == null) throw new SourceSkipped(codec.ToUpperInvariant() + " 有损音源");
                    stage("提取 " + codec.ToUpperInvariant());
                    source.Position = start;
                    byte[] chunk = new byte[128 * 1024];
                    long offset = 0;
                    using (var dest = new FileStream(codec == "flac" ? ready : raw, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        int count;
                        while ((count = source.Read(chunk, 0, chunk.Length)) != 0)
                        {
                            token.ThrowIfCancellationRequested();
                            Apply(chunk, count, offset, mask);
                            dest.Write(chunk, 0, count);
                            offset += count;
                        }
                    }
                }
                if (codec == "wav")
                {
                    stage("无损编码 WAV");
                    Run(verifier, "--silent --verify -o " + Q(ready) + " " + Q(raw), "WAV 编码失败，音源可能损坏或编码不受支持。", token);
                }
                else if (codec != "flac")
                {
                    stage("转码有损音源");
                    Run(ffmpeg, "-nostdin -hide_banner -loglevel error -xerror -f " + codec + " -i " + Q(raw) +
                        " -map 0:a:0 -map 0:v? -c:a flac -c:v copy " + Q(ready), "有损音源转码失败，请检查文件是否完整。", token);
                }
                bool hasAnyPicture;
                bool hasFront = HasFrontCover(ready, out hasAnyPicture);
                string editor = Path.Combine(Path.GetDirectoryName(verifier), "metaflac.exe");
                if (!hasFront && cover != null)
                {
                    stage("写入专辑封面");
                    File.WriteAllBytes(picture, cover);
                    Run(editor, Q("--import-picture-from=3||||" + picture) + " " + Q(ready), "封面写入失败，请检查原文件中的图片。", token);
                    if (!HasFrontCover(ready, out hasAnyPicture)) throw new InvalidDataException("导出文件缺少写入的正面封面。");
                }
                coverStatus = hasAnyPicture ? "已保留封面" : hasOuterImage ? "封面格式或大小不受支持" : "未找到内嵌封面";
                if (tags.Values.Count > 0)
                {
                    stage("写入歌曲标签");
                    string previous = null;
                    foreach (var field in tags.Values)
                    {
                        token.ThrowIfCancellationRequested();
                        // Value files preserve Unicode, quotes and embedded line breaks.
                        File.WriteAllText(temp + ".tag", field.Value, new UTF8Encoding(false));
                        string remove = previous == field.Key ? "" : "--remove-tag=" + field.Key + " ";
                        Run(editor, "--no-utf8-convert " + remove + Q("--set-tag-from-file=" + field.Key + "=" + temp + ".tag") +
                            " " + Q(ready), "歌曲标签写入失败：" + field.Key, token);
                        previous = field.Key;
                    }
                }
                if (tags.Invalid) coverStatus += " · NCM 歌曲信息无法读取";
                stage("校验 FLAC");
                Run(verifier, "--silent --test " + Q(ready), "FLAC 完整性校验失败，请重新下载歌曲。", token);
                token.ThrowIfCancellationRequested();
                if (groupByAlbum)
                {
                    folder = Path.Combine(folder, AlbumFolder.NameFor(ready));
                    Directory.CreateDirectory(folder);
                }
                return Publish(ready, folder, Path.GetFileNameWithoutExtension(file));
            }
            finally
            {
                File.Delete(raw);
                File.Delete(ready);
                File.Delete(picture);
                File.Delete(temp + ".tag");
            }
        }
    }
}
