using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace CloudAudio
{
    internal sealed class SongTags
    {
        public readonly List<KeyValuePair<string, string>> Values = new List<KeyValuePair<string, string>>();
        public bool Invalid;

        void Add(string name, XmlNode node)
        {
            if (node == null || node.Attributes["type"] == null || node.Attributes["type"].Value != "string") return;
            string value = node.InnerText;
            if (!String.IsNullOrWhiteSpace(value)) Values.Add(new KeyValuePair<string, string>(name, value));
        }

        public static SongTags Read(BinaryReader reader)
        {
            var tags = new SongTags();
            uint size = reader.ReadUInt32();
            if (size == 0) return tags;
            Stream source = reader.BaseStream;
            if (size > source.Length - source.Position) throw new EndOfStreamException();
            if (size > 4 * 1024 * 1024)
            {
                source.Position += size;
                tags.Invalid = true;
                return tags;
            }
            byte[] block = reader.ReadBytes((int)size);
            if (block.Length != size) throw new EndOfStreamException();
            for (int i = 0; i < block.Length; i++) block[i] ^= 0x63;
            const string prefix = "163 key(Don't modify):";
            string envelope = Encoding.ASCII.GetString(block);
            tags.Invalid = true;
            if (!envelope.StartsWith(prefix, StringComparison.Ordinal)) return tags;
            try
            {
                byte[] cipher = Convert.FromBase64String(envelope.Substring(prefix.Length));
                byte[] plain;
                using (var aes = Aes.Create())
                {
                    aes.Mode = CipherMode.ECB;
                    aes.Key = Encoding.ASCII.GetBytes("#14ljk_!\\]&0U<'(");
                    using (var dec = aes.CreateDecryptor())
                        plain = dec.TransformFinalBlock(cipher, 0, cipher.Length);
                }
                int colon = Array.IndexOf(plain, (byte)':');
                if (colon < 0) return tags;
                string kind = Encoding.ASCII.GetString(plain, 0, colon);
                if (kind != "music" && kind != "dj") return tags;
                var doc = new XmlDocument { XmlResolver = null };
                using (var stream = new MemoryStream(plain, colon + 1, plain.Length - colon - 1))
                using (var json = JsonReaderWriterFactory.CreateJsonReader(stream, new XmlDictionaryReaderQuotas {
                    MaxDepth = 64, MaxStringContentLength = plain.Length, MaxArrayLength = plain.Length }))
                    doc.Load(json);
                XmlNode song = doc.DocumentElement;
                if (kind == "dj") song = song.SelectSingleNode("mainMusic") ?? song;
                tags.Add("TITLE", song.SelectSingleNode("musicName"));
                tags.Add("ALBUM", song.SelectSingleNode("album"));
                foreach (XmlNode artist in song.SelectNodes("artist/item"))
                    tags.Add("ARTIST", artist.SelectSingleNode("item[1]") ?? artist.SelectSingleNode("name") ?? artist);
                tags.Add("ARTIST", song.SelectSingleNode("artist"));
                tags.Invalid = false;
            }
            catch (FormatException) { }
            catch (CryptographicException) { }
            catch (XmlException) { }
            return tags;
        }
    }
}
