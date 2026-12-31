using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Linq;
using System.Text;

namespace ConnectorGenerator {
    // All protocol material is embedded at build time. Recording never reads
    // another checkout or packaged plugin to obtain instructions.
    internal static class Bundle {
        static readonly Assembly Assembly=typeof(Bundle).Assembly;
        public static string Read(string name) {
            using(var reader=new StreamReader(Assembly.GetManifestResourceStream("kit/"+name),Encoding.UTF8))
                return reader.ReadToEnd();
        }
        public static string[] Export(string folder) {
            var resources=Assembly.GetManifestResourceNames().Where(n=>n.StartsWith("kit/",StringComparison.Ordinal)).ToArray();
            var files=resources.Select(n=>n.Substring(4)).ToArray();
            if(!files.Contains("CONNECTOR_V1.md") || !files.Contains("CONNECTOR_V2.md") ||
               !files.Contains("contracts/v2/README.md") || !files.Contains("verify.py") ||
               files.Count(n=>n.EndsWith(".schema.json"))!=8)throw new InvalidDataException("内嵌规范不完整，请重新构建。");
            foreach(string file in files) {
                var path=Path.Combine(folder,file.Replace('/','\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(var source=Assembly.GetManifestResourceStream("kit/"+file))
                using(var dest=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    source.CopyTo(dest);
            }
            return files;
        }
        public static void Zip(string folder,string[] kit) {
            string path=folder+".zip";
            using(var dest=new FileStream(path+".part",FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var zip=new ZipArchive(dest,ZipArchiveMode.Create,false,Encoding.UTF8)) {
                foreach(string file in kit.Concat(new[]{"report.html","report.md","evidence.json"})) {
                    var entry=zip.CreateEntry(file,CompressionLevel.Optimal);
                    using(var stream=entry.Open())
                    using(var input=File.OpenRead(Path.Combine(folder,file)))input.CopyTo(stream);
                }
            }
            File.Move(path+".part",path);
        }
    }
}
