namespace PcDoctor.Core.Common;

/// <summary>Uygulamanın yazdığı bütün dosyaların tek adresi. Testler farklı kök verebilir.</summary>
public sealed class AppPaths
{
    public AppPaths(string root)
    {
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
    }

    public static AppPaths Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PC Doctor"));

    public string Root { get; }
    public string Settings => Path.Combine(Root, "ayarlar.json");
    public string History => Path.Combine(Root, "gecmis.jsonl");
    public string Changes => Path.Combine(Root, "degisiklikler.json");
    public string LastScan => Path.Combine(Root, "son-tarama.json");
    public string Logs => Ensure("Gunlukler");
    public string Quarantine => Ensure("Karantina");
    public string Tasks => Ensure("Gorevler");

    private string Ensure(string name)
    {
        var path = Path.Combine(Root, name);
        Directory.CreateDirectory(path);
        return path;
    }
}
