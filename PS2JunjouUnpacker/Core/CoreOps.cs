using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PS2JunjouUnpacker.Core
{
    public static class Signatures
    {
        public static readonly Dictionary<byte[], string> SignatureExts = new(new ByteArrayComparer())
        {
            { Encoding.ASCII.GetBytes("YKLZ"), ".yklz" },
            { Encoding.ASCII.GetBytes("PSS"),  ".pss"  },
            { Encoding.ASCII.GetBytes("ADX"),  ".adx"  },
            { Encoding.ASCII.GetBytes("AFS"),  ".afs"  },
        };

        public static readonly Dictionary<string, bool> DefaultSigEnabled = new()
        {
            { "YKLZ", false },
            { "PSS",  true  },
            { "ADX",  true  },
            { "AFS",  true  },
        };
    }

    public sealed class ByteArrayComparer : IEqualityComparer<byte[]>
    {
        public bool Equals(byte[]? x, byte[]? y)
        {
            if (ReferenceEquals(x, y)) return true;
            if (x is null || y is null) return false;
            if (x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++)
                if (x[i] != y[i]) return false;
            return true;
        }

        public int GetHashCode(byte[] obj)
        {
            unchecked
            {
                int h = 17;
                for (int i = 0; i < obj.Length; i++)
                    h = h * 31 + obj[i];
                return h;
            }
        }
    }

    public record Hit(int Offset, byte[] Signature)
    {
        public string SigText
        {
            get
            {
                try { return Encoding.ASCII.GetString(Signature); }
                catch { return BitConverter.ToString(Signature); }
            }
        }
    }

    public record YklzEntry(
        int Index,
        int Offset,
        int? NextOffset,
        int Method,
        int ParamByte,
        int Shift,
        uint OutSize
    )
    {
        public int? ChunkLen => NextOffset is null ? null : NextOffset.Value - Offset;
    }

    public static class CoreOps
    {
        public static void SafeWrite(string path, byte[] data)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllBytes(path, data);
        }

        public static List<Hit> FindSignatureHitsProgress(
            byte[] data,
            List<byte[]> signatures,
            Action<int, int>? progressCb = null
        )
        {
            var hits = new List<Hit>();
            int total = signatures.Count;

            for (int i = 0; i < signatures.Count; i++)
            {
                var sig = signatures[i];
                foreach (var off in FindAllOccurrences(data, sig))
                    hits.Add(new Hit(off, sig));

                progressCb?.Invoke(i + 1, total);
            }

            hits.Sort((a, b) => a.Offset.CompareTo(b.Offset));

            var uniq = new List<Hit>();
            var seen = new HashSet<string>();
            foreach (var h in hits)
            {
                var key = $"{h.Offset}:{Encoding.ASCII.GetString(h.Signature)}";
                if (seen.Add(key))
                    uniq.Add(h);
            }
            return uniq;
        }

        private static IEnumerable<int> FindAllOccurrences(byte[] data, byte[] pattern)
        {
            if (pattern.Length == 0 || data.Length < pattern.Length)
                yield break;

            int start = 0;
            while (start <= data.Length - pattern.Length)
            {
                int idx = IndexOf(data, pattern, start);
                if (idx < 0) yield break;
                yield return idx;
                start = idx + 1;
            }
        }

        private static int IndexOf(byte[] data, byte[] pattern, int start)
        {
            for (int i = start; i <= data.Length - pattern.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < pattern.Length; j++)
                {
                    if (data[i + j] != pattern[j]) { ok = false; break; }
                }
                if (ok) return i;
            }
            return -1;
        }

        public static (int segmentsExtracted, int extraOutputsWritten) CarveByHits(
            byte[] data,
            List<Hit> hits,
            string outDir,
            string baseName,
            Dictionary<byte[], string> extMap,
            bool decompYklz,
            Action<string> logCb,
            Action<int, int>? progressCb = null
        )
        {
            if (hits.Count == 0) return (0, 0);

            var offsets = hits.Select(h => h.Offset).Distinct().OrderBy(x => x).ToList();
            offsets.Add(data.Length);

            var sigAt = new Dictionary<int, byte[]>();
            foreach (var h in hits)
            {
                if (!sigAt.ContainsKey(h.Offset))
                    sigAt[h.Offset] = h.Signature;
            }

            int extracted = 0;
            int extras = 0;
            int totalSegments = Math.Max(0, offsets.Count - 1);

            for (int i = 0; i < totalSegments; i++)
            {
                int start = offsets[i];
                int end = offsets[i + 1];
                if (end <= start)
                {
                    progressCb?.Invoke(i + 1, totalSegments);
                    continue;
                }

                byte[] sig = sigAt.TryGetValue(start, out var s) ? s : Encoding.ASCII.GetBytes("DATA");
                string ext = FindExt(extMap, sig) ?? ".bin";
                byte[] seg = data[start..end];

                string sigTxt = Encoding.ASCII.GetString(sig);
                if (sigTxt == "DATA") sigTxt = "DATA";

                string fname = $"{baseName}_seg_{i:0000}_{sigTxt}{ext}";
                SafeWrite(Path.Combine(outDir, fname), seg);
                extracted++;
                logCb($"Extracted: {fname} (0x{start:X} - 0x{end:X}, {seg.Length} bytes)");

                if (decompYklz && StartsWith(seg, Encoding.ASCII.GetBytes("YKLZ")))
                {
                    try
                    {
                        var dec = LzssDecompress(seg);
                        string dname = $"{fname}.lzss.dec";
                        SafeWrite(Path.Combine(outDir, dname), dec);
                        extras++;
                        logCb($"  + LZSS(YKLZ) OK -> {dname} ({dec.Length} bytes)");
                    }
                    catch (Exception ex)
                    {
                        logCb($"  ! LZSS(YKLZ) failed on {fname}: {ex.Message}");
                    }
                }

                progressCb?.Invoke(i + 1, totalSegments);
            }

            return (extracted, extras);
        }

        private static bool StartsWith(byte[] data, byte[] prefix)
        {
            if (data.Length < prefix.Length) return false;
            for (int i = 0; i < prefix.Length; i++)
                if (data[i] != prefix[i]) return false;
            return true;
        }

        private static string? FindExt(Dictionary<byte[], string> map, byte[] sig)
        {
            foreach (var kv in map)
            {
                if (kv.Key.SequenceEqual(sig))
                    return kv.Value;
            }
            return null;
        }

        public static byte[] LzssDecompress(byte[] data)
        {
            if (data.Length < 16)
                throw new ArgumentException("File too small (smaller than the 16-byte header).");

            int paramByte = data[7];
            int shift = paramByte - 8;
            if (shift < 0) shift = 4;

            int mask = (1 << shift) - 1;

            uint decompressedSize = BitConverter.ToUInt32(data, 8);

            int srcPos = 16;
            var output = new List<byte>((int)Math.Min(decompressedSize, 1024 * 1024));

            while (output.Count < decompressedSize && srcPos < data.Length)
            {
                byte flags = data[srcPos];
                srcPos += 1;

                for (int bit = 0; bit < 8; bit++)
                {
                    if (output.Count >= decompressedSize || srcPos >= data.Length)
                        break;

                    bool isReference = (flags & 0x80) != 0;
                    flags = (byte)((flags << 1) & 0xFF);

                    if (!isReference)
                    {
                        output.Add(data[srcPos]);
                        srcPos += 1;
                    }
                    else
                    {
                        if (srcPos + 1 >= data.Length)
                            break;

                        byte b1 = data[srcPos];
                        byte b2 = data[srcPos + 1];
                        srcPos += 2;

                        int length = (b1 >> shift) + 3;
                        int offset = ((b1 & mask) << 8) | b2;
                        offset += 1;

                        int startIndex = output.Count - offset;

                        for (int i = 0; i < length; i++)
                        {
                            int idx = startIndex + i;
                            if (idx < 0)
                                output.Add(0);
                            else
                                output.Add(output[idx]);
                        }
                    }
                }
            }

            return output.ToArray();
        }

        public static List<YklzEntry> ScanYklz(byte[] blob)
        {
            var offsets = new List<int>();
            int pos = 0;
            var sig = Encoding.ASCII.GetBytes("YKLZ");

            while (true)
            {
                int idx = IndexOf(blob, sig, pos);
                if (idx < 0) break;
                if (idx + 0x10 <= blob.Length)
                    offsets.Add(idx);
                pos = idx + 4;
            }

            offsets.Sort();

            var entries = new List<YklzEntry>();
            for (int i = 0; i < offsets.Count; i++)
            {
                int off = offsets[i];
                int? nextOff = i + 1 < offsets.Count ? offsets[i + 1] : null;

                int method = (off + 0x06 < blob.Length) ? blob[off + 0x06] : 0;
                int paramByte = (off + 0x07 < blob.Length) ? blob[off + 0x07] : 0;
                int shift = paramByte - 8;

                uint outSize = 0;
                if (off + 0x0C <= blob.Length)
                    outSize = BitConverter.ToUInt32(blob, off + 0x08);

                entries.Add(new YklzEntry(
                    Index: i,
                    Offset: off,
                    NextOffset: nextOff,
                    Method: method,
                    ParamByte: paramByte,
                    Shift: shift,
                    OutSize: outSize
                ));
            }

            return entries;
        }
    }
}
