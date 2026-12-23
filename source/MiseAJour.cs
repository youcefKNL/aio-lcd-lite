// Cherche une version plus récente sur GitHub. C'est le seul accès à internet de l'app.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

class MiseAJour
{
    const string Depot = "youcefKNL/wonder-vision", Fichier = "WonderVision-Setup.exe";
    internal static readonly string Setup = Path.Combine(App.Dossier, "maj.exe");

    public Version Version;
    string lien, empreinte;

    public static Version Actuelle { get { return Trois(Assembly.GetExecutingAssembly().GetName().Version); } }
    static Version Trois(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }

    // Le fichier téléchargé est lancé en administrateur : son dossier doit être réservé aux administrateurs.
    public static bool Possible { get { return App.Dossier.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\", StringComparison.OrdinalIgnoreCase); } }

    static WebClient Client()
    {
        ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
        var c = new WebClient { Encoding = System.Text.Encoding.UTF8 };
        c.Headers[HttpRequestHeader.UserAgent] = "WonderVision";
        return c;
    }

    // null si l'app est à jour.
    public static MiseAJour Chercher()
    {
        using (var c = Client()) return Lire(c.DownloadString("https://api.github.com/repos/" + Depot + "/releases/latest"), Actuelle);
    }

    internal static MiseAJour Lire(string json, Version actuelle)
    {
        var r = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
        Version v;
        if (!Version.TryParse(((string)r["tag_name"]).TrimStart('v'), out v) || Trois(v) <= actuelle) return null;
        foreach (Dictionary<string, object> a in (System.Collections.IEnumerable)r["assets"])
        {
            string lien = a["browser_download_url"] as string, empreinte = a.ContainsKey("digest") ? a["digest"] as string : null;
            if (a["name"] as string == Fichier && lien != null && lien.StartsWith("https://github.com/" + Depot + "/releases/download/", StringComparison.OrdinalIgnoreCase)
                && empreinte != null && empreinte.StartsWith("sha256:"))
                return new MiseAJour { Version = Trois(v), lien = lien, empreinte = empreinte.Substring(7) };
        }
        return null;
    }

    public void Telecharger(Action<int> avancement)
    {
        using (var c = Client())
        {
            c.DownloadProgressChanged += (s, e) => avancement(e.ProgressPercentage);
            c.DownloadFileTaskAsync(lien, Setup).Wait();
        }
        if (Verifier(Setup, empreinte)) return;
        File.Delete(Setup);
        throw new Exception("le fichier reçu est incomplet ou modifié");
    }

    internal static bool Verifier(string fichier, string empreinte)
    {
        using (var f = File.OpenRead(fichier))
        using (var h = SHA256.Create())
            return string.Equals(BitConverter.ToString(h.ComputeHash(f)).Replace("-", ""), empreinte, StringComparison.OrdinalIgnoreCase);
    }
}
