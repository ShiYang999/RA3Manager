using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

// Loads the RA3 Adjutant native plugin at game startup. The native DLLs are
// embedded resources of the variant-specific loader assembly; the matching
// one is selected from the game executable's PE TimeDateStamp.
public static class AdjutantHost
{
    const string SteamResource = "RA3Adjutant_Steam.dll";
    const string RetailResource = "RA3Adjutant_Retail.dll";
    const uint SteamStamp = 0x50185C01u;
    const uint RetailStamp = 0x4A53BB67u;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibraryW(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFileMappingW(IntPtr hFile, IntPtr attributes, uint protection,
        uint maximumHigh, uint maximumLow, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr MapViewOfFile(IntPtr mapping, uint access, uint offsetHigh,
        uint offsetLow, UIntPtr bytes);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    static IntPtr runtimeMapping, runtimeView;
    static bool runtimePublished;

    public static void Load(string dir)
    {
        try
        {
            string game = Process.GetCurrentProcess().MainModule.FileName;
            if (!Path.GetFileName(game).Equals("ra3_1.12.game", StringComparison.OrdinalIgnoreCase))
                return;
            uint stamp = ReadStamp(game);
            string resource, fileName;
            if (stamp == SteamStamp)
            {
                resource = SteamResource;
                fileName = "adjutant.dll";
            }
            else if (stamp == RetailStamp)
            {
                resource = RetailResource;
                fileName = "adjutant_retail.dll";
            }
            else
            {
                AutoZoom.Log(dir, "Adjutant disabled: unknown game build 0x" + stamp.ToString("X8"));
                return;
            }
            using (Stream input = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                // The ordinary CnCFpsUnlocker.dll is also used when the
                // adjutant is switched off; it has no native resources.
                if (input == null) return;
                byte[] payload = ReadAll(input);
                PublishLogDirectory(dir);
                string path = Extract(payload, fileName);
                if (LoadLibraryW(path) == IntPtr.Zero)
                    throw new IOException("LoadLibrary " + fileName + " failed, error " +
                                          Marshal.GetLastWin32Error());
                AutoZoom.Log(dir, "Adjutant loaded: " + fileName + " (" + payload.Length + " bytes)");
            }
        }
        catch (Exception error)
        {
            AutoZoom.Log(dir, "Adjutant disabled: " + error.Message);
        }
    }

    public static uint ReadStamp(string game)
    {
        using (FileStream stream = new FileStream(game, FileMode.Open, FileAccess.Read,
                                                  FileShare.ReadWrite | FileShare.Delete))
        using (BinaryReader reader = new BinaryReader(stream))
        {
            stream.Position = 0x3c;
            int pe = reader.ReadInt32();
            if (pe < 0x40 || pe > 0x4000) return 0;
            stream.Position = pe;
            if (reader.ReadUInt32() != 0x4550u) return 0;
            stream.Position = pe + 8;
            return reader.ReadUInt32();
        }
    }

    static byte[] ReadAll(Stream input)
    {
        using (MemoryStream output = new MemoryStream())
        {
            byte[] buffer = new byte[81920];
            int count;
            while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                output.Write(buffer, 0, count);
            return output.ToArray();
        }
    }

    static ulong Fnv(byte[] data)
    {
        // Match the single-file launcher's PayloadHash so both extract the
        // same payload to the same temporary directory.
        ulong hash = 1469598103934665603UL;
        for (int i = 0; i < data.Length; i++)
        {
            hash ^= data[i];
            hash *= 1099511628211UL;
        }
        return hash;
    }

    static string Extract(byte[] payload, string fileName)
    {
        string directory = Path.Combine(Path.GetTempPath(), "RA3Adjutant",
            "RA3Adjutant-" + Fnv(payload).ToString("X16"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, fileName);
        if (File.Exists(path))
        {
            byte[] existing = File.ReadAllBytes(path);
            if (existing.Length == payload.Length && Equal(existing, payload)) return path;
        }
        File.WriteAllBytes(path, payload);
        return path;
    }

    static bool Equal(byte[] left, byte[] right)
    {
        if (left.Length != right.Length) return false;
        for (int i = 0; i < left.Length; i++) if (left[i] != right[i]) return false;
        return true;
    }

    // The launcher normally publishes its own directory for adjutant.log. When
    // the plugin was loaded automatically there is no launcher yet, so publish
    // the game's Data directory before LoadLibrary runs the plugin's DllMain.
    static void PublishLogDirectory(string dir)
    {
        if (runtimePublished || String.IsNullOrEmpty(dir)) return;
        runtimePublished = true;
        string directory = dir.TrimEnd('\\', '/') + "\\";
        if (directory.Length >= 260) return;
        const uint PageReadWrite = 0x04;
        const uint FileMapAllAccess = 0xF001F;
        const int Size = 12 + 260 * 2;
        runtimeMapping = CreateFileMappingW(new IntPtr(-1), IntPtr.Zero, PageReadWrite,
                                           0, (uint)Size, "Local\\RA3AdjutantRuntime");
        if (runtimeMapping == IntPtr.Zero) return;
        if (Marshal.GetLastWin32Error() == 183)
        {
            CloseHandle(runtimeMapping);
            runtimeMapping = IntPtr.Zero;
            return;
        }
        runtimeView = MapViewOfFile(runtimeMapping, FileMapAllAccess, 0, 0, new UIntPtr((uint)Size));
        if (runtimeView == IntPtr.Zero)
        {
            CloseHandle(runtimeMapping);
            runtimeMapping = IntPtr.Zero;
            return;
        }
        Marshal.WriteInt32(runtimeView, 0, unchecked((int)0x52413352));
        Marshal.WriteInt32(runtimeView, 4, 1);
        Marshal.WriteInt32(runtimeView, 8, directory.Length);
        char[] chars = new char[260];
        directory.CopyTo(0, chars, 0, directory.Length);
        Marshal.Copy(chars, 0, new IntPtr(runtimeView.ToInt64() + 12), 260);
    }
}
