// This tool runs locally under .NET Framework. It never starts Renga or registers a COM server.
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Forms;
using ITypeLib = System.Runtime.InteropServices.ComTypes.ITypeLib;

internal sealed class Prepare : ITypeLibImporterNotifySink
{
    private const string Utility = "Renga.NET.PluginUtility.dll";
    private const string Tlb = "RengaCOMAPI.tlb";
    private const string TlbHash = "0D458A600BD1543917F9C6F3618D23C1283972BF634C293BFCA5F8CD39884897";
    private const string UtilityHash = "A9D6B126F468648B5C6FA8351775380086E05F432C44259F550A72FF773F4279";
    private readonly string output = Path.GetFullPath("build");
    private Assembly stdole;
    private bool importError;

    [DllImport("oleaut32.dll", CharSet=CharSet.Unicode, PreserveSig=false)]
    private static extern void LoadTypeLibEx(string path, int regKind, out ITypeLib library);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            var path = args.FirstOrDefault();
            if (String.IsNullOrWhiteSpace(path))
            {
                if (File.Exists("RengaSDK.zip")) path = "RengaSDK.zip";
                else if (Directory.Exists("sdk")) path = "sdk";
                else using (var picker = new OpenFileDialog {
                    Title = "Выберите RengaSDK.zip для API 2.51",
                    Filter = "Renga SDK (*.zip)|*.zip", RestoreDirectory = true })
                {
                    if (picker.ShowDialog() != DialogResult.OK) return 2;
                    path = picker.FileName;
                }
            }
            new Prepare().Run(Path.GetFullPath(path));
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetBaseException().Message);
            return 1;
        }
    }

    private static byte[] ReadFile(string sdk, string member, string hash)
    {
        // Read just the requested files. No archive paths are used as output paths.
        const int limit = 2097152;
        byte[] bytes;
        if (Directory.Exists(sdk))
        {
            string source = Path.Combine(sdk,member);
            if (new FileInfo(source).Length > limit) throw new InvalidDataException(member);
            bytes = File.ReadAllBytes(source);
        }
        else
        {
            using (var zip = ZipFile.OpenRead(sdk))
            {
                var entry = zip.Entries.SingleOrDefault(e =>
                    ("/"+e.FullName.Replace('\\','/')).EndsWith("/"+member,StringComparison.OrdinalIgnoreCase));
                if (entry == null || entry.Length > limit)
                    throw new InvalidDataException("В архиве SDK не найден подходящий файл "+member+".");
                using (var stream = entry.Open())
                using (var reader = new BinaryReader(stream))
                    bytes = reader.ReadBytes(limit + 1);
            }
        }
        using (var sha = SHA256.Create())
        {
            string actual = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
            if (actual != hash)
                throw new InvalidDataException("Версия "+member+" отличается от сборки для Renga API 2.51. См. README.md.");
        }
        return bytes;
    }

    private void Run(string sdk)
    {
        var tlb = ReadFile(sdk, "tlb/"+Tlb, TlbHash);
        var utility = ReadFile(sdk, "Net/"+Utility, UtilityHash);
        Directory.CreateDirectory(output);
        string local = Path.Combine(output,Tlb);
        File.WriteAllBytes(local,tlb);
        ITypeLib library;
        const int RegKindNone = 2;
        LoadTypeLibEx(local,RegKindNone,out library);
        var interop = new TypeLibConverter().ConvertTypeLibToAssembly(library,
            Path.Combine(output,"Interop.Renga.dll"), TypeLibImporterFlags.ImportAsX64,
            this,null,null,"Renga",new Version(1,0,0,0));
        if (importError || stdole == null)
            throw new InvalidOperationException("Ошибка импорта библиотеки типов Renga.");
        interop.Save("Interop.Renga.dll");
        File.WriteAllBytes(Path.Combine(output,Utility),utility);
        Console.WriteLine("Renga API 2.51 / x64");
    }

    public void ReportEvent(ImporterEventKind kind, int code, string message)
    {
        if (kind != ImporterEventKind.ERROR_REFTOINVALIDTYPELIB) return;
        importError = true;
        Console.Error.WriteLine(message);
    }

    public Assembly ResolveRef(object library)
    {
        string name = Marshal.GetTypeLibName((ITypeLib)library);
        if (name != "stdole") throw new InvalidOperationException("Unexpected type library: "+name);
        if (stdole != null) return stdole;
        var interop = new TypeLibConverter().ConvertTypeLibToAssembly(library,
            Path.Combine(output,"Interop.stdole.dll"), TypeLibImporterFlags.ImportAsX64,
            this,null,null,"stdole",null);
        interop.Save("Interop.stdole.dll");
        stdole = interop;
        return stdole;
    }
}
