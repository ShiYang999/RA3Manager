// Local edition 2026-12-28: standalone camera + repair; no timing core.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

[assembly: AssemblyTitle("RA3 single-player camera and auto-repair extensions")]
[assembly: AssemblyVersion("1.3.1.0")]

namespace SAGEUnlocked
{
    // The original d3d9.dll calls this exact CLR entry point.
    public static class DllEntry
    {
        public static int Run(string dir)
        {
            try { AdjutantHost.Load(dir); }
            catch (Exception error) { AutoZoom.Log(dir, "Adjutant disabled: " + error.Message); }
            try { AutoZoom.Install(dir); }
            catch (Exception error) { AutoZoom.Log(dir, "Camera disabled: " + error.Message); }
            try { AutoRepair.Install(dir); }
            catch (Exception error) { AutoZoom.Log(dir, "AutoRepair disabled: " + error.Message); }
            return 1;
        }
    }
}

public static class AutoZoom
{
    public const string ResetPattern = "8B 07 8B 50 04 8B CF F3 0F 11 46 40 FF D2 D9 5E 44 5F 88 9E 18 04 00 00 88 9E 40 04 00 00";
    public const string NetworkPattern = "8B 35 ?? ?? ?? ?? 3B F5 0F 84 ?? ?? ?? ?? 80 3D ?? ?? ?? ?? 00 0F 85 ?? ?? ?? ?? 80 3D ?? ?? ?? ?? 00 0F 85";
    static readonly byte[] OriginalCall = { 0xFF, 0xD2, 0xD9, 0x5E, 0x44 };
    static IntPtr allocation;

