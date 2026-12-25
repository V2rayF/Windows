// Compiled into the beta desktop and loaded by the packaging script.
// Only called after verification of the full dba8f9b core archive.
using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace V2rayF.Release
{
    public static class RuleOverlay
    {
        private const string Prefix = "v2rayN-windows-64/bin/";

        public static Stream Open(ZipArchiveEntry entry, Func<string, Stream> resource)
        {
            if (entry.FullName == Prefix + "srss/geosite-category-ads-all.srs")
            {
                return new MemoryStream(Checked(resource("ads.srs"),
                    "BA6BDCCEA271548BB55B9DCCD234A4C6CAF370F53328B7D044CB4340B0D8FED3"), false);
            }
            if (entry.FullName != Prefix + "geosite.dat")
                return entry.Open();

            // Byte bounds are for the complete length-delimited CATEGORY-ADS-ALL
            // message in this exact input only. Rebuild-Rules.py verifies every group.
            byte[] original = Checked(entry.Open(),
                "31D02D843E26C8D2CD99DDD914211B1C78BF70EBFAC88FF77D27134AC8685602");
            byte[] group = Checked(resource("ads.group"),
                "14F4496F92492F4F6069E7827692B8D7909430F928E88C648CB3F759E20BA0F8");
            const int start = 253993;
            const int end = 5900427;
            var bytes = new byte[original.Length - (end - start) + group.Length];
            Array.Copy(original, 0, bytes, 0, start);
            Array.Copy(group, 0, bytes, start, group.Length);
            Array.Copy(original, end, bytes, start + group.Length, original.Length - end);
            Verify(bytes, "62805BE1245685464940CE8D121E2CD958DE8FF1DE8B6A06F4810D26EBD485D9");
            return new MemoryStream(bytes, false);
        }

        private static byte[] Checked(Stream source, string digest)
        {
            using (source)
            using (var buffer = new MemoryStream())
            {
                source.CopyTo(buffer);
                byte[] bytes = buffer.ToArray();
                Verify(bytes, digest);
                return bytes;
            }
        }

        private static void Verify(byte[] bytes, string digest)
        {
            if (Convert.ToHexString(SHA256.HashData(bytes)) != digest)
                throw new InvalidDataException("Unexpected rule data. Check the release inputs.");
        }
    }
}
