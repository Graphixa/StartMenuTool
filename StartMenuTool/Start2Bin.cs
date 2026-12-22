using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StartMenuTool;

/// <summary>
/// Read/write the Windows 11 Start pinned-layout file (start2.bin).
/// Reverse-engineered container: 44-byte header + 512 bytes padding + AES-256-CBC JSON.
/// Not a Microsoft API — a feature update can change it.
/// </summary>
static class Start2Bin
{
    // Observed on current Windows 11; copy from a live file when one exists.
    static readonly byte[] FallbackMagic = Convert.FromHexString("E27AE14B01FC4D1B9C00810BDE6E5185");
    static readonly byte[] FallbackConst = Convert.FromHexString("4E5A5F47005BB1498A5C92AF9084F95E");

    const uint SeedXorSym = 0x3B21D91E;
    const uint SeedXorPad = 0x00AF4D97;

    internal readonly record struct Header(byte[] Magic, byte[] Const);

    internal static Header HeaderFrom(string? binPath)
    {
        if (!string.IsNullOrEmpty(binPath) && File.Exists(binPath))
        {
            byte[] buf = File.ReadAllBytes(binPath);
            if (buf.Length >= 44)
                return new Header(buf[..16], buf[16..32]);
        }
        return new Header(FallbackMagic, FallbackConst);
    }

    internal static string DecodeFile(string path) => Decode(File.ReadAllBytes(path));

    internal static string Decode(byte[] buf)
    {
        if (buf.Length < 44)
            throw new InvalidDataException("File is too small to be start2.bin.");

        uint ftLow = BitConverter.ToUInt32(buf, 0x20);
        uint ftHigh = BitConverter.ToUInt32(buf, 0x24);
        uint totalLen = BitConverter.ToUInt32(buf, 0x28);
        int ctLen = (int)totalLen - 0x200;
        if (ctLen < 16 || ctLen % 16 != 0 || buf.Length < 44 + (int)totalLen)
            throw new InvalidDataException("start2.bin header is invalid (payload length).");

        var padMt = new Mt19937(SeedXorPad ^ ftLow);
        int prePad = (int)(padMt.Next() & 0x1FF);
        int ctOff = 0x2C + prePad;
        if (ctOff + ctLen > buf.Length)
            throw new InvalidDataException("start2.bin ciphertext is truncated.");

        var (key, iv) = DeriveKeyIv(ftLow, ftHigh);
        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = key;
        aes.IV = iv;
        using var dec = aes.CreateDecryptor();
        byte[] plain = dec.TransformFinalBlock(buf, ctOff, ctLen);
        return Encoding.UTF8.GetString(plain);
    }

    internal static byte[] Encode(string json, Header header)
    {
        byte[] payload = Encoding.UTF8.GetBytes(NormalizeLayoutJson(json, pretty: false));
        long ft = DateTime.UtcNow.ToFileTimeUtc();
        uint ftLow = (uint)ft;
        uint ftHigh = (uint)(ft >> 32);
        var (key, iv) = DeriveKeyIv(ftLow, ftHigh);

        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = key;
        aes.IV = iv;
        using var enc = aes.CreateEncryptor();
        byte[] ct = enc.TransformFinalBlock(payload, 0, payload.Length);

        var padMt = new Mt19937(SeedXorPad ^ ftLow);
        int prePad = (int)(padMt.Next() & 0x1FF);
        byte[] pad = new byte[512];
        for (int i = 0; i < 512; i++)
            pad[i] = (byte)(padMt.Next() & 0xFF);

        byte[] head = new byte[44];
        header.Magic.CopyTo(head, 0);
        header.Const.CopyTo(head, 16);
        BitConverter.GetBytes(ftLow).CopyTo(head, 0x20);
        BitConverter.GetBytes(ftHigh).CopyTo(head, 0x24);
        BitConverter.GetBytes((uint)(ct.Length + 0x200)).CopyTo(head, 0x28);

        byte[] result = new byte[44 + 512 + ct.Length];
        Buffer.BlockCopy(head, 0, result, 0, 44);
        Buffer.BlockCopy(pad, 0, result, 44, prePad);
        Buffer.BlockCopy(ct, 0, result, 44 + prePad, ct.Length);
        Buffer.BlockCopy(pad, prePad, result, 44 + prePad + ct.Length, 512 - prePad);
        return result;
    }