    public static void Log(string dir, string message)
    {
        try { File.AppendAllText(Path.Combine(dir, "SAGEAutoZoom.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine); }
        catch { }
    }

    static string ReadIni(string path, string key)
    {
        foreach (string line in File.ReadAllLines(path))
        {
            string text = line.Trim();
            if (text.Length == 0 || text[0] == ';' || text[0] == '#') continue;
            int equals = text.IndexOf('=');
            if (equals > 0 && text.Substring(0, equals).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return text.Substring(equals + 1).Split(new char[]{';', '#'})[0].Trim();
        }
        return "";
    }

    // Mapping uses the file's PE section headers, not assumptions about file offsets.
    public static byte[] MapImage(byte[] file)
    {
        int pe = BitConverter.ToInt32(file, 0x3C), optional = pe + 24;
        if (BitConverter.ToUInt16(file, 0) != 0x5A4D || BitConverter.ToUInt32(file, pe) != 0x4550 ||
            BitConverter.ToUInt16(file, optional) != 0x10B)
            throw new InvalidDataException("Only a 32-bit PE game is supported");
        byte[] image = new byte[BitConverter.ToInt32(file, optional + 56)];
        Buffer.BlockCopy(file, 0, image, 0, BitConverter.ToInt32(file, optional + 60));
        int section = optional + BitConverter.ToUInt16(file, pe + 20);
        for (int i = 0; i < BitConverter.ToUInt16(file, pe + 6); i++, section += 40)
        {
            int size = BitConverter.ToInt32(file, section + 16), raw = BitConverter.ToInt32(file, section + 20);
            if (size > 0) Buffer.BlockCopy(file, raw, image, BitConverter.ToInt32(file, section + 12), size);
        }
        return image;
    }

    public static int FindUnique(byte[] image, string pattern)
    {
        // Parse once per signature, not once per candidate byte in a 10+ MB image.
        string[] parts = pattern.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        int[] expected = new int[parts.Length];
        int anchor = -1;
        for (int j = 0; j < parts.Length; j++)
        {
            expected[j] = parts[j] == "??" ? -1 : byte.Parse(parts[j], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            if (anchor < 0 && expected[j] >= 0) anchor = j;
        }
        if (anchor < 0) throw new InvalidDataException("Empty or wildcard-only signature");
        int result = -1;
        int last = image.Length - expected.Length;
        for (int i = 0; i <= last; i++)
        {
            i = Array.IndexOf(image, (byte)expected[anchor], i + anchor, last - i + 1) - anchor;
            if (i < 0) break;
            bool match = true;
            for (int j = anchor + 1; j < expected.Length; j++)
                if (expected[j] >= 0 && image[i + j] != expected[j]) { match = false; break; }
            if (!match) continue;
            if (result >= 0) throw new InvalidDataException("Game signature was ambiguous");
            result = i;
        }
        if (result < 0) throw new InvalidDataException("Game signature was not found");
        return result;
    }

    static void D(List<byte> code, uint value) { code.AddRange(BitConverter.GetBytes(value)); }

    public static byte[] MakeStub(uint network, uint data)
    {
        // Observe the native default, then defer changing the camera until game logic has started.
        var code = new List<byte>(new byte[] { 0xFF, 0xD2 });
        code.Add(0x9C);                                      // pushfd
        code.AddRange(new byte[] { 0x83, 0x3D }); D(code, network); code.Add(0);
        code.AddRange(new byte[] { 0x75, 0x34 });             // jne unchanged (52 bytes)
        code.AddRange(new byte[] { 0x89, 0x35 }); D(code, data + 8); // camera=this/esi
        code.AddRange(new byte[] { 0xD9, 0x15 }); D(code, data + 12); // fst [native height]
        code.AddRange(new byte[] { 0xD9, 0xC0 });             // fld st0; keep native value for caller
        code.AddRange(new byte[] { 0xD8, 0x0D }); D(code, data + 4);
        code.AddRange(new byte[] { 0xD9, 0x1D }); D(code, data + 16); // fstp [target height]
        code.AddRange(new byte[] { 0xC7, 0x05 }); D(code,data+0x50); D(code,1); // pending
        code.AddRange(new byte[] { 0xC7, 0x05 }); D(code,data+0x70); D(code,0); // attempts
        code.AddRange(new byte[] { 0xFF, 0x05 }); D(code,data); // publish last
        code.AddRange(new byte[] { 0x9D, 0xD9, 0x5E, 0x44, 0xC3 }); // popfd; original fstp [esi+44]; ret
        return code.ToArray();
    }

    public static void Install(string dir)
    {
        string ini = Path.Combine(dir, "RA3Local.ini");
        bool startup = ReadIni(ini, "autozoom") == "1";
        float factor;
        if (!float.TryParse(ReadIni(ini,"zoom"),NumberStyles.Float,CultureInfo.InvariantCulture,out factor) || !(factor>1 && factor<=1.5f)) { Log(dir,"Additional zoom off"); return; }
        ProcessModule module = Process.GetCurrentProcess().MainModule;
        string name = Path.GetFileName(module.FileName);
        if (!name.Equals("ra3_1.12.game", StringComparison.OrdinalIgnoreCase) && !name.Equals("ra3_1.13.game", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Only Red Alert 3 1.12/1.13 is supported");
        byte[] file = File.ReadAllBytes(module.FileName);
        uint imageBase = BitConverter.ToUInt32(file, BitConverter.ToInt32(file, 0x3C) + 52);
        if (IntPtr.Size != 4 || module.BaseAddress.ToInt64() != imageBase)
            throw new InvalidDataException("Unexpected process architecture or relocation");
        byte[] image = MapImage(file);
        uint networkGlobal = BitConverter.ToUInt32(image, FindUnique(image, NetworkPattern) + 2);
        InstallMaximum(image, imageBase, networkGlobal, factor);
        Log(dir,"Local maximum zoom installed: "+factor.ToString(CultureInfo.InvariantCulture));
        if (!startup) return;
        uint site = imageBase + (uint)FindUnique(image, ResetPattern) + 12;
        uint network = networkGlobal;
        byte[] live = new byte[OriginalCall.Length];
        Marshal.Copy((IntPtr)site, live, 0, live.Length);
        for (int i = 0; i < live.Length; i++) if (live[i] != OriginalCall[i])
            throw new InvalidDataException("Another mod already changed the default-camera call; left unchanged");
        allocation = VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 0x04);
        if (allocation == IntPtr.Zero) throw new InvalidOperationException("VirtualAlloc failed");
        uint stub = (uint)allocation.ToInt64(), data = stub + 0x200;
        byte[] code = MakeStub(network, data);
        Marshal.Copy(code, 0, allocation, code.Length);
        Marshal.Copy(BitConverter.GetBytes(factor), 0, (IntPtr)(data + 4), 4);
        uint old;
        if (!VirtualProtect(allocation, (UIntPtr)0x200, 0x40, out old)) throw new InvalidOperationException("Stub protection failed");
        byte[] patch = new byte[5]; patch[0] = 0xE8;
        Buffer.BlockCopy(BitConverter.GetBytes(unchecked(stub - site - 5)), 0, patch, 1, 4);
        if (!VirtualProtect((IntPtr)site, (UIntPtr)5, 0x40, out old)) throw new InvalidOperationException("Camera protection failed");
        Marshal.Copy(patch, 0, (IntPtr)site, 5);
        uint ignored; VirtualProtect((IntPtr)site, (UIntPtr)5, old, out ignored);
        StartupZoom.Install(dir,image,imageBase,stub,data,network);
        if (ReadIni(ini, "autozoomtrace") == "1") TraceHooks.Install(dir, image, imageBase, stub, data);
        FlushInstructionCache(GetCurrentProcess(), IntPtr.Zero, UIntPtr.Zero);
        Log(dir, "AutoZoom 1.1 installed, zoom=" + factor.ToString(CultureInfo.InvariantCulture) +
            ", site=0x" + site.ToString("X") + ", data=0x" + data.ToString("X") + ", original plugin preserved");
        var thread = new Thread(delegate() { Observe(dir, data); });
        thread.IsBackground = true;
        thread.Start();
    }

    static float ReadFloat(uint address)
    {
        byte[] value = new byte[4]; Marshal.Copy((IntPtr)address, value, 0, 4);
        return BitConverter.ToSingle(value, 0);
    }

    static void Observe(string dir, uint data)
    {
        try
        {
            int seen = 0;
            int applied = 0;
            while (true)
            {
                Thread.Sleep(500);
                TraceHooks.Report(dir, data);
                int appliedNow=Marshal.ReadInt32((IntPtr)(data+0x60));
                if(appliedNow!=applied) {
                    applied=appliedNow;
                    Log(dir,"startup camera applied, count="+applied+", logicFrame="+Marshal.ReadInt32((IntPtr)(data+0x5C))+
                        ", actual="+ReadFloat(data+0x68).ToString(CultureInfo.InvariantCulture));
                }
                int hits = Marshal.ReadInt32((IntPtr)data);
                if (hits == seen) continue;
                seen = hits;
                Log(dir, "camera reset observed, pending startup, resets=" + hits +
                    ", camera=0x" + Marshal.ReadInt32((IntPtr)(data + 8)).ToString("X") +
                    ", native=" + ReadFloat(data + 12).ToString(CultureInfo.InvariantCulture) +
                    ", target=" + ReadFloat(data + 16).ToString(CultureInfo.InvariantCulture));
            }
        }
        catch { }
    }

    [DllImport("kernel32.dll", SetLastError=true)] static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint allocationType, uint protect);
    [DllImport("kernel32.dll", SetLastError=true)] static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint oldProtect);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
    const string ZoomMaxPattern = "8B 96 FC 26 00 00 8B 42 04 57 8D BE FC 26 00 00 8B CF FF D0 8B 17 8B 02 51 8B CF D9 1C 24 FF D0";
    class Asm
    {
        public readonly List<byte> B = new List<byte>();
        readonly uint org;
        readonly Dictionary<string, int> labels = new Dictionary<string, int>();
        readonly List<Tuple<int, string>> fixes = new List<Tuple<int, string>>();
        public Asm(uint org) { this.org = org; }
        public void E(params byte[] b) { B.AddRange(b); }
        public void D(uint v) { B.AddRange(BitConverter.GetBytes(v)); }
        public void L(string name) { labels[name] = B.Count; }
        // pass the short opcode, always emits rel32
        public void J(byte op, string name)
        {
            if (op == 0xEB) B.Add(0xE9); else { B.Add(0x0F); B.Add((byte)(0x80 + (op - 0x70))); }
            fixes.Add(Tuple.Create(B.Count, name)); D(0);
        }
        public void Rel(byte op, uint target) { B.Add(op); D(target - (org + (uint)B.Count + 4)); }
        public byte[] Done(int max)
        {
            foreach (var f in fixes)
            {
                int rel = labels[f.Item2] - (f.Item1 + 4);
                byte[] r = BitConverter.GetBytes(rel);
                for (int i = 0; i < 4; i++) B[f.Item1 + i] = r[i];
            }
            if (B.Count > max) throw new Exception("stub too big");
            return B.ToArray();
        }
    }


    // Only the local camera multiplier from TheeHorse's Unlocker.cs.
    public static byte[] MaximumCode(uint stubVa,uint netObject,uint factorVa)
    {
        var s = new Asm(stubVa);
        s.E(0x8D, 0xBE, 0xFC, 0x26, 0, 0, 0x8B, 0xCF, 0xFF, 0xD0);   // original code, st0 = max zoom
        s.E(0x83, 0x3D); s.D(netObject); s.E(0x00); s.J(0x75, "online");
        s.E(0xD8, 0x0D); s.D(factorVa);                              // fmul [factor]
        s.L("online");
        s.E(0xC3);

        return s.Done(0x40);
    }
    static void InstallMaximum(byte[] image,uint imageBase,uint network,float factor)
    {
        int pos = FindUnique(image,ZoomMaxPattern);
        IntPtr start = new IntPtr(unchecked((int)(imageBase + (uint)pos)));
        for (int i=0; i<32; ++i)
            if (Marshal.ReadByte(start,i)!=image[pos+i]) throw new InvalidDataException("Camera already modified; left unchanged");
        IntPtr buffer=VirtualAlloc(IntPtr.Zero,(UIntPtr)4096,0x3000,0x04);
        if (buffer==IntPtr.Zero) throw new IOException("Camera allocation failed");
        uint addr=unchecked((uint)buffer.ToInt32()), site=imageBase+(uint)pos+10;
        byte[] code=MaximumCode(addr,network,addr+64);
        Marshal.Copy(code,0,buffer,code.Length);
        Marshal.Copy(BitConverter.GetBytes(factor),0,IntPtr.Add(buffer,64),4);
        uint old;
        if(!VirtualProtect(buffer,(UIntPtr)4096,0x20,out old)) throw new IOException("Camera protection failed");
        FlushInstructionCache(GetCurrentProcess(),buffer,(UIntPtr)code.Length);
        byte[] patch={0xE8,0,0,0,0,0x90,0x90,0x90,0x90,0x90};
        Buffer.BlockCopy(BitConverter.GetBytes(unchecked(addr-site-5)),0,patch,1,4);
        IntPtr target=IntPtr.Add(start,10);
        if(!VirtualProtect(target,(UIntPtr)10,0x40,out old)) throw new IOException("Camera not writable");
        try { Marshal.Copy(patch,0,target,10); FlushInstructionCache(GetCurrentProcess(),target,(UIntPtr)10); }
        finally { uint unused; VirtualProtect(target,(UIntPtr)10,old,out unused); }
    }
}
