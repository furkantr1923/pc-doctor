using System.Text;

namespace PcDoctor.Core.Common;

public static class AtomicFile
{
    /// <summary>Önce geçici dosyaya yazar, sonra yer değiştirir. Elektrik kesilse bile dosya yarım kalmaz.</summary>
    public static void WriteAllText(string path, string content)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, content, new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
}