    internal static string NormalizeLayoutJson(string json, bool pretty)
    {
        JsonNode node = JsonNode.Parse(json)
            ?? throw new InvalidDataException("JSON is empty.");
        if (node is not JsonObject obj)
            throw new InvalidDataException("JSON must be an object.");
        if (IsOfficialPinsJson(obj))
            throw new InvalidDataException(
                "That is Export-StartLayout / ConfigureStartPins JSON, not start2.bin JSON. " +
                "Load current Start or a .bin to see the inner format (ids like W~MSEdge / P~AppId).");
        if (obj["pinnedList"] is not JsonArray)
            throw new InvalidDataException("start2.bin JSON must contain a pinnedList array.");

        return obj.ToJsonString(new JsonSerializerOptions { WriteIndented = pretty });
    }

    static bool IsOfficialPinsJson(JsonObject obj)
    {
        if (obj["applyOnce"] is not null && obj["pinnedList"] is JsonArray)
            return true;
        if (obj["pinnedList"] is not JsonArray arr) return false;
        foreach (JsonNode? n in arr)
        {
            if (n is not JsonObject item) continue;
            if (item["id"] is not null) continue;
            if (item["desktopAppId"] is not null || item["desktopAppLink"] is not null ||
                item["packagedAppId"] is not null || item["packagedAppID"] is not null ||
                item["secondaryTile"] is not null)
                return true;
        }
        return false;
    }

    static (byte[] Key, byte[] Iv) DeriveKeyIv(uint ftLow, uint ftHigh)
    {
        var mt = new Mt19937(ftHigh ^ ftLow ^ SeedXorSym);
        uint keySeed = mt.Next();
        int keyLen = 64 + (int)UniformUint(mt, 64);
        uint ivSeed = mt.Next();
        byte[] key = AlphaNumeric(keySeed, keyLen);
        return (key[..32], AlphaNumeric(ivSeed, 16));
    }

    static uint UniformUint(Mt19937 mt, uint range)
    {
        if (range == 0) return 0;
        if (range == 0xFFFFFFFF) return mt.Next();
        uint bound = range + 1;
        while (true)
        {
            uint v = mt.Next();
            if (!((0xFFFFFFFFu / bound) <= (v / bound) && (0xFFFFFFFFu % bound) != range))
                return v % bound;
        }
    }

    static byte[] AlphaNumeric(uint seed, int length)
    {
        var mt = new Mt19937(seed);
        uint v;
        do { v = mt.Next(); } while (v / 0x3E9 > 0x417873);
        mt.Discard(v % 0x3E9);
        byte[] output = new byte[length];
        for (int i = 0; i < length; i++)
        {
            do { v = mt.Next(); } while (v / 0x60 > 0x2AAAAA9);
            output[i] = (byte)((v % 0x60) + 0x20);
        }
        return output;
    }

    sealed class Mt19937
    {
        readonly uint[] mt = new uint[624];
        int idx = 624;

        public Mt19937(uint seed)
        {
            mt[0] = seed;
            for (uint i = 1; i < 624; i++)
            {
                uint s = mt[i - 1] ^ (mt[i - 1] >> 30);
                mt[i] = unchecked(1812433253u * s + i);
            }
        }

        public uint Next()
        {
            if (idx >= 624) Twist();
            uint y = mt[idx++];
            y ^= y >> 11;
            y ^= (y << 7) & 0x9D2C5680;
            y ^= (y << 15) & 0xEFC60000;
            y ^= y >> 18;
            return y;
        }

        public void Discard(uint n)
        {
            for (uint i = 0; i < n; i++) Next();
        }

        void Twist()
        {
            for (int i = 0; i < 624; i++)
            {
                uint y = (mt[i] & 0x80000000) | (mt[(i + 1) % 624] & 0x7FFFFFFF);
                mt[i] = mt[(i + 397) % 624] ^ (y >> 1) ^ ((y & 1) != 0 ? 0x9908B0DFu : 0);
            }
            idx = 0;
        }
    }
}
